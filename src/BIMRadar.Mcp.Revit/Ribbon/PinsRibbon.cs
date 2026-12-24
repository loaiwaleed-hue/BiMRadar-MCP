using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Shared.Pins;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>Where pinned buttons are drawn: the add-in's official ribbon buttons, or buttons added through Autodesk.Windows on the pyRevit route.</summary>
    internal interface IPinSurface
    {
        string Description { get; }
        /// <summary>Makes the ribbon show exactly these pins. API thread only. Returns how many could not be drawn now.</summary>
        int Draw(PanelAccess panels, IList<Pin> pins);
    }

    /// <summary>The two ribbon calls that Revit offers both at start-up (UIControlledApplication) and while running (UIApplication).</summary>
    internal sealed class PanelAccess
    {
        internal Func<IList<RibbonPanel>> Get;
        internal Func<string, RibbonPanel> Create;

        internal static PanelAccess Of(UIControlledApplication app)
        {
            return new PanelAccess { Get = () => app.GetRibbonPanels(RibbonBuilder.TabName), Create = n => app.CreateRibbonPanel(RibbonBuilder.TabName, n) };
        }

        internal static PanelAccess Of(UIApplication app)
        {
            return new PanelAccess { Get = () => app.GetRibbonPanels(RibbonBuilder.TabName), Create = n => app.CreateRibbonPanel(RibbonBuilder.TabName, n) };
        }
    }

    /// <summary>
    /// The pinned buttons of the BIMRadar tab, for both delivery routes. Only the route that owns the Revit session draws them, so there is one copy of each.
    /// Nothing here needs Claude, the MCP server or the pipe.
    /// </summary>
    internal static class PinsRibbon
    {
        internal static readonly PinStore Store = new PinStore(PinStore.DefaultPath());
        internal static readonly PinSession Session = new PinSession();
        private static IPinSurface _surface;

        internal static string StatusLine { get; private set; } = "none";

        /// <summary>Add-in route, from OnStartup. Never throws.</summary>
        internal static void AttachAddin(UIControlledApplication app, string dllPath)
        {
            try
            {
                if (Host.PeerOwnsInstance) { StatusLine = "shown by the pyRevit route"; return; }
                _surface = new ApiPinSurface(dllPath);
                Draw(PanelAccess.Of(app));
            }
            catch (Exception ex)
            {
                StatusLine = "FAILED (" + ex.GetType().Name + ": " + ex.Message + ")";
                Logger.Error(Host.RouteAddin, "Pinned buttons setup threw: " + ex);
            }
        }

        /// <summary>pyRevit route, on the API thread once pyRevit has built the BIMRadar tab (again after a Reload). Never throws.</summary>
        internal static void AttachPyRevit(UiActionQueue queue)
        {
            try
            {
                if (Host.PeerOwnsInstance || queue == null || _surface is ApiPinSurface) { return; }
                _surface = new AdWindowsPinSurface(queue);
                Draw(null);   // this surface does not use the official panel calls
            }
            catch (Exception ex)
            {
                StatusLine = "FAILED (" + ex.GetType().Name + ": " + ex.Message + ")";
                Logger.Error(Host.RoutePyRevit, "Pinned buttons setup threw: " + ex);
            }
        }

        /// <summary>
        /// Redraws after the pin file changed, on the API thread. Null when the ribbon now matches the file; otherwise what to tell the person.
        /// </summary>
        internal static string Apply(UIApplication uiapp)
        {
            if (_surface == null) { return "The button appears after Revit is restarted."; }
            try { return Draw(PanelAccess.Of(uiapp)) == 0 ? null : "Revit could not show it now. It appears after Revit is restarted."; }
            catch (Exception ex)
            {
                Logger.Error("pins", "Drawing the pinned buttons failed: " + ex);
                return "Revit could not show it now. It appears after Revit is restarted.";
            }
        }

        private static int Draw(PanelAccess panels)
        {
            PinList list = Store.Load();
            if (list.Problem != null) { Logger.Error("pins", list.Problem); }
            // a file that is only locked for a moment must not hide (and retire) every button
            if (list.Unreadable) { StatusLine = list.Problem; return 0; }
            List<Pin> show = Session.Sync(list.Pins);
            int failed = _surface.Draw(panels, show) + (list.Pins.Count - show.Count);
            StatusLine = show.Count + " shown (" + _surface.Description + ")" + (failed > 0 ? ", " + failed + " after a restart" : "")
                + (list.Problem != null ? "; " + list.Problem : "");
            if (show.Count > 0) { RoutineService.WarmUp(); }
            return failed;
        }

        // ------------------------------------------------------------------ icons

        internal static BitmapImage Icon(string icon, int size)
        {
            string stem = PinIcons.UserStem(icon);
            if (stem != null)
            {
                string file = Path.Combine(PinStore.IconFolder(), stem + "-" + size + ".png");
                try
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(file);
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
                catch (Exception ex) { Logger.Error("pins", "Button picture could not be loaded (" + file + "): " + ex.Message); }
                icon = PinIcons.Default;
            }
            return RibbonBuilder.LoadIcon("pin-" + PinIcons.Clean(icon) + size + ".png");
        }
    }
}
