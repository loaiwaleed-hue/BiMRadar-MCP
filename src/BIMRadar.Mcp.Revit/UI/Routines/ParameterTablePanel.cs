using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>The Parameters tab of Manage: a table with Add, Edit, Remove, Move up and Move down.</summary>
    internal sealed class ParameterTablePanel : DockPanel
    {
        private readonly ListView _list = new ListView();
        private readonly List<Button> _buttons = new List<Button>();
        private List<ParameterRow> _rows = new List<ParameterRow>();
        private bool _readOnly;

        internal event EventHandler Changed;

        internal ParameterTablePanel()
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            AddButton(bar, "Add", () => Edit(-1));
            AddButton(bar, "Edit", () => { if (_list.SelectedIndex >= 0) { Edit(_list.SelectedIndex); } });
            AddButton(bar, "Remove", Remove);
            AddButton(bar, "Move up", () => Move(-1));
            AddButton(bar, "Move down", () => Move(1));
            SetDock(bar, Dock.Bottom);
            Children.Add(bar);

            var grid = new GridView();
            Column(grid, "Name", "NameLabel", 120);
            Column(grid, "Type", "TypeLabel", 95);
            Column(grid, "Default", "DefaultLabel", 100);
            Column(grid, "Required", "RequiredLabel", 65);
            Column(grid, "Description", "DescriptionLabel", 220);
            _list.View = grid;
            _list.SelectionMode = SelectionMode.Single;
            _list.BorderBrush = UiTheme.Line;
            _list.Background = UiTheme.White;
            _list.MouseDoubleClick += (s, e) => { if (!_readOnly && _list.SelectedIndex >= 0) { Edit(_list.SelectedIndex); } };
            Children.Add(_list);
        }

        private static void Column(GridView grid, string header, string path, double width)
        {
            grid.Columns.Add(new GridViewColumn { Header = header, Width = width, DisplayMemberBinding = new Binding(path) });
        }

        private void AddButton(Panel bar, string text, Action click)
        {
            Button b = UiTheme.MakeButton(text, false, 70);
            b.Margin = new Thickness(0, 0, 6, 0);
            b.Click += (s, e) => click();
            bar.Children.Add(b);
            _buttons.Add(b);
        }

        internal IList<ParameterRow> Rows { get { return _rows; } }

        internal void Show(List<ParameterRow> rows, bool readOnly)
        {
            _rows = rows;
            _readOnly = readOnly;
            foreach (Button b in _buttons) { b.IsEnabled = !readOnly; }
            Redraw(-1);
        }

        private void Redraw(int select)
        {
            _list.ItemsSource = null;
            _list.ItemsSource = _rows;
            _list.SelectedIndex = select;
        }

        private void Done(int select)
        {
            Redraw(select);
            if (Changed != null) { Changed(this, EventArgs.Empty); }
        }

        private void Edit(int index)
        {
            var others = new List<string>();
            for (int i = 0; i < _rows.Count; i++) { if (i != index) { others.Add(_rows[i].Name.Trim()); } }
            Window window = Window.GetWindow(this);
            var dialog = new ParameterEditWindow(window != null ? new WindowInteropHelper(window).Handle : IntPtr.Zero,
                index >= 0 ? _rows[index] : new ParameterRow(), others);
            if (dialog.ShowDialog() != true) { return; }
            if (index >= 0) { _rows[index] = dialog.Row; }
            else { _rows.Add(dialog.Row); index = _rows.Count - 1; }
            Done(index);
        }

        private void Remove()
        {
            int i = _list.SelectedIndex;
            if (i < 0) { return; }
            _rows.RemoveAt(i);
            Done(Math.Min(i, _rows.Count - 1));
        }

        private void Move(int by)
        {
            int i = _list.SelectedIndex, to = i + by;
            if (i < 0 || to < 0 || to >= _rows.Count) { return; }
            ParameterRow row = _rows[i];
            _rows[i] = _rows[to];
            _rows[to] = row;
            Done(to);
        }
    }

    /// <summary>One parameter: Name, Type, Default, Required, Description, and the options of a Choice.</summary>
    internal sealed class ParameterEditWindow : Window
    {
        private readonly TextBox _name = UiTheme.MakeBox(false, false);
        private readonly ComboBox _type = new ComboBox { Padding = new Thickness(4, 3, 4, 3) };
        private readonly TextBox _default = UiTheme.MakeBox(false, false);
        private readonly ComboBox _yesNo = new ComboBox { Padding = new Thickness(4, 3, 4, 3) };
        private readonly CheckBox _required = new CheckBox { Content = "Required (the person must give a value)", Margin = new Thickness(0, 10, 0, 0) };
        private readonly TextBox _description = UiTheme.MakeBox(false, false);
        private readonly TextBox _options = UiTheme.MakeBox(true, false);
        private readonly StackPanel _optionsPanel = new StackPanel();
        private readonly TextBlock _defaultHint = UiTheme.Label("");
        private readonly TextBlock _nameError = Problem();
        private readonly TextBlock _defaultError = Problem();
        private readonly TextBlock _optionsError = Problem();
        private readonly TextBlock _error = Problem();
        private readonly ParameterRow _before;

        internal ParameterRow Row { get; private set; }

        internal ParameterEditWindow(IntPtr owner, ParameterRow row, List<string> otherNames)
        {
            _before = row;
            UiTheme.StyleWindow(this, owner, "Parameter");
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;

            var root = new StackPanel { Margin = new Thickness(16) };
            Field(root, "Name (letters, digits and _)", _name, _nameError);
            foreach (RoutineParamType t in ParameterTable.Types) { _type.Items.Add(ParameterTable.FriendlyName(t)); }
            Field(root, "Type", _type, null);

            _optionsPanel.Children.Add(Spaced("Options, one per line"));
            _options.Height = 80;
            _optionsPanel.Children.Add(_options);
            _optionsPanel.Children.Add(_optionsError);
            root.Children.Add(_optionsPanel);

            root.Children.Add(Spaced("Default (may be empty)"));
            _yesNo.Items.Add("");
            _yesNo.Items.Add("Yes");
            _yesNo.Items.Add("No");
            root.Children.Add(_default);
            root.Children.Add(_yesNo);
            root.Children.Add(_defaultHint);
            root.Children.Add(_defaultError);
            root.Children.Add(_required);
            Field(root, "Description (shown to the person)", _description, null);
            root.Children.Add(_error);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancel = UiTheme.MakeButton("Cancel", false, 84);
            cancel.IsCancel = true;
            var ok = UiTheme.MakeButton("OK", true, 84);
            ok.IsDefault = true;
            ok.Click += (s, e) => OnOk(otherNames);
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);
            Content = root;

            _name.Text = row.Name;
            _default.Text = row.Default;
            _yesNo.SelectedItem = row.Default == "Yes" || row.Default == "No" ? row.Default : "";
            _required.IsChecked = row.Required;
            _description.Text = row.Description;
            _options.Text = row.Options;
            _type.SelectionChanged += (s, e) => ShowForType();
            _type.SelectedIndex = Array.IndexOf(ParameterTable.Types, row.Type);
            Loaded += (s, e) => _name.Focus();
        }

        private static TextBlock Problem()
        {
            return new TextBlock { Foreground = UiTheme.Orange, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0) };
        }

        private static TextBlock Spaced(string text)
        {
            TextBlock t = UiTheme.Label(text);
            t.Margin = new Thickness(0, 10, 0, 2);
            return t;
        }

        private static void Field(Panel root, string label, UIElement editor, UIElement error)
        {
            root.Children.Add(Spaced(label));
            root.Children.Add(editor);
            if (error != null) { root.Children.Add(error); }
        }

        private RoutineParamType SelectedType { get { return ParameterTable.Types[Math.Max(0, _type.SelectedIndex)]; } }

        private void ShowForType()
        {
            RoutineParamType t = SelectedType;
            _optionsPanel.Visibility = t == RoutineParamType.Choice ? Visibility.Visible : Visibility.Collapsed;
            _yesNo.Visibility = t == RoutineParamType.Bool ? Visibility.Visible : Visibility.Collapsed;
            _default.Visibility = t == RoutineParamType.Bool ? Visibility.Collapsed : Visibility.Visible;
            _defaultHint.Text = t == RoutineParamType.LengthMm ? "In millimetres."
                : t == RoutineParamType.Choice ? "One of the options."
                : t == RoutineParamType.ElementIds ? "Element ids separated by commas."
                : t == RoutineParamType.ElementId ? "One element id." : "";
        }

        private static void Set(TextBlock target, string text)
        {
            target.Text = text ?? "";
            target.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnOk(List<string> otherNames)
        {
            var row = new ParameterRow
            {
                Name = _name.Text.Trim(), Type = SelectedType, Required = _required.IsChecked == true,
                Default = SelectedType == RoutineParamType.Bool ? _yesNo.SelectedItem as string ?? "" : _default.Text,
                Description = _description.Text, Options = SelectedType == RoutineParamType.Choice ? _options.Text : "",
                Original = _before.Original
            };
            string error;
            RoutineParameter p = ParameterTable.ToParameter(row, out error);
            if (p != null && otherNames.Exists(n => string.Equals(n, row.Name, StringComparison.OrdinalIgnoreCase)))
            {
                error = "Another parameter already has this name.";
            }
            Set(_nameError, null);
            Set(_defaultError, null);
            Set(_optionsError, null);
            Set(_error, null);
            if (error != null)
            {
                bool name = error.IndexOf("name", StringComparison.OrdinalIgnoreCase) >= 0;
                TextBlock at = error.StartsWith("Default", StringComparison.Ordinal) ? _defaultError
                    : error.IndexOf("option", StringComparison.OrdinalIgnoreCase) >= 0 ? _optionsError
                    : name ? _nameError : _error;
                Set(at, error);
                return;
            }
            Row = row;
            DialogResult = true;
        }
    }
}
