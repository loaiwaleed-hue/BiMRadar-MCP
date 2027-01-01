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

            // The red copies of the compare view must never reach the team.
            application.ControlledApplication.DocumentSynchronizingWithCentral += (s, e) =>
            {
                try
                {
                    if (!Compare.CompareView.HasGhosts(e.Document)) { return; }
                    using (var t = new Autodesk.Revit.DB.Transaction(e.Document, "BIMRadar compare clear"))
                    {
                        t.Start();
                        Compare.CompareView.RemoveGhosts(e.Document);
                        t.Commit();
                    }
                }
                catch (System.Exception ex) { Logger.Error(Host.RouteAddin, "Compare copies were not removed before the sync: " + ex); }
            };

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            Host.Stop();
            return Result.Succeeded;
        }
    }
}
