using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Shared.Pins;

namespace BIMRadar.Mcp.Revit.PinUi
{
    /// <summary>
    /// The "Ribbon button" line of Manage, for routines and workflows alike: Pin to ribbon (or Edit pin) and Unpin, for the selected saved item.
    /// </summary>
    internal sealed class PinBar : StackPanel
    {
        private readonly UIApplication _uiapp;
        private readonly Button _pin = UiTheme.MakeButton("Pin to ribbon…", false, 110);
        private readonly Button _unpin = UiTheme.MakeButton("Unpin", false, 70);
        private readonly TextBlock _state = new TextBlock { Foreground = UiTheme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private Pin _target;   // the selected item as a new pin; null when nothing is selected
        private bool _canPin;

        /// <summary>Raised after the pin file changed: (message for the person, whether it is a problem).</summary>
        internal event Action<string, bool> Changed;

        internal PinBar(UIApplication uiapp)
        {
            _uiapp = uiapp;
            Orientation = Orientation.Horizontal;
            Margin = new Thickness(0, 10, 0, 0);
            _pin.Margin = new Thickness(0);
            _pin.Click += (s, e) => OnPin();
            _unpin.Click += (s, e) => OnUnpin();
            Children.Add(_pin);
            Children.Add(_unpin);
            Children.Add(_state);
            Show(null, false);
        }

        /// <param name="target">Kind, store, id, name and description of the selected item (Pin.Panel and icon are the defaults); null for none.</param>
        /// <param name="canPin">False while it is damaged or has unsaved changes; Unpin and Edit of an existing pin still follow the pin.</param>
        internal void Show(Pin target, bool canPin)
        {
            _target = target;
            _canPin = canPin;
            Pin pinned = target == null ? null : PinsRibbon.Store.Load().Find(target.Key);
            _pin.Content = pinned != null ? "Edit pin…" : "Pin to ribbon…";
            _pin.IsEnabled = canPin;
            _unpin.Visibility = pinned != null ? Visibility.Visible : Visibility.Collapsed;
            _state.Text = pinned != null ? "Pinned as \"" + pinned.Name + "\" in " + pinned.Panel : "";
        }

        private void OnPin()
        {
            if (_target == null || !_canPin) { return; }
            PinList list = PinsRibbon.Store.Load();
            Pin pinned = list.Find(_target.Key);
            Pin start = pinned != null ? pinned.Copy() : _target.Copy();
            start.Tip = _target.Tip;
            Window window = Window.GetWindow(this);
            var dialog = new PinDialog(window != null ? new WindowInteropHelper(window).Handle : IntPtr.Zero, start, PinText.PanelChoices(list.Pins), pinned != null);
            if (dialog.ShowDialog() != true) { return; }
            string note;
            string problem = PinActions.Put(_uiapp, dialog.Result, out note);
            Done(problem != null ? "Not pinned: " + problem : "Pinned \"" + dialog.Result.Name + "\" to the BIMRadar tab." + (note != null ? " " + note : ""), problem != null);
        }

        private void OnUnpin()
        {
            Pin pinned = _target == null ? null : PinsRibbon.Store.Load().Find(_target.Key);
            if (pinned == null) { Show(_target, _canPin); return; }
            string problem = PinActions.Remove(_uiapp, pinned);
            Done(problem != null ? "Not unpinned: " + problem : "Unpinned \"" + pinned.Name + "\". The routine itself is kept.", problem != null);
        }

        private void Done(string message, bool isProblem)
        {
            Show(_target, _canPin);
            if (Changed != null) { Changed(message, isProblem); }
        }
    }
}
