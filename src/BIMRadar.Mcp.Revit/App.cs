using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Ribbon;

namespace BIMRadar.Mcp.Revit
{
    /// <summary>Standalone route: the .addin manifest points here. Thin wrapper around <see cref="Host"/>.</summary>
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                Host.Start(application, Host.RouteAddin);
            }
            catch (System.Exception ex)
            {
                Logger.Error(Host.RouteAddin, "Host.Start threw: " + ex);
            }

            try
            {
                RibbonBuilder.EnsureMcpPanel(application, Host.DllPath);
            }
            catch (System.Exception ex)
            {
                Logger.Error(Host.RouteAddin, "Ribbon setup threw: " + ex);
            }

            ClashUi.ClashesPanel.Register(application);

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            Host.Stop();
            return Result.Succeeded;
        }
    }
}
