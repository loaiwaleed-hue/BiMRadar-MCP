using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>"Add routine" of the workflow builder: search and pick one saved routine.</summary>
    internal sealed class RoutinePickerWindow : Window
    {
        private readonly TextBox _search = UiTheme.MakeBox(false, false);
        private readonly ListBox _list = new ListBox();
        private readonly List<RoutineEntry> _all = new List<RoutineEntry>();

        internal RoutineEntry Picked { get; private set; }

        internal RoutinePickerWindow(IntPtr owner, IEnumerable<RoutineEntry> routines)
        {
            foreach (RoutineEntry e in routines) { if (e.IsValid) { _all.Add(e); } }
            _all.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            UiTheme.StyleWindow(this, owner, "Add routine");
            Width = 420;
            Height = 460;

            var root = new DockPanel { Margin = new Thickness(14) };
            _search.ToolTip = "Search";
            _search.TextChanged += (s, e) => Fill();
            DockPanel.SetDock(_search, Dock.Top);
            root.Children.Add(_search);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var cancel = UiTheme.MakeButton("Cancel", false, 84);
            cancel.IsCancel = true;
            var add = UiTheme.MakeButton("Add", true, 84);
            add.IsDefault = true;
            add.Click += (s, e) => Accept();
            buttons.Children.Add(cancel);
            buttons.Children.Add(add);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            _list.Margin = new Thickness(0, 8, 0, 0);
            _list.BorderBrush = UiTheme.Line;
            _list.MouseDoubleClick += (s, e) => Accept();
            root.Children.Add(_list);
            Content = root;
            Fill();
            Loaded += (s, e) => _search.Focus();
        }

        private void Fill()
        {
            _list.Items.Clear();
            foreach (RoutineEntry e in RoutineSearch.Filter(_all, _search.Text))
            {
                _list.Items.Add(new ListBoxItem
                {
                    Content = e.DisplayName + "   (" + e.Definition.GroupOrDefault + ", " + e.Store + ")",
                    ToolTip = string.IsNullOrEmpty(e.Definition.Description) ? null : e.Definition.Description,
                    Tag = e
                });
            }
            if (_list.Items.Count > 0) { _list.SelectedIndex = 0; }
        }

        private void Accept()
        {
            var item = _list.SelectedItem as ListBoxItem;
            if (item == null) { return; }
            Picked = (RoutineEntry)item.Tag;
            DialogResult = true;
        }
    }
}
