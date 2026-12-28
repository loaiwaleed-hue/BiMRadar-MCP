using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Revit.Tools.ViewTools;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>
    /// The Clashes button: a docked panel with the add-in; a small window of its own on the pyRevit route, because Revit
    /// takes new docked panels only while it starts. Works without Claude and with the listener stopped.
    /// </summary>
    public static class ClashesPanel
    {
        private static readonly DockablePaneId PaneId = new DockablePaneId(new Guid("5b0f5a5c-6a0e-4a7e-9d0b-4c1f0f7a7e79"));
        private static ClashesPane _pane;
        private static UiActionQueue _queue;
        private static bool _docked;
        private static Window _window;

        private sealed class Provider : IDockablePaneProvider
        {
            public void SetupDockablePane(DockablePaneProviderData data)
            {
                data.FrameworkElement = _pane;
                data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
                data.VisibleByDefault = false;
            }
        }

        /// <summary>Add-in route, while Revit starts. Never throws.</summary>
        internal static void Register(UIControlledApplication app)
        {
            try
            {
                if (Host.PeerOwnsInstance || !Prepare(Host.RouteAddin)) { return; }
                app.RegisterDockablePane(PaneId, "BIMRadar Clashes", new Provider());
                _docked = true;
                app.ViewActivated += OnView;
            }
            catch (Exception ex) { Logger.Error(Host.RouteAddin, "Clashes panel not registered; it opens as a window instead: " + ex); }
        }

        private static bool Prepare(string route)
        {
            if (_pane != null) { return true; }
            _queue = UiActionQueue.TryCreate(route);
            if (_queue == null) { return false; }
            _pane = new ClashesPane(Show, SelectSide, () => _queue.Post(MatrixCodesWindow.Open), () => _queue.Post(NavisworksUpdateWindow.Start),
                () => _queue.Post(app => NavisworksUpdateWindow.Change(app, app.MainWindowHandle)),
                test => _queue.Post(app => ClashRunWindow.Start(app, test, _queue.Post)), CheckDeleted);
            return true;
        }

        private static void OnView(object sender, ViewActivatedEventArgs e) { Tell(e.Document); }

        private static void Tell(Document doc)
        {
            try
            {
                if (doc == null || doc.IsFamilyDocument) { _pane.SetDocument(null, null, null); }
                else { _pane.SetDocument(doc.Title, doc.PathName, doc.Application.Username); }
            }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "Clashes panel: " + ex); }
        }

        /// <summary>The Clashes button (both routes): shows or hides the panel.</summary>
        public static void Toggle(UIApplication app)
        {
            if (!Prepare(Host.LastRoute ?? Host.RoutePyRevit))
            {
                TaskDialog.Show("BIMRadar Clashes", "Revit did not allow the Clashes panel to start. Restart Revit and try again.");
                return;
            }
            Tell(app.ActiveUIDocument == null ? null : app.ActiveUIDocument.Document);
            if (_docked)
            {
                DockablePane pane = app.GetDockablePane(PaneId);
                if (pane.IsShown()) { pane.Hide(); } else { pane.Show(); }
                return;
            }
            if (_window != null) { _window.Close(); return; }
            _window = new Window
            {
                Title = "BIMRadar Clashes", Width = 360, Height = 640, ShowInTaskbar = false, Content = _pane, WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            new WindowInteropHelper(_window).Owner = app.MainWindowHandle;
            app.ViewActivated += OnView;
            _window.Closed += (s, e) =>
            {
                _window.Content = null; // the pane is used again next time
                _window = null;
                _queue.Post(a => a.ViewActivated -= OnView); // Revit events may only change in an API context
            };
            _window.Show();
        }

        // ------------------------------------------------------------------ show a card

        private static void Show(ClashShow show)
        {
            _queue.Post(app =>
            {
                string text;
                try
                {
                    text = ShowNow(app, show);
                    if (show.Said != null) { text = show.Said + "\n" + text; }
                }
                catch (Exception ex)
                {
                    Logger.Error(Host.LastRoute, "Showing a clash: " + ex);
                    text = "Not shown: " + ex.Message;
                }
                _pane.Answer(show, text);
            });
        }

        private static List<ModelTest> _toCheck;

        /// <summary>Which elements of the cards are not in the model any more. The elements are of this model by their file.</summary>
        private static void CheckDeleted(List<ModelTest> tests)
        {
            bool posted = _toCheck != null;
            _toCheck = tests;
            if (posted || _queue == null) { return; }
            _queue.Post(app =>
            {
                List<ModelTest> all = _toCheck;
                _toCheck = null;
                var gone = new Dictionary<string, string>(StringComparer.Ordinal);
                Document doc = app.ActiveUIDocument == null ? null : app.ActiveUIDocument.Document;
                if (doc == null || all == null) { return; }
                var there = new Dictionary<object, bool>();
                foreach (ModelTest test in all)
                foreach (ModelCard card in test.Cards.Concat(test.Closed))
                {
                    var names = new List<string>();
                    foreach (bool first in new[] { true, false })
                    {
                        bool lost = false;
                        foreach (object id in card.Ids(first))
                        {
                            bool here;
                            if (!there.TryGetValue(id, out here))
                            {
                                ElementId number = id is long ? ElementResolver.MakeId((long)id) : null;
                                there[id] = here = id is string ? doc.GetElement((string)id) != null : number != null && doc.GetElement(number) != null;
                            }
                            lost |= !here;
                        }
                        if (lost) { names.Add(first ? card.Card.FirstNames : card.Card.SecondNames); }
                    }
                    if (names.Count > 0) { gone[ClashesPane.GoneKey(test, card)] = string.Join(" and ", names); }
                }
                _pane.SetGone(gone);
            });
        }

        /// <summary>Item 1 or item 2 of a card, selected in the view that is open.</summary>
        private static void SelectSide(ModelCard card, bool first)
        {
            _queue.Post(app =>
            {
                string text;
                try
                {
                    UIDocument uidoc = app.ActiveUIDocument;
                    List<object> ids = card.Ids(first);
                    string item = first ? "Item 1" : "Item 2";
                    if (uidoc == null) { text = "No model is open."; }
                    else if (ids.Count == 0)
                    {
                        text = item + " is not in this model" + (card.OtherFiles.Count > 0 ? ", but in " + string.Join(", ", card.OtherFiles.Take(3)) : "") + ".";
                    }
                    else
                    {
                        int missing;
                        List<Element> found = ClashElements.Find(uidoc.Document, IdRef.ParseList(ids, ShowClashView.MaxElements),
                            ClashElements.Points(uidoc.Document, card.Card.MinMm, card.Card.MaxMm), out missing);
                        uidoc.Selection.SetElementIds(found.Select(e => e.Id).ToList());
                        text = found.Count == 0 ? item + " was not found; it was deleted or changed since the last run."
                            : item + " is selected" + (found.Count == 1 ? "." : ": " + found.Count + " elements.");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(Host.LastRoute, "Selecting a clash item: " + ex);
                    text = "Not selected: " + ex.Message;
                }
                _pane.Tell(text);
            });
        }

        private static string ShowNow(UIApplication app, ClashShow show)
        {
            if (app.ActiveUIDocument == null) { return "No model is open."; }
            Tell(app.ActiveUIDocument.Document);
            List<object> first = show.First, second = show.Second;
            var args = new Dictionary<string, object> { { "dry_run", false }, { "surroundings", (long)show.Surroundings }, { "items", (long)show.Items }, { "around_mm", (long)show.AroundMm } };
            bool byPriority = show.ByPriority && show.Colors != null && show.Colors.Count > 0;
            if (byPriority)
            {
                args["colors"] = show.Colors.Select(c => (object)new Dictionary<string, object> { { "color", c.Color }, { "elements", c.Ids } }).ToList();
            }
            if (first.Count > 0) { args["item1"] = first; }
            if (second.Count > 0) { args["item2"] = second; }
            if (show.Everything) { args["whole_box"] = true; }
            if (show.MinMm != null && show.MaxMm != null)
            {
                args["min_mm"] = show.MinMm.Select(v => (object)v).ToList();
                args["max_mm"] = show.MaxMm.Select(v => (object)v).ToList();
            }
            string missing = "";
            try
            {
                var reply = (Dictionary<string, object>)ToolRegistry.Find("show_clash_view").Run(app, args);
                object warnings, problem;
                if (reply.TryGetValue("warnings", out warnings)) { missing = "\nSome elements were not found; they were deleted or changed since the last run."; }
                if (reply.TryGetValue("openProblem", out problem)) { return "The view is ready but did not open: " + problem; }
                return (byPriority ? "Item 1 has the colour of its priority, item 2 a lighter one." : "Red and green are the clashing elements.") + " Ctrl+Z takes the view back." + missing;
            }
            catch (RpcException ex)
            {
                if (ex.Code != ErrorCodes.Disabled) { return ex.Message; }
            }

            // Changing the model is switched off: only select and zoom.
            var select = new Dictionary<string, object> { { "elements", first.Concat(second).Distinct().ToList() }, { "zoom", true } };
            ToolRegistry.Find("select_elements").Run(app, select);
            return "Selected and zoomed. For the clear view, turn on 'Allow changes to the model' in BIMRadar > Settings.";
        }
    }
}
