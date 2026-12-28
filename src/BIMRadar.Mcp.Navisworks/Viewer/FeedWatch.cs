using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Navisworks.Pure;
using Application = Autodesk.Navisworks.Api.Application;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// Keeps the clash list for Revit up to date after a tool ran a test or changed clashes while the Clashes panel is
    /// closed. With the panel open, the panel does it. Main thread only.
    /// </summary>
    internal static class FeedWatch
    {
        private static FeedSaver _saver;
        private static int _runs, _edits, _seen, _recorded;

        internal static bool PanelShown;

        /// <summary>The counts for the report's trend, once the tests run by tools are quiet (Revit runs them one after
        /// the other). The panel's Run all does it itself.</summary>
        private static void RecordRuns()
        {
            int runs = ClashEdits.RunChanges;
            if (runs == _recorded) { return; }
            if (runs == _seen)
            {
                _recorded = runs;
                NavisHistory.Record(Application.ActiveDocument);
            }
            _seen = runs;
        }

        internal static void Tick()
        {
            RecordRuns();
            int runs = ClashEdits.RunChanges, edits = ClashEdits.Changes;
            if (runs == _runs && edits == _edits) { return; }
            try
            {
                var ids = new HashSet<string>(ClashEdits.RanSince(_runs), StringComparer.Ordinal);
                ids.UnionWith(ClashEdits.Since(_edits).Keys);
                _runs = runs;
                _edits = edits;
                Document doc = Application.ActiveDocument;
                if (PanelShown || doc == null || doc.IsClear) { return; }
                IClashStore<ModelItem> store = ClashLoader.Store(doc);
                string name = FeedSaver.Name(doc);
                if (store == null || name == null) { return; }
                if (_saver == null) { _saver = new FeedSaver(() => false); }
                _saver.Add(doc, store.Tests(), ids, () => !PanelShown && Application.ActiveDocument != null && !Application.ActiveDocument.IsClear
                    && FeedSaver.Name(Application.ActiveDocument) == name);
            }
            catch (Exception ex) { Logger.Error("nw", "Saving clashes for Revit: " + ex); }
        }
    }
}
