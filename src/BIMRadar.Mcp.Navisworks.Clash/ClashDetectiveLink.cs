using System;
using System.Windows;
using System.Windows.Media;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Navisworks.Clash
{
    /// <summary>
    /// Selects a clash in Navisworks' own Clash Detective window. There is no documented API for it: the members are those
    /// of the window itself, called by name, so another Navisworks version can only make this one thing stop working.
    /// Does nothing when the window is not there. Main thread only.
    /// </summary>
    internal static class ClashDetectiveLink
    {
        private const string ViewModel = "ResultsTabVM", CurrentIssue = "Autodesk.Navisworks.Api.Interop.ClashCurrentIssue";
        private const int MostNodes = 30000;

        private static WeakReference _results;
        private static bool _broken;

        /// <returns>What to tell the user, or null.</returns>
        internal static string Select(object test, object result)
        {
            if (_broken) { return null; }
            try
            {
                object results = Results();
                if (results == null) { return null; }
                // Selecting past a filter makes Navisworks ask a question.
                if (HostMember.Get(results, "CurrentFilter") != null) { return "Clash Detective has a filter on, so this clash was not selected there."; }
                object tests = HostMember.Get(HostMember.Get(results, "Service"), "Tests"), ui = HostMember.Get(results, "UIService");
                object wanted = HostMember.Call(tests, "FindTestVmFromTest", test);
                if (wanted == null) { return null; }
                if (!ReferenceEquals(HostMember.Get(ui, "CurrentTest"), wanted)) { HostMember.Set(ui, "CurrentTest", wanted); }
                HostMember.SetStatic(CurrentIssue, "CurrentIssue", result);
                return null;
            }
            catch (Exception ex)
            {
                _broken = true; // the same every time: said once in the log
                Logger.Error("nw", "Selecting in Clash Detective does not work in this Navisworks: " + ex);
                return "The clash could not be selected in Clash Detective in this Navisworks version.";
            }
        }

        private static System.Reflection.PropertyInfo _current;
        private static bool _unreadable;

        /// <summary>The clash selected in the window, or null.</summary>
        internal static object Selected()
        {
            if (_unreadable) { return null; }
            try
            {
                _current = _current ?? HostMember.Static(CurrentIssue, "CurrentIssue"); // not there until the window was used
                return _current == null || !_current.CanRead ? null : _current.GetValue(null, null);
            }
            catch (Exception ex)
            {
                _unreadable = true;
                Logger.Error("nw", "Following Clash Detective does not work in this Navisworks: " + ex);
                return null;
            }
        }

        private static bool _noFront;
        private static int _lookedAt;

        /// <summary>Whether the results of the window have the focus. Asked on a timer, so a missing window is looked for rarely.</summary>
        internal static bool InFront()
        {
            if (_noFront) { return false; }
            try
            {
                if (_results == null || _results.Target == null)
                {
                    if (_lookedAt != 0 && unchecked(Environment.TickCount - _lookedAt) < 5000) { return false; }
                    _lookedAt = Environment.TickCount | 1;
                }
                object results = Results();
                return results != null && true.Equals(HostMember.Get(results, "IsActive"));
            }
            catch (Exception ex)
            {
                _noFront = true;
                Logger.Error("nw", "Seeing a click into Clash Detective does not work in this Navisworks: " + ex);
                return false;
            }
        }

        /// <summary>The results list of the open window, or null.</summary>
        private static object Results()
        {
            object known = _results == null ? null : _results.Target;
            if (known != null) { return known; }
            foreach (PresentationSource source in PresentationSource.CurrentSources)
            {
                int left = MostNodes;
                object found = source.RootVisual == null ? null : Find(source.RootVisual, ref left);
                if (found == null) { continue; }
                _results = new WeakReference(found);
                return found;
            }
            return null;
        }

        private static object Find(DependencyObject node, ref int left)
        {
            if (--left < 0) { return null; }
            var element = node as FrameworkElement;
            if (element != null && element.DataContext != null && element.DataContext.GetType().Name == ViewModel) { return element.DataContext; }
            int children = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < children; i++)
            {
                object found = Find(VisualTreeHelper.GetChild(node, i), ref left);
                if (found != null) { return found; }
            }
            return null;
        }
    }
}
