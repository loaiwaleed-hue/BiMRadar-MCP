using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.PinUi;
using BIMRadar.Mcp.Shared.Pins;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>
    /// Add-in route: official push buttons, one command class per slot. Revit cannot remove or move a ribbon item, so an unpinned (or moved) button is hidden
    /// and is simply not created at the next start. A panel made here is hidden while it has no visible button.
    /// </summary>
    internal sealed class ApiPinSurface : IPinSurface
    {
        private sealed class Item
        {
            internal PushButton Button;
            internal RibbonPanel Panel;
        }

        private readonly string _dllPath;
        private readonly Dictionary<string, Item> _items = new Dictionary<string, Item>(StringComparer.Ordinal);   // "slot|panel"
        private readonly List<RibbonPanel> _ownPanels = new List<RibbonPanel>();

        internal ApiPinSurface(string dllPath) { _dllPath = dllPath; }

        public string Description { get { return "add-in route"; } }

        public int Draw(PanelAccess panels, IList<Pin> pins)
        {
            int failed = 0;
            var visible = new HashSet<string>(StringComparer.Ordinal);
            foreach (Pin p in pins)
            {
                string key = p.Slot + "|" + p.Panel.ToUpperInvariant();
                try
                {
                    Item item;
                    if (!_items.TryGetValue(key, out item))
                    {
                        item = Add(panels, p);
                        _items[key] = item;
                    }
                    PushButton b = item.Button;
                    b.ItemText = PinText.Wrap(p.Name);
                    b.ToolTip = PinText.Tooltip(p);
                    var large = PinsRibbon.Icon(p.Icon, 32);
                    var small = PinsRibbon.Icon(p.Icon, 16);
                    if (large != null) { b.LargeImage = large; }
                    if (small != null) { b.Image = small; }
                    b.Visible = true;
                    item.Panel.Visible = true;
                    visible.Add(key);
                }
                catch (Exception ex)
                {
                    failed++;
                    Logger.Error("pins", "Pinned button '" + p.Name + "' could not be drawn: " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            foreach (KeyValuePair<string, Item> kv in _items)
            {
                if (visible.Contains(kv.Key)) { continue; }
                try { kv.Value.Button.Visible = false; }
                catch (Exception ex) { Logger.Error("pins", "A pinned button could not be hidden: " + ex.Message); }
            }
            foreach (RibbonPanel panel in _ownPanels)
            {
                if (_items.Any(kv => kv.Value.Panel == panel && visible.Contains(kv.Key))) { continue; }
                try { panel.Visible = false; }
                catch (Exception ex) { Logger.Error("pins", "An empty pinned panel could not be hidden: " + ex.Message); }
            }
            return failed;
        }

        private Item Add(PanelAccess panels, Pin p)
        {
            // a panel of that name made here, or by another BIMRadar tool, is reused
            RibbonPanel panel = _ownPanels.FirstOrDefault(x => string.Equals(x.Name, p.Panel, StringComparison.OrdinalIgnoreCase))
                ?? panels.Get().FirstOrDefault(x => string.Equals(x.Name, p.Panel, StringComparison.OrdinalIgnoreCase));
            if (panel == null)
            {
                panel = panels.Create(p.Panel);
                _ownPanels.Add(panel);
            }
            var data = new PushButtonData("BIMRadar.Mcp.Pin" + p.Slot.ToString("00"), PinText.Wrap(p.Name), _dllPath, PinSlotTypes.All[p.Slot].FullName);
            var button = panel.AddItem(data) as PushButton;
            if (button == null) { throw new InvalidOperationException("Revit did not create the button."); }
            return new Item { Button = button, Panel = panel };
        }
    }

    /// <summary>
    /// pyRevit route: the DLL adds the buttons itself through Autodesk.Windows, as it does for the Routines dropdown, so no script folders are generated and
    /// no pyRevit Reload is needed. Items can really be removed here: every draw takes ours out and adds the current ones.
    /// </summary>
    internal sealed class AdWindowsPinSurface : IPinSurface
    {
        private const string ItemPrefix = "BIMRadar.Pyrevit.Pin";
        private const string PanelPrefix = "BIMRadar.Pyrevit.PinPanel.";
        private readonly UiActionQueue _queue;

        internal AdWindowsPinSurface(UiActionQueue queue) { _queue = queue; }

        public string Description { get { return "pyRevit route"; } }

        public int Draw(PanelAccess panels, IList<Pin> pins)
        {
            var ribbon = Autodesk.Windows.ComponentManager.Ribbon;
            var tab = ribbon == null ? null : ribbon.Tabs.FirstOrDefault(t => t.Title == RibbonBuilder.TabName || t.Name == RibbonBuilder.TabName);
            if (tab == null) { return pins.Count; }

            foreach (Autodesk.Windows.RibbonPanel panel in tab.Panels.ToList())
            {
                if (panel.Source == null) { continue; }
                foreach (Autodesk.Windows.RibbonItem item in panel.Source.Items.ToList())
                {
                    if (item.Id != null && item.Id.StartsWith(ItemPrefix, StringComparison.Ordinal)) { panel.Source.Items.Remove(item); }
                }
                if (panel.Source.Id != null && panel.Source.Id.StartsWith(PanelPrefix, StringComparison.Ordinal) && panel.Source.Items.Count == 0)
                {
                    tab.Panels.Remove(panel);
                }
            }

            foreach (Pin p in pins)
            {
                Autodesk.Windows.RibbonPanel panel = tab.Panels.FirstOrDefault(x => x.Source != null && string.Equals(x.Source.Title, p.Panel, StringComparison.OrdinalIgnoreCase));
                if (panel == null)
                {
                    var source = new Autodesk.Windows.RibbonPanelSource();
                    source.Id = PanelPrefix + p.Panel;
                    source.Title = p.Panel;
                    panel = new Autodesk.Windows.RibbonPanel();
                    panel.Source = source;
                    tab.Panels.Add(panel);
                }
                panel.Source.Items.Add(MakeButton(p));
            }
            return 0;
        }

        private Autodesk.Windows.RibbonButton MakeButton(Pin p)
        {
            int slot = p.Slot;
            var b = new Autodesk.Windows.RibbonButton();
            b.Id = ItemPrefix + slot.ToString("00");
            b.Text = PinText.Wrap(p.Name);
            b.ShowText = true;
            b.Size = Autodesk.Windows.RibbonItemSize.Large;
            b.Orientation = System.Windows.Controls.Orientation.Vertical;
            b.LargeImage = PinsRibbon.Icon(p.Icon, 32);
            b.Image = PinsRibbon.Icon(p.Icon, 16);
            b.ToolTip = PinText.Tooltip(p);
            b.CommandHandler = new DelegateCommand(() => _queue.Post(app => PinLauncher.Run(app, slot)));
            return b;
        }
    }
}
