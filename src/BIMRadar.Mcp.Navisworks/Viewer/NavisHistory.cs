using System;
using BIMRadar.Mcp.Navisworks.Pure;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The clash history of this PC, for the report's changes and trend. Main thread only.</summary>
    internal static class NavisHistory
    {
        internal static ClashHistory Create() { return new ClashHistory(ClashHistory.DefaultRoot(), m => Logger.Error("nw", m)); }

        /// <summary>The counts of every test, after tests were run. Never throws.</summary>
        internal static void Record(Document doc)
        {
            try
            {
                if (doc == null || doc.IsClear || !NavisworksProduct.IsManage) { return; }
                IClashStore<ModelItem> store = ClashLoader.Store(doc);
                if (store != null) { Create().RecordCounts(FeedSaver.Name(doc), HistoryState.Read(store, DateTime.Now)); }
            }
            catch (Exception ex) { Logger.Error("nw", "Clash history: " + ex); }
        }
    }
}
