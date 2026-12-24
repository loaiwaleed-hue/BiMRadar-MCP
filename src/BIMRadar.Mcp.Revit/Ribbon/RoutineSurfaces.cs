using System;
using System.Collections.Generic;
using System.Windows.Media;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>Where a <see cref="RoutineMenu"/> is drawn. One layout (Revit-free, unit tested), two surfaces: the add-in's API pulldown and the pyRevit route's dropdown.</summary>
    internal interface IRoutineSurface
    {
        string Description { get; }
        /// <summary>Makes the dropdown show this layout. Called on Revit's API thread only.</summary>
        void Apply(RoutineMenu menu);
    }

    /// <summary>
    /// The add-in's dropdown, built with Revit's official ribbon API. Revit binds each item to a command class when the item is added and cannot remove items later, so
    /// the pulldown is created once with a fixed pool: <see cref="RoutineMenu.DefaultSlots"/> routine rows (classes RoutineSlot00..49), a "More..." row and a "Manage..." row.
    /// Applying a layout only sets text, tooltip, enabled and visible on those rows; rows with nothing to show are hidden.
    /// </summary>
    internal sealed class ApiRoutinesSurface : IRoutineSurface
    {
        private readonly PulldownButton _pulldown;
        private readonly List<PushButton> _slots = new List<PushButton>();
        private readonly PushButton _more;
        private readonly string[] _text;
        private readonly string[] _tip;
        private readonly bool[] _enabled;
        private readonly bool[] _visible;
        private bool _moreVisible;
        private string _moreText = "";
        private bool _reportedFailure;

        private ApiRoutinesSurface(PulldownButton pulldown, List<PushButton> slots, PushButton more)
        {
            _pulldown = pulldown;
            _slots.AddRange(slots);
            _more = more;
            int n = RoutineMenu.DefaultSlots;
            _text = new string[n];
            _tip = new string[n];
            _enabled = new bool[n];
            _visible = new bool[n];
        }

        public string Description { get { return "add-in route: official ribbon API, " + RoutineMenu.DefaultSlots + " routine rows"; } }

        internal static ApiRoutinesSurface Create(RibbonPanel panel, string dllPath)
        {
            var data = new PulldownButtonData(RoutinesRibbon.PulldownName, "Routines");
            data.ToolTip = "Run a saved routine. No AI is needed: routines run directly in Revit.";
            data.LongDescription = "Lists your routines and your team's routines. Pick one to run it; Manage… opens the list to search, edit, duplicate, delete and set the team folder.";
            var large = RibbonBuilder.LoadIcon("routines32.png");
            var small = RibbonBuilder.LoadIcon("routines16.png");
            if (large != null) { data.LargeImage = large; }
            if (small != null) { data.Image = small; }

            PulldownButton pull = panel.AddItem(data) as PulldownButton;
            if (pull == null) { throw new InvalidOperationException("Revit did not create the Routines pulldown."); }

            var slots = new List<PushButton>();
            for (int i = 0; i < RoutineMenu.DefaultSlots; i++)
            {
                string name = "BIMRadar.Mcp.Routine" + i.ToString("00");
                var item = new PushButtonData(name, "Routine " + i.ToString("00"), dllPath, RoutineSlotTypes.All[i].FullName);
                PushButton pb = pull.AddPushButton(item);
                pb.Visible = false;   // nothing to show until a layout is applied
                slots.Add(pb);
            }

            string manageClass = typeof(RoutineManageCommand).FullName;
            var moreData = new PushButtonData("BIMRadar.Mcp.RoutinesMore", "More…", dllPath, manageClass);
            moreData.ToolTip = "More routines than fit in this list: open Manage to see all of them.";
            PushButton more = pull.AddPushButton(moreData);
            more.Visible = false;

            var manageData = new PushButtonData("BIMRadar.Mcp.RoutinesManage", RoutineMenu.ManageText, dllPath, manageClass);
            manageData.ToolTip = "Search, view, edit, run, duplicate and delete routines; set the team folder.";
            var manageIcon = RibbonBuilder.LoadIcon("manage16.png");
            if (manageIcon != null) { manageData.Image = manageIcon; }
            pull.AddPushButton(manageData);

            return new ApiRoutinesSurface(pull, slots, more);
        }

        public void Apply(RoutineMenu menu)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                MenuSlot s = menu.At(i);
                bool show = s != null && s.Kind != MenuSlotKind.Empty;
                PushButton b = _slots[i];
                try
                {
                    if (show)
                    {
                        if (_text[i] != s.Text) { b.ItemText = s.Text; _text[i] = s.Text; }
                        if (_tip[i] != s.Tooltip) { b.ToolTip = s.Tooltip; _tip[i] = s.Tooltip; }
                        if (_enabled[i] != s.Enabled || !_visible[i]) { b.Enabled = s.Enabled; _enabled[i] = s.Enabled; }
                        if (!_visible[i]) { b.Visible = true; _visible[i] = true; }
                    }
                    else if (_visible[i])
                    {
                        b.Visible = false;
                        _visible[i] = false;
                        _text[i] = null;
                    }
                }
                catch (Exception ex) { Report(ex, "slot " + i); }
            }

            try
            {
                if (_moreText != menu.MoreText) { _more.ItemText = menu.MoreText; _moreText = menu.MoreText; }
                if (_moreVisible != menu.ShowMore) { _more.Visible = menu.ShowMore; _moreVisible = menu.ShowMore; }
            }
            catch (Exception ex) { Report(ex, "More row"); }
        }

        private void Report(Exception ex, string what)
        {
            if (_reportedFailure) { return; }
            _reportedFailure = true;   // one line is enough; the rest of the rows are still tried
            Logger.Error(Host.RouteAddin, "Routines dropdown: changing " + what + " failed (" + ex.GetType().Name + ": " + ex.Message + "). Rows may show stale text.");
        }
    }

    /// <summary>Opens a click handler as a WPF command (what Autodesk.Windows ribbon buttons run).</summary>
    internal sealed class DelegateCommand : System.Windows.Input.ICommand
    {
        private readonly Action _action;
        internal DelegateCommand(Action action) { _action = action; }
        public event EventHandler CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object parameter) { return true; }
        public void Execute(object parameter) { _action(); }
    }

    /// <summary>
    /// The pyRevit route's dropdown. pyRevit builds its own buttons from folders and cannot make a list whose rows change, so the DLL adds ONE dropdown to the
    /// BIMRadar / MCP panel itself, through Autodesk.Windows (the same library the peer-button hider already uses), and rebuilds its rows at every refresh.
    /// A click cannot run Revit API code directly (it arrives outside an API context), so it is queued to <see cref="UiActionQueue"/>.
    /// </summary>
    internal sealed class AdWindowsRoutinesSurface : IRoutineSurface
    {
        private readonly Autodesk.Windows.RibbonSplitButton _drop;
        private readonly UiActionQueue _queue;

        internal AdWindowsRoutinesSurface(Autodesk.Windows.RibbonSplitButton drop, UiActionQueue queue)
        {
            _drop = drop;
            _queue = queue;
        }

        public string Description { get { return "pyRevit route: dropdown added with Autodesk.Windows, rows rebuilt at each refresh"; } }

        internal static Autodesk.Windows.RibbonSplitButton CreateDropdown()
        {
            var drop = new Autodesk.Windows.RibbonSplitButton();
            drop.Id = RoutinesRibbon.PyRevitItemId;
            drop.Text = "Routines";
            drop.IsSplit = false;
            drop.ShowText = true;
            drop.Size = Autodesk.Windows.RibbonItemSize.Large;
            drop.Orientation = System.Windows.Controls.Orientation.Vertical;
            ImageSource large = RibbonBuilder.LoadIcon("routines32.png");
            ImageSource small = RibbonBuilder.LoadIcon("routines16.png");
            if (large != null) { drop.LargeImage = large; }
            if (small != null) { drop.Image = small; }
            return drop;
        }

        public void Apply(RoutineMenu menu)
        {
            _drop.Items.Clear();
            for (int i = 0; i < menu.Slots.Count; i++)
            {
                MenuSlot s = menu.Slots[i];
                if (s.Kind == MenuSlotKind.Empty) { continue; }
                int slot = i;
                _drop.Items.Add(MakeItem("BIMRadar.Pyrevit.Routine" + i.ToString("00"), s.Text, s.Enabled && s.IsRunnable,
                    s.IsRunnable ? new DelegateCommand(() => Click(slot)) : null));
            }
            if (menu.ShowMore)
            {
                _drop.Items.Add(MakeItem("BIMRadar.Pyrevit.RoutinesMore", menu.MoreText, true, new DelegateCommand(OpenManage)));
            }
            Autodesk.Windows.RibbonButton manage = MakeItem("BIMRadar.Pyrevit.RoutinesManage", RoutineMenu.ManageText, true, new DelegateCommand(OpenManage));
            ImageSource icon = RibbonBuilder.LoadIcon("manage16.png");
            if (icon != null) { manage.Image = icon; }
            _drop.Items.Add(manage);
        }

        private static Autodesk.Windows.RibbonButton MakeItem(string id, string text, bool enabled, System.Windows.Input.ICommand command)
        {
            var b = new Autodesk.Windows.RibbonButton();
            b.Id = id;
            b.Text = text;
            b.ShowText = true;
            b.IsEnabled = enabled;
            if (command != null) { b.CommandHandler = command; }
            return b;
        }

        private void Click(int slot)
        {
            _queue.Post(app => RoutineLauncher.RunSlot(app, slot));
        }

        private void OpenManage()
        {
            _queue.Post(app => RoutineLauncher.OpenManage(app));
        }
    }
}
