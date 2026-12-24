using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Reads what "Show in Revit" needs from a card: both sides of its open clashes, each element once, as plain
    /// text. Main thread only; nothing of the model is kept in the result.
    /// </summary>
    internal static class RevitTargets
    {
        internal const int MaxElements = 200;

        internal static ShowRequest Collect<T>(PanelGroup<T> group, INavisModel<T> model) where T : class
        {
            var request = new ShowRequest();
            var seen = new HashSet<ElementInfo<T>>();
            IList<ElementInfo<T>> first = group.Elements(true), second = group.Elements(false);
            IList<ModelEntry<T>> models = null;
            // The sides take turns, so that a cut list still has both.
            for (int i = 0; i < Math.Max(first.Count, second.Count); i++)
            {
                foreach (IList<ElementInfo<T>> side in new[] { first, second })
                {
                    if (i >= side.Count || !seen.Add(side[i])) { continue; }
                    ElementInfo<T> element = side[i];
                    if (element.Revit == null) { request.NoId++; continue; }
                    request.Total++;
                    if (request.Targets.Count >= MaxElements) { continue; }
                    var target = new RevitTarget
                    {
                        ElementId = element.Revit.ElementId,
                        UniqueId = element.Revit.UniqueId,
                        ItemSource = string.IsNullOrEmpty(element.SourceFile) ? null : element.SourceFile
                    };
                    models = models ?? model.Models;
                    ModelEntry<T> loaded = ModelOf(model, models, element.Item);
                    if (loaded != null)
                    {
                        // The design file first, then the file Navisworks loaded.
                        Add(target, loaded.SourceFileName);
                        Add(target, loaded.FileName);
                    }
                    request.Targets.Add(target);
                }
            }
            return request;
        }

        private static ModelEntry<T> ModelOf<T>(INavisModel<T> model, IList<ModelEntry<T>> models, T item) where T : class
        {
            T root = item;
            for (T parent = model.Parent(root); parent != null; parent = model.Parent(root)) { root = parent; }
            foreach (ModelEntry<T> m in models)
            {
                if (m.Root != null && model.Same(m.Root, root)) { return m; }
            }
            return null;
        }

        private static void Add(RevitTarget target, string source)
        {
            if (!string.IsNullOrWhiteSpace(source) && !target.Sources.Contains(source)) { target.Sources.Add(source); }
        }
    }
}
