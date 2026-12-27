using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Reads what Revit needs to find the elements of a card: both sides of its open clashes, each element once, as
    /// plain text. Main thread only. Keeps what it read about an element, so one reader serves all cards of a test.
    /// </summary>
    internal sealed class RevitTargetReader<T> where T : class
    {
        private readonly INavisModel<T> _model;
        private readonly Dictionary<ElementInfo<T>, RevitTarget> _known = new Dictionary<ElementInfo<T>, RevitTarget>();
        private IList<ModelEntry<T>> _models;

        internal RevitTargetReader(INavisModel<T> model) { _model = model; }

        internal ShowRequest Collect(PanelGroup<T> group)
        {
            var request = new ShowRequest();
            var seen = new HashSet<ElementInfo<T>>();
            IList<ElementInfo<T>> first = group.Elements(true), second = group.Elements(false);
            // The sides take turns, so that a cut list still has both.
            for (int i = 0; i < Math.Max(first.Count, second.Count); i++)
            {
                foreach (IList<ElementInfo<T>> side in new[] { first, second })
                {
                    if (i >= side.Count || !seen.Add(side[i])) { continue; }
                    if (side[i].Revit == null) { request.NoId++; continue; }
                    request.Total++;
                    if (request.Targets.Count >= RevitTargets.MaxElements) { continue; }
                    RevitTarget known = Read(side[i]);
                    // A new one each time: the same element can be item 1 on one card and item 2 on another.
                    var target = new RevitTarget
                    {
                        First = side == first, ElementId = known.ElementId, UniqueId = known.UniqueId, ItemSource = known.ItemSource
                    };
                    target.Sources.AddRange(known.Sources);
                    request.Targets.Add(target);
                }
            }
            ClashPoints.Box(group, out request.MinMm, out request.MaxMm);
            return request;
        }

        private RevitTarget Read(ElementInfo<T> element)
        {
            RevitTarget target;
            if (_known.TryGetValue(element, out target)) { return target; }
            _known[element] = target = new RevitTarget
            {
                ElementId = element.Revit.ElementId,
                UniqueId = element.Revit.UniqueId,
                ItemSource = string.IsNullOrEmpty(element.SourceFile) ? null : element.SourceFile
            };
            _models = _models ?? _model.Models;
            ModelEntry<T> loaded = ModelOf(element.Item);
            if (loaded != null)
            {
                // The design file first, then the file Navisworks loaded.
                Add(target, loaded.SourceFileName);
                Add(target, loaded.FileName);
            }
            return target;
        }

        private ModelEntry<T> ModelOf(T item)
        {
            T root = item;
            for (T parent = _model.Parent(root); parent != null; parent = _model.Parent(root)) { root = parent; }
            foreach (ModelEntry<T> m in _models)
            {
                if (m.Root != null && _model.Same(m.Root, root)) { return m; }
            }
            return null;
        }

        private static void Add(RevitTarget target, string source)
        {
            if (!string.IsNullOrWhiteSpace(source) && !target.Sources.Contains(source)) { target.Sources.Add(source); }
        }
    }

    internal static class RevitTargets
    {
        internal const int MaxElements = 200;

        internal static ShowRequest Collect<T>(PanelGroup<T> group, INavisModel<T> model) where T : class
        {
            return new RevitTargetReader<T>(model).Collect(group);
        }
    }

    internal static class ClashPoints
    {
        /// <summary>The box around the clash points of a card; both null when no point is known.</summary>
        internal static void Box<T>(PanelGroup<T> group, out double[] min, out double[] max) where T : class
        {
            min = max = null;
            foreach (PanelClash<T> c in group.Clashes)
            {
                if (c.PointMm == null) { continue; }
                if (min == null) { min = (double[])c.PointMm.Clone(); max = (double[])c.PointMm.Clone(); continue; }
                for (int i = 0; i < 3; i++)
                {
                    min[i] = Math.Min(min[i], c.PointMm[i]);
                    max[i] = Math.Max(max[i], c.PointMm[i]);
                }
            }
        }
    }
}
