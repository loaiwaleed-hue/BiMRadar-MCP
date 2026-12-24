using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Shared.Pins;

namespace BIMRadar.Mcp.Revit.PinUi
{
    /// <summary>The whole set-up of a pinned button: name, icon, panel, OK.</summary>
    internal sealed class PinDialog : Window
    {
        private readonly TextBox _name = UiTheme.MakeBox(false, false);
        private readonly ComboBox _panel = new ComboBox { IsEditable = true };
        private readonly WrapPanel _icons = new WrapPanel();
        private readonly TextBlock _error = new TextBlock { Foreground = UiTheme.Orange, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private string _icon;

        /// <summary>The pin as chosen; set when the dialog returns true.</summary>
        internal Pin Result { get; private set; }

        internal PinDialog(IntPtr owner, Pin pin, IEnumerable<string> panels, bool editing)
        {
            UiTheme.StyleWindow(this, owner, editing ? "Edit pinned button" : "Pin to ribbon");
            Width = 360;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(UiTheme.Label("Button name"));
            _name.Text = pin.Name;
            _name.MaxLength = PinText.MaxName;
            root.Children.Add(_name);

            var iconLabel = UiTheme.Label("Icon");
            iconLabel.Margin = new Thickness(0, 12, 0, 2);
            root.Children.Add(iconLabel);
            foreach (string name in PinIcons.BuiltIn) { AddIcon(name, name); }
            root.Children.Add(_icons);
            if (PinIcons.IsUser(pin.Icon)) { AddIcon(pin.Icon, "My own picture"); }
            var own = UiTheme.MakeButton("My own picture…", false, 130);
            own.HorizontalAlignment = HorizontalAlignment.Left;
            own.Margin = new Thickness(0, 6, 0, 0);
            own.Click += (s, e) => PickPicture();
            root.Children.Add(own);
            Select(pin.Icon);

            var panelLabel = UiTheme.Label("Panel on the BIMRadar tab (pick one, or type a new name)");
            panelLabel.Margin = new Thickness(0, 12, 0, 2);
            root.Children.Add(panelLabel);
            foreach (string p in panels) { _panel.Items.Add(p); }
            _panel.Text = pin.Panel;
            root.Children.Add(_panel);
            root.Children.Add(_error);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancel = UiTheme.MakeButton("Cancel", false, 84);
            cancel.IsCancel = true;
            var ok = UiTheme.MakeButton("OK", true, 84);
            ok.IsDefault = true;
            ok.Click += (s, e) => Accept(pin);
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (s, e) => { _name.Focus(); _name.SelectAll(); };
        }

        private void AddIcon(string icon, string label)
        {
            var toggle = new ToggleButton
            {
                Tag = icon,
                ToolTip = label,
                Width = 46,
                Height = 46,
                Margin = new Thickness(0, 0, 6, 6),
                Background = UiTheme.White,
                BorderBrush = UiTheme.Line,
                Content = new Image { Source = PinsRibbon.Icon(icon, 32), Width = 32, Height = 32 }
            };
            System.Windows.Automation.AutomationProperties.SetName(toggle, label);
            toggle.Click += (s, e) => Select(icon);
            _icons.Children.Add(toggle);
        }

        private void Select(string icon)
        {
            _icon = icon;
            foreach (ToggleButton t in _icons.Children)
            {
                bool on = (string)t.Tag == icon;
                t.IsChecked = on;
                t.BorderBrush = on ? UiTheme.Blue : UiTheme.Line;
                t.BorderThickness = new Thickness(on ? 3 : 1);
            }
        }

        private void PickPicture()
        {
            var file = new Microsoft.Win32.OpenFileDialog { Filter = "PNG picture (*.png)|*.png", Title = "My own picture" };
            if (file.ShowDialog(this) != true) { return; }
            string icon;
            string problem = PinPictureImport.Import(file.FileName, out icon);
            _error.Text = problem ?? "";
            if (problem != null) { return; }
            AddIcon(icon, "My own picture");
            Select(icon);
        }

        private void Accept(Pin pin)
        {
            string problem = PinText.NameProblem(_name.Text) ?? PinText.PanelProblem(_panel.Text);
            if (problem != null) { _error.Text = problem; return; }
            Pin p = pin.Copy();
            p.Name = _name.Text.Trim();
            p.Panel = _panel.Text.Trim();
            p.Icon = _icon;
            Result = p;
            DialogResult = true;
        }
    }
}
