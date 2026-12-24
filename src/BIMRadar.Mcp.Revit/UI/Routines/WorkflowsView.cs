using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;
using TaskDialogIcon = Autodesk.Revit.UI.TaskDialogIcon;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using BIMRadar.Mcp.Revit.PinUi;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Shared.Pins;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;
using ValueSource = BIMRadar.Mcp.Shared.Workflows.ValueSource;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// The workflow builder (the "Workflows" side of Manage): a list of workflows, and for one of them a name, a group, a
    /// numbered step list and a small table of the selected step's values. All rules live in <see cref="WorkflowDraft"/>.
    /// </summary>
    internal sealed class WorkflowsView : Grid
    {
        private sealed class Row
        {
            public RecipeEntry Entry;
            public string Name { get; set; }
            public string Group { get; set; }
            public string Store { get; set; }
        }

        private readonly UIApplication _uiapp;
        private readonly Action<string, string, string, string, string> _audit;   // action, id, store, status, summary
        private readonly RoutineService _routines = new RoutineService();
        private readonly WorkflowService _workflows = new WorkflowService();
        private readonly StepOutputs _outputs = new StepOutputs(StepOutputs.DefaultPath());

        private List<RoutineEntry> _routineList = new List<RoutineEntry>();
        private List<RecipeEntry> _all = new List<RecipeEntry>();
        private string _filter = "";
        private RecipeEntry _current;     // null for a new workflow
        private WorkflowDraft _draft;     // null when nothing editable is shown
        private Row _currentRow;
        private bool _loading;
        private bool _editable;
        private int _step = -1;
        private PinBar _pinBar;

        internal bool IsDirty { get; private set; }

        private readonly ListView _list = new ListView();
        private readonly TextBox _name = UiTheme.MakeBox(false, false);
        private readonly TextBox _group = UiTheme.MakeBox(false, false);
        private readonly TextBlock _banner = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(8, 5, 8, 5), Background = UiTheme.NoteBackground, Foreground = UiTheme.Ink };
        private readonly ListBox _steps = new ListBox();
        private readonly StackPanel _values = new StackPanel();
        private readonly TextBlock _messages = new TextBlock { Foreground = UiTheme.Orange, TextWrapping = TextWrapping.Wrap };
        private readonly Dictionary<string, TextBlock> _valueErrors = new Dictionary<string, TextBlock>(StringComparer.Ordinal);
        private readonly List<Button> _stepButtons = new List<Button>();
        private readonly Button _test = UiTheme.MakeButton("Test run", false, 84);
        private readonly Button _run = UiTheme.MakeButton("Run", false, 84);
        private readonly Button _save = UiTheme.MakeButton("Save", true, 84);
        private readonly Button _delete = UiTheme.MakeButton("Delete", false, 84);
        private readonly Button _duplicate = UiTheme.MakeButton("Duplicate", false, 84);

        internal WorkflowsView(UIApplication uiapp, Action<string, string, string, string, string> audit)
        {
            _uiapp = uiapp;
            _audit = audit;
            Build();
        }

        private IntPtr Handle
        {
            get
            {
                Window w = Window.GetWindow(this);
                return w != null ? new WindowInteropHelper(w).Handle : IntPtr.Zero;
            }
        }

        // ------------------------------------------------------------------ layout

        private void Build()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new DockPanel();
            var add = UiTheme.MakeButton("New workflow", false, 110);
            add.Margin = new Thickness(0, 8, 0, 0);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Click += (s, e) => OnNew();
            DockPanel.SetDock(add, Dock.Bottom);
            left.Children.Add(add);
            var grid = new GridView();
            grid.Columns.Add(new GridViewColumn { Header = "Name", Width = 150, DisplayMemberBinding = new Binding("Name") });
            grid.Columns.Add(new GridViewColumn { Header = "Group", Width = 70, DisplayMemberBinding = new Binding("Group") });
            grid.Columns.Add(new GridViewColumn { Header = "Store", Width = 55, DisplayMemberBinding = new Binding("Store") });
            _list.View = grid;
            _list.SelectionMode = SelectionMode.Single;
            _list.BorderBrush = UiTheme.Line;
            _list.Background = UiTheme.White;
            _list.SelectionChanged += OnListSelection;
            left.Children.Add(_list);
            Children.Add(left);

            var right = new DockPanel();
            SetColumn(right, 2);
            Children.Add(right);

            var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            DockPanel.SetDock(buttons, Dock.Bottom);
            _test.Click += (s, e) => OnRun(true);
            _run.Click += (s, e) => OnRun(false);
            _save.Click += (s, e) => OnSave();
            _delete.Click += (s, e) => OnDelete();
            _duplicate.Click += (s, e) => OnDuplicate();
            _test.Margin = new Thickness(0);
            _test.ToolTip = "Runs every step, shows what each would do, then rolls everything back";
            DockPanel.SetDock(_save, Dock.Right);
            buttons.Children.Add(_save);
            buttons.Children.Add(_test);
            buttons.Children.Add(_run);
            buttons.Children.Add(_duplicate);
            buttons.Children.Add(_delete);
            right.Children.Add(buttons);
            _pinBar = new PinBar(_uiapp);
            _pinBar.Changed += (text, problem) => _messages.Text = text;
            DockPanel.SetDock(_pinBar, Dock.Bottom);
            right.Children.Add(_pinBar);

            var messageBox = new ScrollViewer { Content = _messages, MaxHeight = 66, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(messageBox, Dock.Bottom);
            right.Children.Add(messageBox);

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            var nameBox = new StackPanel();
            nameBox.Children.Add(UiTheme.Label("Name (shown in the dropdown and in Revit's Undo list)"));
            nameBox.Children.Add(_name);
            var groupBox = new StackPanel();
            groupBox.Children.Add(UiTheme.Label("Group"));
            groupBox.Children.Add(_group);
            Grid.SetColumn(groupBox, 2);
            head.Children.Add(nameBox);
            head.Children.Add(groupBox);
            var top = new StackPanel();
            top.Children.Add(_banner);
            top.Children.Add(head);
            var stepsLabel = UiTheme.Label("Steps, run from top to bottom. A ticked step runs.");
            stepsLabel.Margin = new Thickness(0, 10, 0, 2);
            top.Children.Add(stepsLabel);
            DockPanel.SetDock(top, Dock.Top);
            right.Children.Add(top);

            var stepRow = new DockPanel { Height = 150 };
            var stepButtons = new StackPanel { Width = 110, Margin = new Thickness(8, 0, 0, 0) };
            StepButton(stepButtons, "Add routine", OnAddStep);
            StepButton(stepButtons, "Remove", OnRemoveStep);
            StepButton(stepButtons, "Move up", () => OnMoveStep(-1));
            StepButton(stepButtons, "Move down", () => OnMoveStep(1));
            DockPanel.SetDock(stepButtons, Dock.Right);
            stepRow.Children.Add(stepButtons);
            _steps.BorderBrush = UiTheme.Line;
            _steps.Background = UiTheme.White;
            _steps.SelectionChanged += (s, e) =>
            {
                if (_loading) { return; }
                _step = _steps.SelectedIndex;
                ShowValues();
            };
            stepRow.Children.Add(_steps);
            DockPanel.SetDock(stepRow, Dock.Top);
            right.Children.Add(stepRow);

            right.Children.Add(new ScrollViewer { Content = _values, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) });

            _name.TextChanged += (s, e) => { if (!_loading && _draft != null) { _draft.Name = _name.Text; Edited(); } };
            _group.TextChanged += (s, e) => { if (!_loading && _draft != null) { _draft.Group = _group.Text; Edited(); } };
        }

        private void StepButton(Panel panel, string text, Action click)
        {
            Button b = UiTheme.MakeButton(text, false, 100);
            b.Margin = new Thickness(0, 0, 0, 6);
            b.Click += (s, e) => click();
            panel.Children.Add(b);
            _stepButtons.Add(b);
        }

        // ------------------------------------------------------------------ list

        private static string KeyOf(RecipeEntry e) { return RoutineMenu.KeyOf(e.Store, e.Id); }

        /// <summary>Reads routines and workflows again. Unsaved edits are lost, so ask first (<see cref="ConfirmDiscard"/>).</summary>
        internal void Reload(string reselectKey)
        {
            _routineList = new List<RoutineEntry>(_routines.List());
            _all = new List<RecipeEntry>(_workflows.List());
            IsDirty = false;
            ApplyFilter(_filter, reselectKey ?? (_current != null ? KeyOf(_current) : null));
        }

        /// <summary>Picks up routines changed on the other side without losing the draft.</summary>
        internal void RefreshRoutines()
        {
            _routineList = new List<RoutineEntry>(_routines.List());
            ShowSteps();
        }

        internal void ApplyFilter(string query) { ApplyFilter(query, _current != null ? KeyOf(_current) : null); }

        private void ApplyFilter(string query, string reselectKey)
        {
            _filter = query ?? "";
            var rows = new List<Row>();
            Row select = null;
            foreach (RecipeEntry e in _all)
            {
                string name = e.Definition != null ? e.Definition.Name : "(damaged) " + e.Id;
                string group = e.Definition != null ? e.Definition.Group : "";
                string hay = name + " " + group + " " + e.Id + " " + e.Store;
                bool match = true;
                foreach (string w in _filter.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (hay.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { match = false; }
                }
                if (!match) { continue; }
                var row = new Row { Entry = e, Name = name, Group = group, Store = e.Store };
                rows.Add(row);
                if (reselectKey != null && KeyOf(e) == reselectKey) { select = row; }
            }
            bool keepDraft = IsDirty;
            _loading = true;
            try
            {
                _list.ItemsSource = rows;
                _currentRow = select;
                _list.SelectedItem = select;
            }
            finally { _loading = false; }
            if (!keepDraft) { Show(select != null ? select.Entry : null); }
        }

        private void OnListSelection(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) { return; }
            var row = _list.SelectedItem as Row;
            if (row == _currentRow) { return; }
            if (!ConfirmDiscard())
            {
                _loading = true;
                try { _list.SelectedItem = _currentRow; } finally { _loading = false; }
                return;
            }
            _currentRow = row;
            Show(row != null ? row.Entry : null);
        }

        internal bool ConfirmDiscard()
        {
            if (!IsDirty) { return true; }
            var td = new TaskDialog("BIMRadar Workflows");
            td.MainInstruction = "Discard your unsaved changes?";
            td.MainContent = "The workflow has edits that were not saved.";
            td.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            td.DefaultButton = TaskDialogResult.No;
            if (td.Show() != TaskDialogResult.Yes) { return false; }
            IsDirty = false;
            return true;
        }

        // ------------------------------------------------------------------ one workflow

        private RoutineEntry Find(string id, string store)
        {
            RoutineEntry hit = null;
            foreach (RoutineEntry e in _routineList)
            {
                if (e.Id != id || (store != null && e.Store != store)) { continue; }
                if (hit != null) { throw new RoutineException("the routine '" + id + "' exists in both stores"); }
                hit = e;
            }
            return hit;
        }

        private void Show(RecipeEntry e)
        {
            _current = e;
            _draft = null;
            IsDirty = false;
            string banner = null;
            _editable = false;
            if (e != null && e.Definition == null) { banner = "Damaged, so it cannot run: " + e.Error + ". You can delete it."; }
            else if (e != null && !StepData.IsWorkflow(e.Definition))
            {
                banner = "This recipe has steps that only Claude can run (tools or Navisworks), so it is not in the dropdown and cannot be edited here.";
            }
            else if (e != null)
            {
                _draft = WorkflowDraft.FromRecipe(e.Definition, Find);
                _editable = Writable(e.Store);
                if (!_editable) { banner = "Read-only: the team folder does not accept changes. You can run it, or duplicate it to edit your own copy."; }
            }
            Bind(banner);
        }

        private bool Writable(string store)
        {
            try
            {
                string reason;
                return _routines.Catalog.StoreByName(store).IsWritable(out reason);
            }
            catch (Exception) { return false; }
        }

        private void Bind(string banner)
        {
            _loading = true;
            try
            {
                _banner.Text = banner ?? "";
                _banner.Visibility = banner == null ? Visibility.Collapsed : Visibility.Visible;
                _name.Text = _draft != null ? _draft.Name : _current != null && _current.Definition != null ? _current.Definition.Name : "";
                _group.Text = _draft != null ? _draft.Group : "";
                _name.IsReadOnly = _group.IsReadOnly = !_editable;
                _step = _draft != null && _draft.Steps.Count > 0 ? 0 : -1;
            }
            finally { _loading = false; }
            ShowSteps();
            if (_draft == null) { _messages.Text = _current == null ? "Press New workflow, or select one on the left." : ""; }
        }

        private void ShowSteps()
        {
            _loading = true;
            try
            {
                _steps.Items.Clear();
                if (_draft != null)
                {
                    for (int i = 0; i < _draft.Steps.Count; i++)
                    {
                        DraftStep step = _draft.Steps[i];
                        RoutineEntry routine = _draft.RoutineOf(step);
                        var tick = new CheckBox { IsChecked = step.Enabled, IsEnabled = _editable, VerticalAlignment = VerticalAlignment.Center };
                        int index = i;
                        tick.Click += (s, e) =>
                        {
                            step.Enabled = tick.IsChecked == true;
                            _steps.SelectedIndex = index;
                            Edited();
                        };
                        var line = new StackPanel { Orientation = Orientation.Horizontal };
                        line.Children.Add(tick);
                        line.Children.Add(new TextBlock
                        {
                            Text = "  " + (i + 1) + ".  " + (routine != null ? routine.DisplayName : step.Routine + " (missing)"),
                            Foreground = routine != null ? UiTheme.Ink : UiTheme.Orange
                        });
                        _steps.Items.Add(line);
                    }
                }
                _steps.SelectedIndex = _step;
            }
            finally { _loading = false; }
            ShowValues();
        }

        // ------------------------------------------------------------------ the selected step's values

        private static Grid Columns()
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static void Place(Grid g, UIElement element, int column)
        {
            SetColumn(element, column);
            g.Children.Add(element);
        }

        private void ShowValues()
        {
            _values.Children.Clear();
            _valueErrors.Clear();
            if (_draft != null && _step >= 0 && _step < _draft.Steps.Count)
            {
                DraftStep step = _draft.Steps[_step];
                RoutineEntry routine = _draft.RoutineOf(step);
                if (step.Values.Count == 0)
                {
                    _values.Children.Add(UiTheme.Label(routine != null ? "This routine asks for no values." : "The routine is missing: remove this step or restore the routine."));
                }
                else
                {
                    Grid head = Columns();
                    Place(head, UiTheme.Label("Name"), 0);
                    Place(head, UiTheme.Label("Value from"), 1);
                    Place(head, UiTheme.Label("Value"), 2);
                    _values.Children.Add(head);
                    foreach (DraftValue v in step.Values) { _values.Children.Add(ValueRow(step, routine, v)); }
                }
            }
            Validate();
        }

        private FrameworkElement ValueRow(DraftStep step, RoutineEntry routine, DraftValue v)
        {
            RoutineParameter p = routine != null ? routine.Definition.Parameters.Find(x => x.Name == v.Name) : null;
            var panel = new StackPanel();
            Grid row = Columns();
            var name = new TextBlock { Text = v.Name, VerticalAlignment = VerticalAlignment.Center, ToolTip = p == null ? null : p.Description, TextTrimming = TextTrimming.CharacterEllipsis };
            Place(row, name, 0);

            var from = new ComboBox { Margin = new Thickness(0, 0, 8, 0), IsEnabled = _editable && p != null };
            var choices = new List<Tuple<ValueSource, int>>();
            Action<string, ValueSource, int> choice = (text, source, number) =>
            {
                from.Items.Add(text);
                choices.Add(Tuple.Create(source, number));
                if (v.Source == source && (source != ValueSource.FromStep || v.FromStep == number)) { from.SelectedIndex = from.Items.Count - 1; }
            };
            choice("Fixed", ValueSource.Fixed, 0);
            choice("Ask me at start", ValueSource.Ask, 0);
            for (int i = 0; i < _step; i++)
            {
                RoutineEntry earlier = _draft.RoutineOf(_draft.Steps[i]);
                choice("From step " + (i + 1) + (earlier != null ? ": " + earlier.DisplayName : ""), ValueSource.FromStep, i + 1);
            }
            if (v.Source == ValueSource.Custom) { choice("Set by Claude (kept)", ValueSource.Custom, 0); }
            from.SelectionChanged += (s, e) =>
            {
                if (from.SelectedIndex < 0) { return; }
                Tuple<ValueSource, int> picked = choices[from.SelectedIndex];
                if (picked.Item1 != v.Source)
                {
                    v.Text = picked.Item1 == ValueSource.Ask ? v.Name : picked.Item1 == ValueSource.Fixed ? v.RawText ?? "" : "";
                }
                v.Source = picked.Item1;
                v.FromStep = picked.Item2;
                Edited();
                ShowValues();
            };
            Place(row, from, 1);

            string note = null;
            FrameworkElement editor;
            if (p == null)
            {
                var remove = UiTheme.MakeButton("Remove this value", false, 120);
                remove.HorizontalAlignment = HorizontalAlignment.Left;
                remove.IsEnabled = _editable;
                remove.Click += (s, e) => { step.Values.Remove(v); Edited(); ShowValues(); };
                editor = remove;
            }
            else if (v.Source == ValueSource.Fixed)
            {
                string fallback = p.Default != null ? "Empty = the routine's default (" + ParameterTable.Text(p, p.Default) + ")" : p.Required ? "Required" : "Empty = no value";
                if (p.Type == RoutineParamType.Bool || p.Type == RoutineParamType.Choice)
                {
                    var box = new ComboBox { IsEnabled = _editable, ToolTip = fallback };
                    box.Items.Add("");
                    if (p.Type == RoutineParamType.Bool) { box.Items.Add("Yes"); box.Items.Add("No"); }
                    else { foreach (string o in p.Options) { box.Items.Add(o); } }
                    if (v.Text.Length > 0 && !box.Items.Contains(v.Text)) { box.Items.Add(v.Text); }
                    box.SelectedItem = v.Text;
                    box.SelectionChanged += (s, e) => { v.Text = box.SelectedItem as string ?? ""; Edited(); };
                    editor = box;
                }
                else
                {
                    var box = UiTheme.MakeBox(false, false);
                    box.Text = v.Text;
                    box.IsReadOnly = !_editable;
                    box.ToolTip = fallback;
                    box.TextChanged += (s, e) => { v.Text = box.Text; Edited(); };
                    editor = box;
                    if (p.Type == RoutineParamType.ElementId || p.Type == RoutineParamType.ElementIds)
                    {
                        var withPick = new DockPanel();
                        var pick = UiTheme.MakeButton("Use selection", false, 90);
                        pick.IsEnabled = _editable;
                        pick.Click += (s, e) => box.Text = ParameterInput.IdsToText(RoutineRunFlow.SelectedIds(_uiapp));
                        DockPanel.SetDock(pick, Dock.Right);
                        withPick.Children.Add(pick);
                        withPick.Children.Add(box);
                        editor = withPick;
                    }
                }
                note = fallback + (p.Type == RoutineParamType.LengthMm ? ", in mm." : ".");
            }
            else if (v.Source == ValueSource.Ask)
            {
                var box = UiTheme.MakeBox(false, false);
                box.Text = v.Text;
                box.IsReadOnly = !_editable;
                box.TextChanged += (s, e) => { v.Text = box.Text; Edited(); };
                editor = box;
                note = "Question name. Steps with the same name are asked once.";
            }
            else if (v.Source == ValueSource.FromStep)
            {
                var box = new ComboBox { IsEditable = true, IsEnabled = _editable };
                if (v.FromStep > 0 && v.FromStep <= _draft.Steps.Count)
                {
                    RoutineEntry source = _draft.RoutineOf(_draft.Steps[v.FromStep - 1]);
                    if (source != null) { foreach (string n in _outputs.Load(RoutineMenu.KeyOf(source.Store, source.Id))) { box.Items.Add(n); } }
                }
                box.Text = v.Text;
                box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => { v.Text = box.Text; Edited(); }));
                box.SelectionChanged += (s, e) => { var picked = box.SelectedItem as string; if (picked != null) { v.Text = picked; Edited(); } };
                editor = box;
                note = "The name of a value step " + v.FromStep + " returns; empty = all it returns. Names appear after a test run."
                    + (p.Type == RoutineParamType.LengthMm ? " It must be in mm (Revit itself returns feet)." : "");
            }
            else
            {
                editor = UiTheme.Label("Kept as Claude saved it. Choose another source to replace it.");
            }
            Place(row, editor, 2);
            panel.Children.Add(row);

            if (note != null)
            {
                Grid under = Columns();
                TextBlock hint = UiTheme.Label(note);
                hint.FontSize = 11;
                SetColumnSpan(hint, 1);
                Place(under, hint, 2);
                panel.Children.Add(under);
            }
            var error = new TextBlock { Foreground = UiTheme.Orange, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 4) };
            _valueErrors[v.Name] = error;
            panel.Children.Add(error);
            return panel;
        }

        // ------------------------------------------------------------------ checks and buttons

        private void Edited()
        {
            if (_loading || _draft == null || !_editable) { return; }
            IsDirty = true;
            Validate();
        }

        private List<DraftProblem> Validate()
        {
            var problems = new List<DraftProblem>();
            if (_draft != null) { _draft.ToRecipe(problems); }
            foreach (var kv in _valueErrors)
            {
                DraftProblem p = problems.Find(x => x.Step == _step + 1 && x.Parameter == kv.Key);
                kv.Value.Text = p == null ? "" : p.Text;
                kv.Value.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_draft != null) { _messages.Text = string.Join("\n", problems.ConvertAll(x => x.ToString()).ToArray()); }
            UpdateButtons(problems.Count == 0);
            return problems;
        }

        private void UpdateButtons(bool fine)
        {
            bool draft = _draft != null;
            foreach (Button b in _stepButtons) { b.IsEnabled = draft && _editable; }
            _test.IsEnabled = draft && fine;
            _save.IsEnabled = draft && _editable && IsDirty && fine;
            _run.IsEnabled = draft && _current != null && !IsDirty && fine;
            _run.ToolTip = IsDirty || _current == null ? "Save first: Run uses the saved workflow" : "Run this workflow now";
            _delete.IsEnabled = _current != null && Writable(_current.Store);
            _delete.ToolTip = "Move the workflow to .trash (it is never erased)";
            _duplicate.IsEnabled = _current != null && _current.Definition != null && !IsDirty;
            _duplicate.ToolTip = "Copy into your own workflows";

            Pin target = null;
            if (_current != null)
            {
                RecipeDefinition d = _current.Definition;
                target = new Pin
                {
                    Kind = Pin.Workflow, Store = _current.Store, Id = _current.Id,
                    Name = PinText.Prefill(d != null ? d.Name : _current.Id), Icon = "list",
                    Tip = d != null ? d.Description ?? "" : ""
                };
            }
            _pinBar.Show(target, _current != null && _current.Definition != null && StepData.IsWorkflow(_current.Definition) && !IsDirty);
        }

        // ------------------------------------------------------------------ actions

        private void OnNew()
        {
            if (!ConfirmDiscard()) { return; }
            _loading = true;
            try { _list.SelectedItem = null; } finally { _loading = false; }
            _currentRow = null;
            _current = null;
            _editable = true;
            _draft = new WorkflowDraft(Find) { Name = "New workflow", Author = Environment.UserName };
            IsDirty = true;
            Bind(null);
            _name.Focus();
            _name.SelectAll();
        }

        private void OnAddStep()
        {
            if (_draft == null) { return; }
            var picker = new RoutinePickerWindow(Handle, _routineList);
            if (picker.ShowDialog() != true) { return; }
            _draft.Add(picker.Picked);
            _step = _draft.Steps.Count - 1;
            IsDirty = true;
            ShowSteps();
        }

        private void OnRemoveStep()
        {
            if (_draft == null || _step < 0 || _step >= _draft.Steps.Count) { return; }
            _draft.Remove(_step);
            _step = Math.Min(_step, _draft.Steps.Count - 1);
            IsDirty = true;
            ShowSteps();
        }

        private void OnMoveStep(int by)
        {
            if (_draft == null || !_draft.Move(_step, by)) { return; }
            _step += by;
            IsDirty = true;
            ShowSteps();
        }

        private void OnSave()
        {
            if (_draft == null || !_editable || Validate().Count > 0) { return; }
            string storeName = _current != null ? _current.Store : RoutineStore.Personal;
            try
            {
                RecipeStore store = _workflows.Catalog.StoreByName(storeName);
                bool existing = _draft.Id != null;
                if (!existing) { _draft.Id = WorkflowDraft.FreeId(store, _draft.Name); }
                RecipeDefinition recipe = _draft.ToRecipe(new List<DraftProblem>());
                RecipeEntry saved;
                try { saved = store.Save(recipe, existing); }
                catch (RecipeException) { if (!existing) { _draft.Id = null; } throw; }
                _audit("save_workflow", saved.Id, saved.Store, "saved", "saved workflow " + saved.Id);
                Reload(KeyOf(saved));
                RoutinesRibbon.RefreshNow();
                _messages.Text = "Saved. It is in the Routines dropdown under Workflows.";
            }
            catch (RecipeException ex) { _messages.Text = "Not saved: " + ex.Message; }
        }

        private void OnRun(bool testRun)
        {
            if (_draft == null || Validate().Count > 0) { return; }
            if (!testRun && (IsDirty || _current == null)) { _messages.Text = "Save first: Run uses the saved workflow."; return; }
            RecipeDefinition recipe = testRun ? _draft.ToRecipe(new List<DraftProblem>()) : _current.Definition;
            // A workflow that was never saved still needs an id to pass the checks.
            if (recipe.Id == null) { recipe.Id = "new-workflow"; }
            try { WorkflowRunFlow.Run(_uiapp, recipe, _current != null ? _current.Store : RoutineStore.Personal, testRun, Handle); }
            catch (Exception ex)
            {
                // An exception that leaves a button handler would take Revit down.
                Logger.Error("routines", "Running the workflow failed: " + ex);
                _messages.Text = "The workflow could not be run: " + ex.Message;
            }
            RefreshRoutines();   // names returned by the run can now be offered
        }

        private void OnDuplicate()
        {
            if (_current == null || _current.Definition == null) { return; }
            try
            {
                RecipeStore personal = _workflows.Catalog.Personal;
                RecipeDefinition copy = RecipeJson.FromJson(RecipeJson.ToJson(_current.Definition));
                string name = copy.Name + " (copy)";
                copy.Name = name.Length > RoutineValidation.MaxNameLength ? name.Substring(0, RoutineValidation.MaxNameLength) : name;
                copy.Id = WorkflowDraft.FreeId(personal, _current.Id);
                RecipeEntry saved = personal.Save(copy, false);
                _audit("duplicate_workflow", saved.Id, saved.Store, "saved", "copied " + KeyOf(_current));
                Reload(KeyOf(saved));
                RoutinesRibbon.RefreshNow();
                _messages.Text = "Copied to your workflows.";
            }
            catch (RecipeException ex) { _messages.Text = "Not copied: " + ex.Message; }
        }

        private void OnDelete()
        {
            if (_current == null) { return; }
            string name = _current.Definition != null ? _current.Definition.Name : _current.Id;
            var td = new TaskDialog("BIMRadar Workflows");
            td.MainInstruction = "Delete \"" + name + "\"?";
            td.MainContent = "The workflow (" + _current.Store + " store) is moved to the .trash folder of its store, not erased. Its routines stay."
                + (_current.Store == RoutineStore.Team ? "\n\nIt is a TEAM workflow: it disappears for everyone who uses this folder." : "");
            td.MainIcon = TaskDialogIcon.TaskDialogIconWarning;
            td.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            td.DefaultButton = TaskDialogResult.No;
            if (td.Show() != TaskDialogResult.Yes) { return; }
            try
            {
                _workflows.Catalog.StoreByName(_current.Store).MoveToTrash(_current.Id);
                _audit("delete_workflow", _current.Id, _current.Store, "deleted", "moved to .trash");
                _current = null;
                Reload(null);
                RoutinesRibbon.RefreshNow();
                _messages.Text = "Moved to .trash.";
            }
            catch (RecipeException ex) { _messages.Text = "Not deleted: " + ex.Message; }
        }
    }
}
