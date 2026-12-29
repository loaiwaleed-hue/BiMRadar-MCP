using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Matrix;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;
using Binding = System.Windows.Data.Binding;
using Grid = System.Windows.Controls.Grid;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using UIApplication = Autodesk.Revit.UI.UIApplication;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>
    /// Clashes > Clash matrix: which matrix element every type of the model is, and one button that writes the codes into
    /// a shared parameter. Optional: without it the Navisworks window finds elements by category and file. Modal, so its
    /// clicks run in the API context it was opened in.
    /// </summary>
    internal sealed class MatrixCodesWindow : Window
    {
        private const string Caption = "BIMRadar clash matrix";

        public sealed class Row : INotifyPropertyChanged
        {
            internal CodeRow Data;
            internal int Element = -1;
            /// <summary>Set by hand or read from the model; a new suggestion leaves it alone.</summary>
            internal bool Fixed;
            private string _code = "";

            public string Category { get { return Data.Category; } }
            public string Type { get { return Data.Family.Length == 0 || Data.Family == Data.Type ? Data.Type : Data.Family + " : " + Data.Type; } }
            public string System { get { return Data.System; } }
            public int Count { get { return Data.Instances.Count; } }
            public string Now { get { return Data.Mixed ? "(several)" : Data.Current ?? ""; } }
            public string Code
            {
                get { return _code; }
                internal set
                {
                    _code = value;
                    PropertyChangedEventHandler changed = PropertyChanged;
                    if (changed != null) { changed(this, new PropertyChangedEventArgs("Code")); }
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private readonly UIApplication _app;
        private readonly Document _doc;
        private readonly string _key;
        private readonly MatrixRecent _recent;

        private readonly TextBlock _path = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ComboBox _tables = new ComboBox { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(6, 4, 6, 4) };
        private readonly ComboBox _parameter = new ComboBox { IsEditable = true, Width = 260, Padding = new Thickness(6, 4, 6, 4) };
        private readonly RadioButton _types = new RadioButton { Content = "on types", Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsChecked = true };
        private readonly RadioButton _instances = new RadioButton { Content = "on instances", Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _state = new TextBlock { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap };
        private readonly WrapPanel _disciplines = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBox _filter = UiTheme.MakeBox(false, false);
        private readonly CheckBox _open = new CheckBox { Content = "Only rows without a matrix element", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        private readonly ListView _list = new ListView { SelectionMode = SelectionMode.Extended, BorderBrush = UiTheme.Line, Margin = new Thickness(0, 8, 0, 8) };
        private readonly ComboBox _element = new ComboBox { Width = 340, Padding = new Thickness(6, 4, 6, 4), MaxDropDownHeight = 420 };
        private readonly CheckBox _replace = new CheckBox { Content = "Replace other values that are there already", VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _fill;
        private readonly Button _check;

        private List<ClashMatrix> _found = new List<ClashMatrix>();
        private ClashMatrix _matrix;
        private List<Row> _rows = new List<Row>();
        private string _readFor;
        private bool _filling;
        /// <summary>Set by 'Update Navisworks'; runs once this window is closed, so that nothing modal is in the way.</summary>
        private NavisworksUpdateWindow.Job _update;

        /// <summary>Opens the window and waits until it is closed. API context only. Never throws.</summary>
        internal static void Open(UIApplication app)
        {
            try
            {
                if (app.ActiveUIDocument == null || app.ActiveUIDocument.Document.IsFamilyDocument)
                {
                    TaskDialog.Show(Caption, "Open a project first.");
                    return;
                }
                var window = new MatrixCodesWindow(app);
                window.ShowDialog();
                if (window._update != null) { NavisworksUpdateWindow.Run(app, window._update); }
            }
            catch (Exception ex)
            {
                Logger.Error(Host.LastRoute, "Matrix window: " + ex);
                TaskDialog.Show(Caption, "The window could not be opened: " + ex.Message);
            }
        }

        private MatrixCodesWindow(UIApplication app)
        {
            _app = app;
            _doc = app.ActiveUIDocument.Document;
            _key = string.IsNullOrEmpty(_doc.PathName) ? _doc.Title : _doc.PathName;
            _recent = MatrixRecent.Load(MatrixRecent.DefaultPath(), _key);
            UiTheme.StyleWindow(this, RoutineRunFlow.OwnerHandle(app), Caption + " - " + _doc.Title);
            Width = 1000;
            Height = 720;
            MinWidth = 820;
            MinHeight = 520;

            Button choose = UiTheme.MakeButton("Choose Excel\u2026", false, 110);
            choose.Margin = new Thickness(0);
            choose.Click += (s, e) => Safe(Choose);
            var file = new DockPanel();
            file.Children.Add(choose);
            file.Children.Add(_path);

            var parameter = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            parameter.Children.Add(new TextBlock { Text = "Write the codes to", Width = 130, VerticalAlignment = VerticalAlignment.Center });
            parameter.Children.Add(_parameter);
            parameter.Children.Add(_types);
            parameter.Children.Add(_instances);
            parameter.Children.Add(_state);

            var search = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            search.Children.Add(new TextBlock { Text = "Filter", Width = 130, VerticalAlignment = VerticalAlignment.Center });
            _filter.Width = 260;
            search.Children.Add(_filter);
            search.Children.Add(_open);

            var top = new StackPanel();
            foreach (UIElement e in new UIElement[] { file, _tables, parameter, _disciplines, search }) { top.Children.Add(e); }

            var grid = new GridView();
            grid.Columns.Add(Column("Category", "Category", 170));
            grid.Columns.Add(Column("Family and type", "Type", 300));
            grid.Columns.Add(Column("System", "System", 140));
            grid.Columns.Add(Column("Elements", "Count", 65));
            grid.Columns.Add(Column("In the model now", "Now", 110));
            grid.Columns.Add(Column("Matrix element", "Code", 150));
            _list.View = grid;

            Button set = UiTheme.MakeButton("Set for selected rows", false, 150);
            set.Click += (s, e) => Safe(() => SetSelected(_element.SelectedIndex));
            Button clear = UiTheme.MakeButton("Clear", false, 70);
            clear.Click += (s, e) => Safe(() => SetSelected(-1));
            Button again = UiTheme.MakeButton("Suggest again", false, 110);
            again.Click += (s, e) => Safe(() => { foreach (Row r in _rows) { r.Fixed = false; } Suggest(); });
            var choice = new DockPanel { LastChildFill = false };
            foreach (UIElement e in new UIElement[] { _element, set, clear, again }) { choice.Children.Add(e); }

            _fill = UiTheme.MakeButton("Fill the model\u2026", true, 130);
            _fill.Click += (s, e) => Safe(Fill);
            _check = UiTheme.MakeButton("Check model", false, 110);
            _check.ToolTip = "Is the model ready for the export to Navisworks? Changes nothing.";
            _check.Click += (s, e) => Safe(Check);
            Button update = UiTheme.MakeButton("Update Navisworks", false, 140);
            update.ToolTip = "Export the NWC again over the same file and load it in the open Navisworks. This window closes.";
            update.Click += (s, e) => Safe(UpdateNavisworks);
            Button change = UiTheme.MakeButton("NWC settings\u2026", false, 110);
            change.ToolTip = "The NWC file, the 3D view and the export settings, saved for this model";
            change.Click += (s, e) => Safe(() => NavisworksUpdateWindow.Change(_app, new WindowInteropHelper(this).Handle));
            Button close = UiTheme.MakeButton("Close", false, 90);
            close.IsCancel = true;
            var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(close, Dock.Right);
            DockPanel.SetDock(_fill, Dock.Right);
            DockPanel.SetDock(_check, Dock.Right);
            DockPanel.SetDock(update, Dock.Right);
            DockPanel.SetDock(change, Dock.Right);
            bottom.Children.Add(close);
            bottom.Children.Add(_fill);
            bottom.Children.Add(_check);
            bottom.Children.Add(update);
            bottom.Children.Add(change);
            bottom.Children.Add(_summary);
            _replace.Margin = new Thickness(0, 12, 0, 0);
            var foot = new StackPanel();
            foreach (UIElement e in new UIElement[] { choice, _replace, bottom }) { foot.Children.Add(e); }

            var all = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            all.Children.Add(top);
            all.Children.Add(foot);
            all.Children.Add(_list);
            Content = all;

            _path.Text = "Choose the clash matrix of the project (.xlsx).";
            _tables.SelectionChanged += (s, e) => { if (!_filling) { Safe(() => Use(_tables.SelectedIndex)); } };
            _types.Checked += (s, e) => { if (!_filling) { Safe(ReadModel); } };
            _instances.Checked += (s, e) => { if (!_filling) { Safe(ReadModel); } };
            _parameter.SelectionChanged += (s, e) => { if (!_filling) { Dispatcher.BeginInvoke(new Action(() => Safe(ParameterChanged))); } };
            _parameter.LostKeyboardFocus += (s, e) => Safe(ParameterChanged);
            _filter.TextChanged += (s, e) => Safe(ShowRows);
            _open.Click += (s, e) => Safe(ShowRows);
            _replace.Click += (s, e) => Safe(Summarize);
            Loaded += (s, e) => Safe(() =>
            {
                Summarize();
                if (_recent.File != null && File.Exists(_recent.File)) { OpenFile(_recent.File, true); }
            });
        }

        private static GridViewColumn Column(string header, string path, double width)
        {
            return new GridViewColumn { Header = header, Width = width, DisplayMemberBinding = new Binding(path) };
        }

        /// <summary>No exception may reach Revit from a window event.</summary>
        private static void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                Logger.Error(Host.LastRoute, "Matrix window: " + ex);
                TaskDialog.Show(Caption, ex.Message);
            }
        }

        // ------------------------------------------------------------------ the file

        private void Choose()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Clash matrix", Filter = "Excel (*.xlsx;*.xlsm)|*.xlsx;*.xlsm" };
            if (_recent.File != null && Directory.Exists(Path.GetDirectoryName(_recent.File))) { dialog.InitialDirectory = Path.GetDirectoryName(_recent.File); }
            if (dialog.ShowDialog(this) == true) { OpenFile(dialog.FileName, false); }
        }

        private void OpenFile(string file, bool remembered)
        {
            List<ClashMatrix> found = MatrixReader.Find(XlsxReader.Read(file));
            if (found.Count == 0)
            {
                TaskDialog.Show(Caption, "No clash matrix was found in this file.\n\nBIMRadar looks for a grid with the same elements along the top and the side, or a list with a clash test name and a priority or type.");
                return;
            }
            _found = found;
            _path.Text = file;
            _path.ToolTip = file;
            _recent.File = file;
            _filling = true;
            try
            {
                _tables.Items.Clear();
                foreach (ClashMatrix m in found) { _tables.Items.Add(m.Title); }
                int index = remembered ? found.FindIndex(m => m.Sheet == _recent.Sheet && m.IsGrid == _recent.IsGrid) : 0;
                _tables.SelectedIndex = Math.Max(0, index);
            }
            finally { _filling = false; }
            Use(_tables.SelectedIndex);
        }

        private void Use(int index)
        {
            if (index < 0) { return; }
            _matrix = _found[index];
            _recent.Sheet = _matrix.Sheet;
            _recent.IsGrid = _matrix.IsGrid;
            _filling = true;
            try
            {
                _element.Items.Clear();
                foreach (MatrixElement e in _matrix.Elements) { _element.Items.Add(Shown(e)); }
                _element.SelectedIndex = _matrix.Elements.Count > 0 ? 0 : -1;

                string name = ParameterName();
                _parameter.Items.Clear();
                foreach (string p in _matrix.Parameters.Concat(new[] { MatrixParameter.DefaultName }).Distinct(StringComparer.OrdinalIgnoreCase)) { _parameter.Items.Add(p); }
                // What the model has already comes first; the old default name is not offered for new ones.
                if (name.Length == 0 && _recent.Parameter != MatrixParameter.OldName) { name = _recent.Parameter ?? ""; }
                string holds = Detected();
                if (holds == null && MatrixCodes.Find(_doc, MatrixParameter.OldName).Exists) { holds = MatrixParameter.OldName; }
                if (holds != null && !_parameter.Items.Contains(holds)) { _parameter.Items.Insert(0, holds); }
                _parameter.Text = holds ?? (name.Length > 0 ? name : null) ?? _matrix.Parameters.FirstOrDefault(p => MatrixCodes.Find(_doc, p).Exists) ?? _matrix.Parameters.FirstOrDefault() ?? MatrixParameter.DefaultName;

                _disciplines.Children.Clear();
                IList<string> disciplines = _matrix.Disciplines;
                if (disciplines.Count > 1)
                {
                    _disciplines.Children.Add(new TextBlock { Text = "In this model", Width = 130 });
                    foreach (string d in disciplines)
                    {
                        var box = new CheckBox { Content = d, Tag = d, Margin = new Thickness(0, 0, 16, 4), IsChecked = _recent.Disciplines == null || _recent.Disciplines.Contains(d, StringComparer.OrdinalIgnoreCase) };
                        box.Click += (s, e) => Safe(Suggest);
                        _disciplines.Children.Add(box);
                    }
                }
            }
            finally { _filling = false; }
            Forget();
            ParameterChanged();
        }

        /// <summary>A help only: when it fails, the names of the matrix are used.</summary>
        private string Detected()
        {
            try { return MatrixCodes.Detect(_doc, _matrix); }
            catch (Exception ex)
            {
                Logger.Error(Host.LastRoute, "Looking for the parameter with the codes: " + ex.Message);
                return null;
            }
        }

        private static string Shown(MatrixElement e) { return string.IsNullOrEmpty(e.Code) ? e.Label : e.Code + "   " + e.Label; }

        // ------------------------------------------------------------------ the parameter and the model

        private string ParameterName() { return (_parameter.Text ?? "").Trim(); }

        private bool OnTypes { get { return _types.IsChecked == true; } }

        private void ParameterChanged()
        {
            string name = ParameterName();
            if (_matrix == null || name == _readFor) { return; }
            CodeParameter there = MatrixCodes.Find(_doc, name);
            _filling = true;
            try
            {
                if (there.Exists) { _types.IsChecked = there.OnTypes; _instances.IsChecked = !there.OnTypes; }
                else if (_readFor == null) { _types.IsChecked = _recent.OnTypes; _instances.IsChecked = !_recent.OnTypes; }
            }
            finally { _filling = false; }
            // One parameter is either on types or on instances for the whole model.
            _types.IsEnabled = _instances.IsEnabled = !there.Exists;
            _state.Text = MatrixParameter.Problem(name) ?? (there.Exists ? there.IsText ? "is in this model already" : "is in this model already, but not as text" : "will be added as a shared parameter");
            ReadModel(name);
        }

        private void ReadModel() { ReadModel(_readFor ?? ParameterName()); }

        private void ReadModel(string parameter)
        {
            if (_matrix == null) { return; }
            var byHand = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Row r in _rows.Where(r => r.Fixed)) { byHand[KeyOf(r.Data)] = r.Element; }
            // Nothing old stays behind when the reading fails: it could be filled with the wrong codes.
            Forget();
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                _rows = MatrixCodes.Rows(_doc, parameter, OnTypes).Select(d => new Row { Data = d }).ToList();
                foreach (Row r in _rows)
                {
                    int known;
                    if (byHand.TryGetValue(KeyOf(r.Data), out known)) { r.Element = known; r.Fixed = true; }
                }
            }
            finally { Mouse.OverrideCursor = null; }
            _readFor = parameter;
            Suggest();
        }

        /// <summary>Drops the rows; the next <see cref="ParameterChanged"/> reads again.</summary>
        private void Forget()
        {
            _rows = new List<Row>();
            _readFor = null;
            ShowRows();
        }

        private static string KeyOf(CodeRow r) { return r.Category + "\n" + r.Family + "\n" + r.Type + "\n" + r.System; }

        // ------------------------------------------------------------------ which element is what

        private void Suggest()
        {
            if (_matrix == null) { return; }
            List<string> disciplines = Checked();
            var matcher = new MatrixMatcher(_matrix, disciplines);
            foreach (Row r in _rows)
            {
                if (!r.Fixed)
                {
                    // A code that is in the model already says it best.
                    int index = r.Data.Current == null || r.Data.Mixed ? -1 : Unique(r.Data.Current);
                    r.Element = index >= 0 ? index : matcher.Suggest(r.Data.Category, r.Data.Family, r.Data.Type, r.Data.Systems == 1 ? r.Data.System : null);
                }
                Show(r);
            }
            ShowRows();
        }

        private int Unique(string value)
        {
            List<int> hits = Enumerable.Range(0, _matrix.Elements.Count).Where(i => string.Equals(_matrix.Elements[i].Value, value.Trim(), StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            return hits.Count == 1 ? hits[0] : -1;
        }

        /// <summary>The disciplines ticked; null for all.</summary>
        private List<string> Checked()
        {
            List<CheckBox> boxes = _disciplines.Children.OfType<CheckBox>().ToList();
            return boxes.Count == 0 || boxes.All(b => b.IsChecked == true) ? null : boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToList();
        }

        private void Show(Row r) { r.Code = r.Element < 0 ? "" : Shown(_matrix.Elements[r.Element]); }

        private void SetSelected(int element)
        {
            if (_matrix == null) { return; }
            List<Row> selected = _list.SelectedItems.Cast<Row>().ToList();
            if (selected.Count == 0) { TaskDialog.Show(Caption, "Select one or more rows first; hold Ctrl or Shift to select several."); return; }
            foreach (Row r in selected) { r.Element = element; r.Fixed = true; Show(r); }
            Summarize();
        }

        private void ShowRows()
        {
            string[] words = _filter.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            _list.ItemsSource = _rows.Where(r => _open.IsChecked != true || r.Element < 0)
                .Where(r => { string text = r.Category + " " + r.Type + " " + r.System + " " + r.Now + " " + r.Code; return words.All(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); }).ToList();
            Summarize();
        }

        // ------------------------------------------------------------------ check

        private void Check()
        {
            string name = ParameterName(), problem = MatrixParameter.Problem(name);
            if (problem != null) { TaskDialog.Show(Caption, problem); return; }
            // Always read again: what counts is what is in the model now. Choices made by hand stay.
            if (name == _readFor) { ReadModel(name); } else { ParameterChanged(); }
            CheckResult result;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                List<CheckRow> rows = MatrixCodes.CheckRows(_doc, _rows.Select(r => new KeyValuePair<CodeRow, int>(r.Data, r.Element)), name, OnTypes);
                result = ModelCheck.Run(_matrix, rows, name, MatrixCodes.State(_doc, name), OnTypes, Checked());
            }
            finally { Mouse.OverrideCursor = null; }
            ShowCheck(result);
        }

        private void ShowCheck(CheckResult result)
        {
            var window = new Window { Width = 620, Height = 560, MinWidth = 420, MinHeight = 320 };
            UiTheme.StyleWindow(window, new WindowInteropHelper(this).Handle, "Check model - " + _doc.Title);

            var top = new StackPanel();
            top.Children.Add(new TextBlock { Text = result.Headline, FontWeight = FontWeights.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = result.Ready ? UiTheme.Ink : UiTheme.Orange });
            top.Children.Add(new TextBlock
            {
                Text = "Codes are as the model has them now. 'No code yet' and 'no matrix element chosen' follow the choices in the matrix window, also those not filled into the model.",
                TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Muted, Margin = new Thickness(0, 6, 0, 0)
            });
            var picked = new TextBlock { Text = "Click a line to select its elements in Revit.", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

            var tree = new TreeView { BorderBrush = UiTheme.Line, Margin = new Thickness(0, 8, 0, 8) };
            foreach (CheckGroup group in result.Groups)
            {
                var head = new TreeViewItem { Header = new TextBlock { Text = group.Title, FontWeight = FontWeights.SemiBold }, IsExpanded = group.Kind != CheckKind.NoElement };
                foreach (CheckLine line in group.Lines) { head.Items.Add(new TreeViewItem { Header = line.Text, Tag = line }); }
                tree.Items.Add(head);
            }
            tree.SelectedItemChanged += (s, e) => Safe(() =>
            {
                var item = tree.SelectedItem as TreeViewItem;
                var line = item == null ? null : item.Tag as CheckLine;
                if (line == null) { return; }
                if (line.Elements.Count == 0) { picked.Text = "There is nothing to select for this line."; return; }
                _app.ActiveUIDocument.Selection.SetElementIds(line.Elements.Select(id => ElementResolver.MakeId(id)).ToList());
                picked.Text = line.Elements.Count.ToString("N0", CultureInfo.CurrentCulture) + " element(s) selected in Revit. They stay selected when you close these windows.";
            });

            Button close = UiTheme.MakeButton("Close", false, 90);
            close.IsCancel = true;
            var bottom = new DockPanel();
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            bottom.Children.Add(picked);

            var all = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            all.Children.Add(top);
            all.Children.Add(bottom);
            all.Children.Add(tree);
            window.Content = all;
            window.ShowDialog();
        }

        // ------------------------------------------------------------------ to Navisworks

        private void UpdateNavisworks()
        {
            // Only what the user chose here: filling is optional, and suggestions are not choices.
            int open = NwcRules.NotFilled(ToFill().Where(r => r.Fixed).Select(r => new KeyValuePair<string, string>(r.Data.Mixed ? null : r.Data.Current, _matrix.Elements[r.Element].Value)));
            if (open > 0)
            {
                var ask = new TaskDialog(Caption)
                {
                    MainInstruction = "Export without your choices?", MainContent = NwcRules.NotFilledText(open),
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No
                };
                if (ask.Show() != TaskDialogResult.Yes) { return; }
            }
            _update = NavisworksUpdateWindow.Prepare(_app, new WindowInteropHelper(this).Handle);
            if (_update != null) { Close(); }
        }

        // ------------------------------------------------------------------ fill

        private List<Row> ToFill() { return _rows.Where(r => r.Element >= 0 && !(OnTypes && r.Data.NoType)).ToList(); }

        private void Summarize()
        {
            _fill.IsEnabled = _check.IsEnabled = _matrix != null;
            if (_matrix == null) { _summary.Text = "Optional: without it, Navisworks finds the elements by category and model file."; return; }
            List<Row> fill = ToFill();
            int without = _rows.Count(r => r.Element < 0), mixed = OnTypes ? fill.Count(r => r.Data.Systems > 1) : 0;
            _summary.Text = fill.Count + " of " + _rows.Count + " rows have a matrix element" + (without == 0 ? "." : "; " + without + " will stay empty.")
                + (mixed == 0 ? "" : "  " + mixed + " type(s) are used in several systems and get one code only; use 'on instances' if the matrix separates systems.");
        }

        private void Fill()
        {
            ParameterChanged();
            string name = ParameterName(), problem = MatrixParameter.Problem(name);
            if (problem != null) { TaskDialog.Show(Caption, problem); return; }
            List<Row> rows = ToFill();
            if (rows.Count == 0) { TaskDialog.Show(Caption, "No row has a matrix element yet. Select rows, choose the element and press 'Set for selected rows'."); return; }
            bool replace = _replace.IsChecked == true;
            var values = rows.Select(r => new KeyValuePair<CodeRow, string>(r.Data, _matrix.Elements[r.Element].Value)).ToList();
            int other = values.Count(v => v.Key.HoldsOther(v.Value));
            List<string> shared = values.Select(v => v.Value).Distinct(StringComparer.OrdinalIgnoreCase).Where(v => _matrix.SharedValues.Contains(v, StringComparer.OrdinalIgnoreCase)).ToList();

            var ask = new TaskDialog(Caption)
            {
                MainInstruction = "Write the codes into '" + name + "'?",
                MainContent = (OnTypes ? rows.Count.ToString("N0", CultureInfo.CurrentCulture) + " types" : rows.Sum(r => r.Count).ToString("N0", CultureInfo.CurrentCulture) + " elements") + " get a code."
                    + (MatrixCodes.Find(_doc, name).Exists ? "" : "\nThe shared parameter is added to the model, " + (OnTypes ? "on types." : "on instances."))
                    + (other == 0 ? "" : "\n" + other + " row(s) hold another value already: " + (replace ? "it is replaced." : "it is kept."))
                    + (shared.Count == 0 ? "" : "\n\nThe matrix uses the same code for more than one element: " + string.Join(", ", shared.Take(5).ToArray()) + ". Navisworks cannot tell those apart by the code.")
                    + "\n\nCtrl+Z takes it back in one step.",
                CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel, DefaultButton = TaskDialogResult.Ok
            };
            if (ask.Show() != TaskDialogResult.Ok) { return; }

            Dictionary<string, object> reply;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                var op = new FillMatrixCodes(name, OnTypes, values, replace);
                var arguments = new Dictionary<string, object> { { "matrix", _recent.File }, { "table", _matrix.Sheet }, { "parameter", name }, { "on_types", OnTypes }, { "replace", replace }, { "dry_run", false } };
                var steps = new List<WriteStep<UIApplication>> { new WriteStep<UIApplication> { Op = op, Arguments = WriteRunner<UIApplication>.WithoutDryRun(arguments) } };
                reply = SafetyService.Runner.Execute(_app, new RevitUndoScope(_doc), _doc.Title, op.Name, arguments, op.ActionTitle, steps);
            }
            finally { Mouse.OverrideCursor = null; }

            _recent.Parameter = name;
            _recent.OnTypes = OnTypes;
            _recent.Disciplines = Checked();
            try { _recent.Save(MatrixRecent.DefaultPath(), _key); }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "Matrix choices not saved: " + ex.Message); }

            object value;
            var result = reply.TryGetValue("result", out value) ? value as Dictionary<string, object> : null;
            string text;
            if (result == null)
            {
                text = other == 0 || replace ? "Nothing to change: the codes are in the model already."
                    : "Nothing was changed: " + other + " row(s) hold other values, which are kept. Tick 'Replace other values that are there already' to overwrite them.";
            }
            else
            {
                Func<string, string, string> line = (key, after) => (int)result[key] == 0 ? "" : "\n" + result[key] + after;
                text = result["filled"] + (OnTypes ? " types" : " elements") + " filled." + line("keptOtherValue", " kept their other value.") + line("ownedByOthers", " belong to another user and were not changed.")
                    + line("refused", " could not be written.") + "\n\nNext: press Update Navisworks, then press Matrix in the Clashes panel there.";
            }
            _readFor = null;
            ParameterChanged();
            TaskDialog.Show(Caption, text);
        }
    }
}
