using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Shared.Compare;
using Grid = System.Windows.Controls.Grid;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace BIMRadar.Mcp.Revit.Compare
{
    /// <summary>The changes as a list beside the model: filter by kind, click or step to zoom, save, clear.</summary>
    internal sealed class CompareWindow : IExternalEventHandler
    {
        private static CompareWindow _open;

        private sealed class Row
        {
            internal ElementChange Change;
            public override string ToString()
            {
                ElementState e = Change.Element;
                return Change.Kind + "  |  " + e.Category + "  |  " + e.Name + "  |  id " + e.Id.ToString(CultureInfo.InvariantCulture)
                    + (Change.What.Length > 0 ? "  |  " + Change.What : "");
            }
        }

        private readonly Window _window = new Window { Width = 640, Height = 480 };
        private readonly ListBox _list = new ListBox();
        private readonly Dictionary<ChangeKind, CheckBox> _kinds = new Dictionary<ChangeKind, CheckBox>();
        private readonly ExternalEvent _event;
        private readonly Document _doc;
        private readonly IList<ElementChange> _changes;
        private readonly Dictionary<string, ElementId> _shown;
        private Action<UIApplication> _next;

        private CompareWindow(UIApplication app, string against, IList<ElementChange> changes, Dictionary<string, ElementId> shown)
        {
            _doc = app.ActiveUIDocument.Document;
            _changes = changes;
            _shown = shown;
            _event = ExternalEvent.Create(this);
            UiTheme.StyleWindow(_window, app.MainWindowHandle, "BIMRadar Compare with " + against);

            var filters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            foreach (ChangeKind kind in new[] { ChangeKind.Added, ChangeKind.Changed, ChangeKind.Deleted })
            {
                string colour = kind == ChangeKind.Added ? "blue" : kind == ChangeKind.Changed ? "orange" : "red";
                var box = new CheckBox { Content = kind + " (" + changes.Count(c => c.Kind == kind) + ", " + colour + ")", IsChecked = true, Margin = new Thickness(0, 0, 16, 0) };
                box.Click += (s, e) => Fill();
                _kinds[kind] = box;
                filters.Children.Add(box);
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var b in new[]
            {
                Tuple.Create("Previous", (Action)(() => Step(-1))), Tuple.Create("Next", (Action)(() => Step(1))),
                Tuple.Create("Save list", (Action)SaveList), Tuple.Create("Clear colours", (Action)(() => Run(a => { CompareView.Clear(_doc); _window.Close(); }))),
                Tuple.Create("Close", (Action)(() => _window.Close()))
            })
            {
                var button = UiTheme.MakeButton(b.Item1, false, 80);
                button.Margin = new Thickness(6, 0, 0, 0);
                Action click = b.Item2;
                button.Click += (s, e) => click();
                buttons.Children.Add(button);
            }

            var body = new DockPanel { Margin = new Thickness(10) };
            DockPanel.SetDock(filters, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            body.Children.Add(filters);
            body.Children.Add(buttons);
            body.Children.Add(_list);
            _window.Content = body;
            _list.SelectionChanged += (s, e) => Zoom();
            _window.Closed += (s, e) => { if (_open == this) { _open = null; } };
            Fill();
        }

        internal static void Show(UIApplication app, string against, IList<ElementChange> changes, Dictionary<string, ElementId> shown)
        {
            Close();
            _open = new CompareWindow(app, against, changes, shown);
            _open._window.Show();
        }

        internal static void Close()
        {
            if (_open != null) { _open._window.Close(); }
        }

        private void Fill()
        {
            _list.ItemsSource = _changes.Where(c => _kinds[c.Kind].IsChecked == true).Select(c => new Row { Change = c }).ToList();
        }

        private void Step(int by)
        {
            if (_list.Items.Count == 0) { return; }
            _list.SelectedIndex = (_list.SelectedIndex + by + _list.Items.Count) % _list.Items.Count;
            _list.ScrollIntoView(_list.SelectedItem);
        }

        private void Zoom()
        {
            var row = _list.SelectedItem as Row;
            ElementId id;
            if (row == null || !_shown.TryGetValue(row.Change.Element.Uid, out id)) { return; }
            Run(app =>
            {
                UIDocument ui = app.ActiveUIDocument;
                if (ui == null || !ui.Document.Equals(_doc) || _doc.GetElement(id) == null) { return; }
                ui.Selection.SetElementIds(new List<ElementId> { id });
                ui.ShowElements(id);
            });
        }

        private void SaveList()
        {
            try
            {
                var pick = new Microsoft.Win32.SaveFileDialog { Filter = "CSV for Excel (*.csv)|*.csv", FileName = "model-compare.csv" };
                if (pick.ShowDialog(_window) == true) { File.WriteAllText(pick.FileName, ModelDiff.Csv(_changes), new UTF8Encoding(true)); }
            }
            catch (Exception ex)
            {
                Logger.Error(Host.RouteAddin, "Compare list: " + ex.Message);
                TaskDialog.Show("BIMRadar Compare", "The list was not saved: " + ex.Message);
            }
        }

        /// <summary>Revit may only be changed from its own thread.</summary>
        private void Run(Action<UIApplication> work)
        {
            _next = work;
            _event.Raise();
        }

        public void Execute(UIApplication app)
        {
            Action<UIApplication> work = _next;
            _next = null;
            try
            {
                if (work != null && _doc.IsValidObject) { work(app); }
            }
            catch (Exception ex)
            {
                Logger.Error(Host.RouteAddin, "Compare: " + ex);
                TaskDialog.Show("BIMRadar Compare", ex.Message);
            }
        }

        public string GetName() { return "BIMRadar Compare"; }
    }
}
