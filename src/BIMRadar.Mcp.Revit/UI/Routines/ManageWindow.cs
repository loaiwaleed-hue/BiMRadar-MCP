using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;
using TaskDialogIcon = Autodesk.Revit.UI.TaskDialogIcon;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.PinUi;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Pins;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// The Manage window: search, list, view and edit, run, duplicate, delete, refresh and set the team folder. It is MODAL on purpose: it is opened from a ribbon
    /// command (or a Revit external event), so Revit's API is valid while it is open and its Run button can call the routine runner directly, with no
    /// second dispatch. The price is that Revit cannot be used while it is open. Manage itself only edits files (routine folders, settings.json's team key);
    /// the only thing that can change a document is the Run button, and that goes through <see cref="RoutineRunFlow"/> (one undo step).
    /// Saving, deleting and duplicating here are a person's own actions, so they do not need allowRunCode or allowDelete (the same decision as the ribbon runs);
    /// every one is still written to the audit log with source=ribbon.
    /// </summary>
    internal sealed class ManageWindow : Window
    {
        private sealed class Row
        {
            public RoutineEntry Entry;
            public string Name { get; set; }
            public string Group { get; set; }
            public string Store { get; set; }
            public string Changes { get; set; }
        }

        private sealed class Message
        {
            internal string Text;
            internal int Line;
            internal bool Problem;
            public override string ToString() { return Text; }
        }

        private readonly UIApplication _uiapp;
        private readonly RoutineService _service = new RoutineService();
        private readonly SettingsStore _settings = new SettingsStore(SettingsStore.DefaultPath());

        private List<RoutineEntry> _all = new List<RoutineEntry>();
        private RoutineEntry _current;
        private Row _currentRow;
        private bool _loading;
        private bool _dirty;
        private bool _editable;

        private readonly TextBox _search = UiTheme.MakeBox(false, false);
        private readonly ListView _list = new ListView();
        private readonly TextBlock _storeNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Muted, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBox _name = UiTheme.MakeBox(false, false);
        private readonly TextBox _group = UiTheme.MakeBox(false, false);
        private readonly TextBox _description = UiTheme.MakeBox(true, false);
        private readonly CheckBox _modifies = new CheckBox { Content = "Changes the model (asks before every run)" };
        private readonly TextBlock _meta = new TextBlock { Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap };
        private readonly TabControl _tabs = new TabControl();
        private readonly TextBox _code = UiTheme.MakeBox(true, true);
        private readonly ParameterTablePanel _parameters = new ParameterTablePanel();
        private readonly System.Windows.Controls.Primitives.ToggleButton _showRoutines = new System.Windows.Controls.Primitives.ToggleButton { Content = "Routines", IsChecked = true };
        private readonly System.Windows.Controls.Primitives.ToggleButton _showWorkflows = new System.Windows.Controls.Primitives.ToggleButton { Content = "Workflows" };
        private Grid _routinesBody;
        private PinBar _pinBar;
        private readonly TextBlock _pinProblem = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 10), Background = UiTheme.NoteBackground, Foreground = UiTheme.Ink };
        private WorkflowsView _workflows;
        private readonly TextBox _info = UiTheme.MakeBox(true, false);
        private readonly ListBox _messages = new ListBox();
        private readonly TextBlock _readOnlyBanner = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(8, 5, 8, 5), Background = UiTheme.NoteBackground, Foreground = UiTheme.Ink };
        private readonly Button _save = UiTheme.MakeButton("Save", true, 84);
        private readonly Button _run = UiTheme.MakeButton("Run", false, 84);
        private readonly Button _duplicate = UiTheme.MakeButton("Duplicate to my routines", false, 150);
        private readonly Button _delete = UiTheme.MakeButton("Delete", false, 84);

        private ManageWindow(UIApplication uiapp, IntPtr owner)
        {
            _uiapp = uiapp;
            UiTheme.StyleWindow(this, owner, "BIMRadar Routines: Manage");
            // WPF sizes scale with Windows; on a small screen at 150 % the window must still fit.
            Width = Math.Min(1060, SystemParameters.WorkArea.Width);
            Height = Math.Min(700, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(880, Width);
            MinHeight = Math.Min(560, Height);
            Build();
            Closing += OnClosing;
            Loaded += (s, e) => { LoadList(null); _search.Focus(); };
        }

        /// <summary>Opens the window and waits until it is closed. Call on Revit's API thread.</summary>
        internal static void ShowModal(UIApplication uiapp)
        {
            var w = new ManageWindow(uiapp, RoutineRunFlow.OwnerHandle(uiapp));
            w.ShowDialog();
        }

        // ------------------------------------------------------------------ layout

        private void Build()
        {
            var root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // toolbar
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var close = UiTheme.MakeButton("Close", false, 84);
            close.IsCancel = true;
            close.Click += (s, e) => Close();
            DockPanel.SetDock(close, Dock.Right);
            var team = UiTheme.MakeButton("Team folder…", false, 110);
            team.Click += (s, e) => OnTeamFolder();
            DockPanel.SetDock(team, Dock.Right);
            var refresh = UiTheme.MakeButton("Refresh", false, 84);
            refresh.ToolTip = "Read both routine folders again and update the ribbon dropdown";
            refresh.Click += (s, e) => OnRefresh();
            DockPanel.SetDock(refresh, Dock.Right);
            _search.Width = 320;
            _search.HorizontalAlignment = HorizontalAlignment.Left;
            _search.ToolTip = "Words are matched against name, id, group, description, author and store";
            _search.TextChanged += (s, e) =>
            {
                if (_loading) { return; }
                if (_showWorkflows.IsChecked == true) { _workflows.ApplyFilter(_search.Text); }
                else { ApplyFilter(_current != null ? RoutineMenu.KeyOf(_current.Store, _current.Id) : null); }
            };
            bar.Children.Add(close);
            bar.Children.Add(team);
            bar.Children.Add(refresh);
            foreach (System.Windows.Controls.Primitives.ToggleButton side in new[] { _showRoutines, _showWorkflows })
            {
                side.Padding = new Thickness(14, 4, 14, 4);
                side.Margin = new Thickness(0, 0, side == _showWorkflows ? 16 : 0, 0);
                side.Click += (s, e) => ShowSide(side == _showWorkflows);
                DockPanel.SetDock(side, Dock.Left);
                bar.Children.Add(side);
            }
            bar.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "Search ", VerticalAlignment = VerticalAlignment.Center, Foreground = UiTheme.Muted }, _search } });
            var header = new StackPanel();
            header.Children.Add(bar);
            header.Children.Add(_pinProblem);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // body: list | editor
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new DockPanel();
            _storeNote.Margin = new Thickness(0, 8, 0, 0);
            DockPanel.SetDock(_storeNote, Dock.Bottom);
            left.Children.Add(_storeNote);
            var grid = new GridView();
            grid.Columns.Add(Column("Name", "Name", 150));
            grid.Columns.Add(Column("Group", "Group", 70));
            grid.Columns.Add(Column("Store", "Store", 55));
            var edits = Column("", "Changes", 45);
            edits.Header = new GridViewColumnHeader { Content = "Edits", ToolTip = "Changes the model" };
            grid.Columns.Add(edits);
            _list.View = grid;
            _list.SelectionMode = SelectionMode.Single;
            _list.BorderBrush = UiTheme.Line;
            _list.Background = UiTheme.White;
            _list.SelectionChanged += OnListSelection;
            left.Children.Add(_list);
            Grid.SetColumn(left, 0);
            body.Children.Add(left);

            var right = new DockPanel();
            Grid.SetColumn(right, 2);
            body.Children.Add(right);

            // buttons under the editor
            var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            DockPanel.SetDock(buttons, Dock.Bottom);
            _save.Click += (s, e) => OnSave();
            _run.Click += (s, e) => OnRun();
            _duplicate.Click += (s, e) => OnDuplicate();
            _delete.Click += (s, e) => OnDelete();
            _run.Margin = new Thickness(0);
            DockPanel.SetDock(_save, Dock.Right);
            buttons.Children.Add(_save);
            buttons.Children.Add(_run);
            buttons.Children.Add(_duplicate);
            buttons.Children.Add(_delete);
            right.Children.Add(buttons);
            _pinBar = new PinBar(_uiapp);
            _pinBar.Changed += (text, problem) => { ShowPinProblem(); AddMessage(text, 0, problem); };
            DockPanel.SetDock(_pinBar, Dock.Bottom);
            right.Children.Add(_pinBar);

            // messages
            _messages.Height = 92;
            _messages.BorderBrush = UiTheme.Line;
            _messages.Background = UiTheme.White;
            _messages.FontFamily = UiTheme.Mono;
            _messages.FontSize = 12;
            _messages.Margin = new Thickness(0, 8, 0, 0);
            _messages.SelectionChanged += OnMessageSelected;
            DockPanel.SetDock(_messages, Dock.Bottom);
            right.Children.Add(_messages);

            // header fields
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            var nameBox = new StackPanel();
            nameBox.Children.Add(UiTheme.Label("Name (shown in the dropdown and in Revit's Undo list)"));
            nameBox.Children.Add(_name);
            Grid.SetColumn(nameBox, 0);
            var groupBox = new StackPanel();
            groupBox.Children.Add(UiTheme.Label("Group"));
            groupBox.Children.Add(_group);
            Grid.SetColumn(groupBox, 2);
            head.Children.Add(nameBox);
            head.Children.Add(groupBox);

            var top = new StackPanel();
            top.Children.Add(_readOnlyBanner);
            top.Children.Add(head);
            var descLabel = UiTheme.Label("Description");
            descLabel.Margin = new Thickness(0, 8, 0, 2);
            top.Children.Add(descLabel);
            _description.Height = 52;
            _description.TextWrapping = TextWrapping.Wrap;
            top.Children.Add(_description);
            _modifies.Margin = new Thickness(0, 8, 0, 0);
            top.Children.Add(_modifies);
            _meta.Margin = new Thickness(0, 4, 0, 8);
            top.Children.Add(_meta);
            DockPanel.SetDock(top, Dock.Top);
            right.Children.Add(top);

            // tabs
            _tabs.Items.Add(new TabItem { Header = "Code", Content = _code });
            _tabs.Items.Add(new TabItem { Header = "Parameters", Content = _parameters });
            _info.IsReadOnly = true;
            _info.FontFamily = UiTheme.Mono;
            _info.FontSize = 12;
            _tabs.Items.Add(new TabItem { Header = "Info", Content = _info });
            _code.AcceptsTab = true;
            right.Children.Add(_tabs);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            _routinesBody = body;
            _workflows = new WorkflowsView(_uiapp, AuditWorkflow) { Visibility = Visibility.Collapsed };
            Grid.SetRow(_workflows, 1);
            root.Children.Add(_workflows);
            Content = root;

            _name.TextChanged += Edited;
            _group.TextChanged += Edited;
            _description.TextChanged += Edited;
            _code.TextChanged += Edited;
            _parameters.Changed += Edited;
            _modifies.Checked += Edited;
            _modifies.Unchecked += Edited;
        }

        private static GridViewColumn Column(string header, string path, double width)
        {
            return new GridViewColumn { Header = header, Width = width, DisplayMemberBinding = new Binding(path) };
        }

        // ------------------------------------------------------------------ list

        private static string KeyOf(RoutineEntry e) { return RoutineMenu.KeyOf(e.Store, e.Id); }

        /// <summary>A damaged pin file counts as no pins; it is said here.</summary>
        private void ShowPinProblem()
        {
            string problem = PinsRibbon.Store.Load().Problem;
            _pinProblem.Text = problem ?? "";
            _pinProblem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void LoadList(string reselectKey)
        {
            ShowPinProblem();
            try
            {
                _all = new List<RoutineEntry>(_service.List());
                IList<string> notes = _service.Notes();
                SetStoreNote(notes);
            }
            catch (Exception ex)
            {
                _all = new List<RoutineEntry>();
                _storeNote.Text = "The routine folders could not be read: " + ex.Message;
            }
            ApplyFilter(reselectKey);
        }

        private void SetStoreNote(IList<string> notes)
        {
            var sb = new StringBuilder();
            string team = null;
            try { team = SafetyService.Settings().TeamRoutinesFolder; } catch (Exception) { }
            sb.Append("Personal: ").Append(RoutineStore.DefaultPersonalRoot());
            sb.Append("\nTeam: ").Append(string.IsNullOrEmpty(team) ? "not set (use Team folder…)" : team);
            foreach (string n in notes) { sb.Append("\n").Append(n); }
            _storeNote.Text = sb.ToString();
        }

        private void ApplyFilter(string reselectKey)
        {
            _loading = true;
            try
            {
                List<RoutineEntry> shown = RoutineSearch.Filter(_all, _search.Text);
                var rows = new List<Row>();
                Row select = null;
                foreach (RoutineEntry e in shown)
                {
                    var row = new Row
                    {
                        Entry = e,
                        Name = e.IsValid ? e.DisplayName : "(damaged) " + e.Id,
                        Group = e.Definition != null ? e.Definition.GroupOrDefault : "",
                        Store = e.Store,
                        Changes = e.Definition != null && e.Definition.ModifiesModel ? "yes" : ""
                    };
                    rows.Add(row);
                    if (reselectKey != null && KeyOf(e) == reselectKey) { select = row; }
                }
                _list.ItemsSource = rows;
                _currentRow = select;
                if (select != null) { _list.SelectedItem = select; }
            }
            finally { _loading = false; }

            if (_currentRow != null) { Fill(_currentRow.Entry); }
            else { Fill(null); }
        }

        private void OnListSelection(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) { return; }
            var row = _list.SelectedItem as Row;
            if (row == _currentRow) { return; }
            if (_dirty && !ConfirmDiscard())
            {
                _loading = true;
                try { _list.SelectedItem = _currentRow; } finally { _loading = false; }
                return;
            }
            _currentRow = row;
            Fill(row != null ? row.Entry : null);
        }

        // ------------------------------------------------------------------ editor

        private void Fill(RoutineEntry e)
        {
            _loading = true;
            try
            {
                _current = e;
                _messages.Items.Clear();
                _dirty = false;
                if (e == null)
                {
                    _editable = false;
                    _name.Text = _group.Text = _description.Text = _code.Text = _info.Text = "";
                    _parameters.Show(new List<ParameterRow>(), true);
                    _modifies.IsChecked = false;
                    _meta.Text = _all.Count == 0 ? "No routines yet. Ask Claude to save one, or set a team folder." : "Select a routine on the left.";
                    _readOnlyBanner.Visibility = Visibility.Collapsed;
                }
                else if (!e.IsValid)
                {
                    _editable = false;
                    _name.Text = e.Id;
                    _group.Text = _description.Text = _code.Text = "";
                    _parameters.Show(new List<ParameterRow>(), true);
                    _modifies.IsChecked = false;
                    _meta.Text = "Id " + e.Id + " (" + e.Store + ")";
                    _info.Text = "This routine cannot be read:\n" + e.Error + "\n\nFolder: " + e.Folder
                        + "\n\nIt is not offered in the dropdown. Delete it (it goes to .trash), or ask Claude to save it again.";
                    _readOnlyBanner.Text = "Damaged: " + e.Error;
                    _readOnlyBanner.Visibility = Visibility.Visible;
                    _tabs.SelectedIndex = 2;
                    AddMessage(e.Error, 0, true);
                }
                else
                {
                    RoutineDefinition d = e.Definition;
                    _editable = e.StoreWritable;
                    _name.Text = d.Name;
                    _group.Text = d.Group ?? "";
                    _description.Text = d.Description ?? "";
                    _modifies.IsChecked = d.ModifiesModel;
                    _code.Text = d.Code ?? "";
                    _parameters.Show(ParameterTable.FromParameters(d.Parameters), !e.StoreWritable);
                    _meta.Text = "Id " + e.Id + "  |  store " + e.Store + "  |  by " + (string.IsNullOrEmpty(d.Author) ? "unknown" : d.Author) + "  |  updated " + d.Updated;
                    _info.Text = BuildInfo(e);
                    if (!_editable)
                    {
                        string reason = null;
                        try { _service.Catalog.StoreByName(e.Store).IsWritable(out reason); } catch (Exception) { }
                        _readOnlyBanner.Text = "Read-only: the " + e.Store + " store does not accept changes" + (reason != null ? " (" + reason + ")" : "")
                            + ". You can run it, or duplicate it into your own routines to edit it.";
                        _readOnlyBanner.Visibility = Visibility.Visible;
                    }
                    else { _readOnlyBanner.Visibility = Visibility.Collapsed; }
                    _tabs.SelectedIndex = 0;
                }

                bool box = _editable;
                _name.IsReadOnly = _group.IsReadOnly = _description.IsReadOnly = _code.IsReadOnly = !box;
                _modifies.IsEnabled = box;
            }
            finally { _loading = false; }
            UpdateButtons();
        }

        private string BuildInfo(RoutineEntry e)
        {
            RoutineDefinition d = e.Definition;
            var sb = new StringBuilder();
            sb.AppendLine("Id:        " + e.Id);
            sb.AppendLine("Store:     " + e.Store + (e.StoreWritable ? " (writable)" : " (read-only)"));
            sb.AppendLine("Folder:    " + e.Folder);
            sb.AppendLine("Author:    " + d.Author);
            sb.AppendLine("Created:   " + d.Created);
            sb.AppendLine("Updated:   " + d.Updated);
            sb.AppendLine("Engine:    " + d.EngineVersion + "  template " + d.TemplateVersion);
            sb.AppendLine("Parameters: " + d.Parameters.Count);
            sb.AppendLine("Changes the model: " + (d.ModifiesModel ? "yes (asks before every run; one undo step)" : "no (always runs rolled back)"));
            IList<DangerFinding> risks = DangerScan.Scan(d.Code ?? "");
            sb.AppendLine();
            if (risks.Count == 0) { sb.AppendLine("Risk scan: no calls that reach outside Revit were found (best-effort, not a sandbox)."); }
            else { sb.AppendLine("Risk scan (best-effort): the code does things that reach outside Revit or that BIMRadar cannot undo. Running it shows this list first:"); sb.AppendLine(DangerScan.Describe(risks)); }
            return sb.ToString();
        }

        private void Edited(object sender, EventArgs e)
        {
            if (_loading || _current == null || !_editable) { return; }
            _dirty = true;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool valid = _current != null && _current.IsValid;
            _save.IsEnabled = valid && _editable && _dirty;
            _run.IsEnabled = valid && !_dirty;
            _run.ToolTip = _dirty ? "Save your changes first: Run uses the saved routine" : "Run this routine now (asks for parameters and confirmation like the dropdown does)";
            _duplicate.IsEnabled = RoutineEditing.CanDuplicateToPersonal(_current) && !_dirty;
            _duplicate.ToolTip = _current != null && _current.Store == RoutineStore.Team ? "Copy this team routine into your own routines" : "Only team routines can be duplicated; this one is already yours";
            _delete.IsEnabled = _current != null && _current.StoreWritable;
            _delete.ToolTip = "Move the routine's folder to .trash (it is never erased)";

            Pin target = null;
            if (_current != null)
            {
                target = new Pin
                {
                    Kind = Pin.Routine, Store = _current.Store, Id = _current.Id,
                    Name = PinText.Prefill(valid ? _current.DisplayName : _current.Id),
                    Tip = valid ? _current.Definition.Description ?? "" : ""
                };
            }
            _pinBar.Show(target, valid && !_dirty);
        }

        private bool ConfirmDiscard()
        {
            var td = new TaskDialog("BIMRadar Routines");
            td.MainInstruction = "Discard your unsaved changes?";
            td.MainContent = "The routine has edits that were not saved.";
            td.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            td.DefaultButton = TaskDialogResult.No;
            return td.Show() == TaskDialogResult.Yes;
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_dirty && !ConfirmDiscard()) { e.Cancel = true; return; }
            if (!_workflows.ConfirmDiscard()) { e.Cancel = true; }
        }

        // ------------------------------------------------------------------ messages

        private void AddMessage(string text, int line, bool problem)
        {
            _messages.Items.Add(new Message { Text = text, Line = line, Problem = problem });
        }

        private void OnMessageSelected(object sender, SelectionChangedEventArgs e)
        {
            var m = _messages.SelectedItem as Message;
            if (m == null || m.Line <= 0 || _current == null || !_current.IsValid) { return; }
            try
            {
                _tabs.SelectedIndex = 0;
                int index = m.Line - 1;
                if (index < 0 || index >= _code.LineCount) { return; }
                int start = _code.GetCharacterIndexFromLineIndex(index);
                int length = _code.GetLineLength(index);
                _code.Focus();
                _code.Select(start, Math.Max(0, length));
                _code.ScrollToLine(index);
            }
            catch (Exception) { /* the jump is a convenience */ }
        }

        // ------------------------------------------------------------------ actions

        private void OnSave()
        {
            if (_current == null || !_current.IsValid || !_editable) { return; }
            _messages.Items.Clear();

            // build the edited definition from the form
            RoutineDefinition d = RoutineJson.FromJson(RoutineJson.ToJson(_current.Definition), _current.Definition.Code);
            d.Name = _name.Text.Trim();
            d.Group = _group.Text.Trim();
            d.Description = _description.Text.Trim();
            d.ModifiesModel = _modifies.IsChecked == true;
            d.Code = _code.Text;

            List<RoutineParameter> ps; string perr;
            if (!ParameterTable.TryBuild(_parameters.Rows, out ps, out perr))
            {
                AddMessage(perr, 0, true);
                _tabs.SelectedIndex = 1;
                return;
            }
            d.Parameters = ps;

            List<string> problems = RoutineValidation.Validate(d);
            if (problems.Count > 0)
            {
                foreach (string p in problems) { AddMessage("Not saved: " + p, 0, true); }
                return;
            }

            // compile first: a routine that does not compile is never saved (same rule as save_routine), errors come back with line numbers
            CompileResult compiled;
            System.Windows.Input.Cursor before = System.Windows.Input.Mouse.OverrideCursor;
            try
            {
                System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
                compiled = ScriptEngine.Compile(d.Code);
            }
            catch (InvalidOperationException ex)
            {
                AddMessage("Not saved: the compiler is not available (" + ex.Message + ")", 0, true);
                return;
            }
            finally { System.Windows.Input.Mouse.OverrideCursor = before; }

            if (!compiled.Success)
            {
                AddMessage("Not saved: the code does not compile (" + compiled.Errors.Count + " error(s)). Click a line to jump to it.", 0, true);
                foreach (ScriptDiagnostic er in compiled.Errors) { AddMessage(er.ToString(), er.Line, true); }
                _tabs.SelectedIndex = 0;
                Audit("save", _current, "refused", "compile failed: " + compiled.Errors.Count + " error(s)");
                return;
            }

            d.EngineVersion = ScriptEngine.EngineVersion;
            d.TemplateVersion = ScriptTemplate.TemplateVersion;
            RoutineEntry saved;
            try
            {
                RoutineStore store = _service.Catalog.StoreByName(_current.Store);
                saved = RoutineEditing.SaveEdited(store, _current, d);
            }
            catch (RoutineException ex)
            {
                AddMessage("Not saved: " + ex.Message, 0, true);
                Audit("save", _current, "refused", ex.Message);
                return;
            }

            Audit("save", saved, "saved", "saved " + saved.Id + " in the " + saved.Store + " store");
            string key = KeyOf(saved);
            LoadList(key);
            RoutinesRibbon.RefreshNow();
            AddMessage("Saved. The previous version is in the store's .trash folder.", 0, false);
            IList<DangerFinding> risks = DangerScan.Scan(d.Code);
            if (risks.Count > 0) { AddMessage("Note: the code does things that reach outside Revit or that BIMRadar cannot undo; running it will show a warning first.", 0, false); }
        }

        private void OnRun()
        {
            if (_current == null || !_current.IsValid) { return; }
            if (_dirty) { AddMessage("Save your changes first: Run uses the saved routine.", 0, true); return; }
            RoutineRunFlow.Run(_uiapp, _current.Store, _current.Id, new WindowInteropHelper(this).Handle);
        }

        private void OnDuplicate()
        {
            if (!RoutineEditing.CanDuplicateToPersonal(_current)) { return; }
            try
            {
                RoutineEntry copy = RoutineEditing.Duplicate(_current, _service.Catalog.Personal);
                Audit("duplicate", copy, "saved", "copied " + _current.Store + "/" + _current.Id + " to personal/" + copy.Id);
                LoadList(KeyOf(copy));
                RoutinesRibbon.RefreshNow();
                AddMessage("Copied to your routines as '" + copy.Id + "'.", 0, false);
            }
            catch (RoutineException ex) { AddMessage("Not copied: " + ex.Message, 0, true); }
        }

        private void OnDelete()
        {
            if (_current == null || !_current.StoreWritable) { return; }
            string name = _current.IsValid ? _current.DisplayName : _current.Id;
            var td = new TaskDialog("BIMRadar Routines");
            td.MainInstruction = "Delete \"" + name + "\"?";
            td.MainContent = "The routine (" + _current.Store + " store) is moved to the .trash folder of its store, not erased. To restore it, move the folder back and rename it to \""
                + _current.Id + "\"." + (_current.Store == RoutineStore.Team ? "\n\nIt is a TEAM routine: it disappears for everyone who uses this folder." : "");
            td.MainIcon = TaskDialogIcon.TaskDialogIconWarning;
            td.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            td.DefaultButton = TaskDialogResult.No;
            if (td.Show() != TaskDialogResult.Yes) { return; }

            try
            {
                string moved = _service.Catalog.StoreByName(_current.Store).MoveToTrash(_current.Id);
                Audit("delete", _current, "deleted", "moved to " + moved);
                _dirty = false;
                LoadList(null);
                RoutinesRibbon.RefreshNow();
                AddMessage("Moved to " + moved, 0, false);
            }
            catch (RoutineException ex) { AddMessage("Not deleted: " + ex.Message, 0, true); }
        }

        /// <summary>The "Routines | Workflows" switch at the top. Unsaved edits of the other side stay as they are.</summary>
        private void ShowSide(bool workflows)
        {
            _showRoutines.IsChecked = !workflows;
            _showWorkflows.IsChecked = workflows;
            _routinesBody.Visibility = workflows ? Visibility.Collapsed : Visibility.Visible;
            _workflows.Visibility = workflows ? Visibility.Visible : Visibility.Collapsed;
            if (workflows)
            {
                if (!_workflows.IsDirty) { _workflows.Reload(null); }
                else { _workflows.RefreshRoutines(); }
                _workflows.ApplyFilter(_search.Text);
            }
            else if (!_dirty) { ApplyFilter(_current != null ? KeyOf(_current) : null); }
        }

        private void OnRefresh()
        {
            if (_showWorkflows.IsChecked == true)
            {
                if (!_workflows.ConfirmDiscard()) { return; }
                _workflows.Reload(null);
                RoutinesRibbon.RefreshNow();
                return;
            }
            if (_dirty && !ConfirmDiscard()) { return; }
            string key = _current != null ? KeyOf(_current) : null;
            _dirty = false;
            LoadList(key);
            RoutinesRibbon.RefreshNow();
            AddMessage("Refreshed: " + _all.Count + " routine(s) found.", 0, false);
        }

        private void OnTeamFolder()
        {
            if (_dirty && !ConfirmDiscard()) { return; }
            if (!_workflows.ConfirmDiscard()) { return; }
            string current = null;
            // as written in the file, so that saving does not turn %USERPROFILE% and the like into this user's own path
            try { current = _settings.StoredTeamRoutinesFolder(); } catch (Exception) { }
            var dlg = new TeamFolderDialog(new WindowInteropHelper(this).Handle, current);
            if (dlg.ShowDialog() != true) { return; }
            if ((dlg.FolderText ?? "") == (current ?? "")) { return; }

            string problem = _settings.SetTeamRoutinesFolder(dlg.FolderText);
            if (problem != null)
            {
                _messages.Items.Clear();
                AddMessage("Team folder not changed: " + problem, 0, true);
                return;
            }
            Audit("team_folder", null, "saved", string.IsNullOrEmpty(dlg.FolderText) ? "team folder removed" : "team folder set");
            _dirty = false;
            LoadList(null);
            _workflows.Reload(null);
            RoutinesRibbon.RefreshNow();
            AddMessage(string.IsNullOrEmpty(dlg.FolderText) ? "Team folder removed." : "Team folder saved to settings.json.", 0, false);
        }

        // ------------------------------------------------------------------ audit

        private void AuditWorkflow(string action, string id, string store, string status, string summary)
        {
            Audit(action, new RoutineEntry { Id = id, Store = store }, status, summary);
        }

        /// <summary>One audit line per change made from the window: what, which routine, never the code.</summary>
        private void Audit(string action, RoutineEntry e, string status, string summary)
        {
            try
            {
                var args = new Dictionary<string, object>();
                args["action"] = action;
                args["source"] = "ribbon";
                if (e != null) { args["routine_id"] = e.Id; args["store"] = e.Store; }
                string model;
                try { model = _uiapp.ActiveUIDocument != null ? _uiapp.ActiveUIDocument.Document.Title : "(no document)"; }
                catch (Exception) { model = "(no document)"; }
                SafetyService.Audit(model, "manage_routines", args, false, status, summary, null);
            }
            catch (Exception ex) { Logger.Error("routines", "Audit of a Manage action failed: " + ex.Message); }
        }
    }
}
