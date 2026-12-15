using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// The small dialog the ribbon shows before a routine that has parameters runs: one typed input per parameter (text, number, whole number, check box,
    /// length in mm, choice, element ids with a "use the current selection" button), starting from the last values used. All reading and checking is done by
    /// <see cref="ParameterInput"/> / <see cref="ParameterBinder"/>, the same code run_routine uses, so a value means the same thing everywhere.
    /// Plain WPF built in code: works on net48 (Revit 2022-2024), net8 (2025, 2026) and net10 (2027) with no extra package.
    /// </summary>
    internal sealed class ParameterDialog : Window
    {
        private sealed class Field
        {
            internal RoutineParameter Parameter;
            internal FrameworkElement Editor;
            internal TextBlock Error;
            internal Func<object> Read;
            internal Action<object> Write;
        }

        private readonly RoutineDefinition _def;
        private readonly Func<IList<long>> _selection;
        private readonly List<Field> _fields = new List<Field>();
        private readonly TextBlock _summary;

        /// <summary>The values to run with (only what has a value; the rest takes the routine's defaults). Valid after the dialog returned true.</summary>
        internal Dictionary<string, object> Given { get; private set; }

        /// <summary>The field contents as typed, for remembering them (text or bool per parameter).</summary>
        internal Dictionary<string, object> Typed { get; private set; }

        /// <param name="saved">Last-used values (see <see cref="RoutineDefaults"/>); may be empty.</param>
        /// <param name="selection">Returns the ids of the elements selected in Revit right now (called when the person presses "use selection").</param>
        internal ParameterDialog(IntPtr owner, RoutineEntry entry, IDictionary<string, object> saved, Func<IList<long>> selection)
        {
            _def = entry.Definition;
            _selection = selection;
            UiTheme.StyleWindow(this, owner, _def.Name);
            Width = 470;
            MinWidth = 400;
            MaxHeight = 760;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanResize;

            var root = new DockPanel { Margin = new Thickness(16) };

            // header
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            head.Children.Add(new TextBlock { Text = _def.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(_def.Description))
            {
                head.Children.Add(new TextBlock { Text = _def.Description.Trim(), Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            }
            head.Children.Add(new TextBlock
            {
                Text = (_def.ModifiesModel ? "Changes the model (you are asked to confirm next). " : "Read-only: does not change the model. ") + "Store: " + entry.Store + ".",
                Foreground = _def.ModifiesModel ? UiTheme.Orange : UiTheme.Muted,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            // buttons
            var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            var reset = UiTheme.MakeButton("Defaults", false, 70);
            reset.ToolTip = "Put the routine's own default values back";
            reset.Click += (s, e) => LoadValues(null);
            DockPanel.SetDock(reset, Dock.Left);
            reset.Margin = new Thickness(0);
            var run = UiTheme.MakeButton("Run", true, 84);
            run.IsDefault = true;
            run.Click += OnRun;
            var cancel = UiTheme.MakeButton("Cancel", false, 84);
            cancel.IsCancel = true;
            DockPanel.SetDock(cancel, Dock.Right);
            DockPanel.SetDock(run, Dock.Right);
            buttons.Children.Add(reset);
            buttons.Children.Add(cancel);
            buttons.Children.Add(run);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            _summary = new TextBlock { Foreground = UiTheme.Orange, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(_summary, Dock.Bottom);
            root.Children.Add(_summary);

            // one row per parameter
            var rows = new StackPanel();
            foreach (RoutineParameter p in _def.Parameters) { rows.Children.Add(BuildRow(p)); }
            root.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;

            LoadValues(saved);
            Loaded += (s, e) =>
            {
                if (_fields.Count > 0) { _fields[0].Editor.Focus(); }
            };
        }

        // ------------------------------------------------------------------ rows

        private FrameworkElement BuildRow(RoutineParameter p)
        {
            var field = new Field { Parameter = p };
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

            var title = new TextBlock { FontWeight = FontWeights.SemiBold };
            title.Inlines.Add(new System.Windows.Documents.Run(p.Name));
            if (p.Required) { title.Inlines.Add(new System.Windows.Documents.Run(" *") { Foreground = UiTheme.Orange }); }
            string hint = ParameterInput.Hint(p);
            if (hint.Length > 0) { title.Inlines.Add(new System.Windows.Documents.Run("   " + hint) { Foreground = UiTheme.Muted, FontWeight = FontWeights.Normal }); }
            panel.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(p.Description)) { panel.Children.Add(UiTheme.Label(p.Description.Trim())); }

            switch (p.Type)
            {
                case RoutineParamType.Bool:
                {
                    var box = new CheckBox { Content = "Yes", Margin = new Thickness(0, 2, 0, 0) };
                    field.Editor = box;
                    field.Read = () => box.IsChecked == true;
                    field.Write = v => box.IsChecked = v is bool && (bool)v;
                    panel.Children.Add(box);
                    break;
                }
                case RoutineParamType.Choice:
                {
                    var combo = new ComboBox { IsEditable = false, Background = UiTheme.White, BorderBrush = UiTheme.Line, Padding = new Thickness(4, 3, 4, 3) };
                    if (!p.Required && p.Default == null) { combo.Items.Add(""); }
                    foreach (string o in p.Options) { combo.Items.Add(o); }
                    field.Editor = combo;
                    field.Read = () => combo.SelectedItem as string ?? "";
                    field.Write = v =>
                    {
                        string s = v as string ?? "";
                        int hit = -1;
                        for (int i = 0; i < combo.Items.Count; i++) { if (string.Equals(combo.Items[i] as string, s, StringComparison.OrdinalIgnoreCase)) { hit = i; break; } }
                        combo.SelectedIndex = hit >= 0 ? hit : (combo.Items.Count > 0 ? 0 : -1);
                    };
                    panel.Children.Add(combo);
                    break;
                }
                case RoutineParamType.ElementId:
                case RoutineParamType.ElementIds:
                {
                    bool many = p.Type == RoutineParamType.ElementIds;
                    var row = new DockPanel();
                    var pick = UiTheme.MakeButton("Use selection", false, 90);
                    pick.Margin = new Thickness(6, 0, 0, 0);
                    pick.ToolTip = many ? "Fill with the ids of the elements selected in Revit now" : "Fill with the id of the one element selected in Revit now";
                    DockPanel.SetDock(pick, Dock.Right);
                    var box = UiTheme.MakeBox(false, true);
                    box.ToolTip = many ? "Element ids separated by commas" : "One element id";
                    row.Children.Add(pick);
                    row.Children.Add(box);
                    field.Editor = box;
                    field.Read = () => box.Text;
                    field.Write = v => box.Text = v as string ?? "";
                    Field captured = field;
                    pick.Click += (s, e) => PickSelection(captured, box, many);
                    panel.Children.Add(row);
                    break;
                }
                default:
                {
                    var row = new DockPanel();
                    if (p.Type == RoutineParamType.LengthMm)
                    {
                        var unit = new TextBlock { Text = "mm", Foreground = UiTheme.Muted, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                        DockPanel.SetDock(unit, Dock.Right);
                        row.Children.Add(unit);
                    }
                    var box = UiTheme.MakeBox(false, false);
                    row.Children.Add(box);
                    field.Editor = box;
                    field.Read = () => box.Text;
                    field.Write = v => box.Text = v as string ?? "";
                    panel.Children.Add(row);
                    break;
                }
            }

            field.Error = new TextBlock { Foreground = UiTheme.Orange, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0) };
            panel.Children.Add(field.Error);
            _fields.Add(field);
            return panel;
        }

        private void PickSelection(Field field, TextBox box, bool many)
        {
            string problem = null;
            try
            {
                IList<long> ids = _selection != null ? _selection() : new List<long>();
                if (ids.Count == 0) { problem = "Nothing is selected in Revit. Select elements first (before you open this dialog), then press the button."; }
                else if (!many && ids.Count != 1) { problem = ids.Count + " elements are selected; this parameter takes exactly one."; }
                else { box.Text = ParameterInput.IdsToText(ids); }
            }
            catch (Exception ex) { problem = "The selection could not be read: " + ex.Message; }
            ShowFieldError(field, problem);
        }

        // ------------------------------------------------------------------ values

        private void LoadValues(IDictionary<string, object> saved)
        {
            foreach (Field f in _fields)
            {
                object s = null;
                if (saved != null) { saved.TryGetValue(f.Parameter.Name, out s); }
                if (f.Parameter.Type == RoutineParamType.Bool) { f.Write(ParameterInput.InitialBool(f.Parameter, s)); }
                else { f.Write(ParameterInput.InitialText(f.Parameter, s)); }
                ShowFieldError(f, null);
            }
            _summary.Visibility = Visibility.Collapsed;
        }

        private static void ShowFieldError(Field f, string text)
        {
            f.Error.Text = text ?? "";
            f.Error.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnRun(object sender, RoutedEventArgs e)
        {
            var typed = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (Field f in _fields) { typed[f.Parameter.Name] = f.Read(); }

            Dictionary<string, object> given;
            Dictionary<string, string> errors;
            ParameterInput.ReadAll(_def.Parameters, typed, out given, out errors);

            Field first = null;
            foreach (Field f in _fields)
            {
                string err;
                errors.TryGetValue(f.Parameter.Name, out err);
                ShowFieldError(f, err);
                if (err != null && first == null) { first = f; }
            }
            if (first != null)
            {
                _summary.Text = "Please fix the marked values.";
                _summary.Visibility = Visibility.Visible;
                first.Editor.Focus();
                return;
            }

            // the same check run_routine does, so a problem is never found only after the dialog closed
            BindResult bound = ParameterBinder.Bind(_def.Parameters, given);
            if (!bound.Ok)
            {
                _summary.Text = string.Join("; ", bound.Errors.ToArray());
                _summary.Visibility = Visibility.Visible;
                return;
            }

            Given = given;
            Typed = typed;
            DialogResult = true;
        }
    }
}
