using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// Records which elements a script added, changed and deleted, from Revit's DocumentChanged event, which Revit raises
    /// when a transaction commits. So it only sees changes of COMMITTED transactions; the run_code tool therefore commits
    /// the step first and rolls the whole group back afterwards when it is only previewing.
    /// </summary>
    internal sealed class ChangeTracker
    {
        private const int MaxIdsListed = 200;
        private const int MaxCategoryLookups = 5000;

        private readonly Document _doc;
        private readonly Autodesk.Revit.ApplicationServices.Application _application;
        private readonly HashSet<long> _added = new HashSet<long>();
        private readonly HashSet<long> _modified = new HashSet<long>();
        private readonly HashSet<long> _deleted = new HashSet<long>();
        private readonly Dictionary<string, int> _addedByCategory = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _modifiedByCategory = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _lookups;
        private bool _active;

        internal ChangeTracker(Document doc)
        {
            _doc = doc;
            _application = doc.Application;
        }

        internal int AddedCount { get { return _added.Count; } }
        internal int ModifiedCount { get { return _modified.Count; } }
        internal int DeletedCount { get { return _deleted.Count; } }
        internal int Total { get { return _added.Count + _modified.Count + _deleted.Count; } }

        internal void Start()
        {
            if (_active) { return; }
            _application.DocumentChanged += OnChanged;
            _active = true;
        }

        /// <summary>Must be called before a group is rolled back, so the undo's own event is not counted.</summary>
        internal void Stop()
        {
            if (!_active) { return; }
            _active = false;
            try { _application.DocumentChanged -= OnChanged; } catch (Exception) { }
        }

        private void OnChanged(object sender, DocumentChangedEventArgs e)
        {
            try
            {
                Document d = e.GetDocument();
                if (d == null || !SameDocument(d)) { return; }

                foreach (ElementId id in e.GetAddedElementIds())
                {
                    long v = ElementResolver.ValueOf(id);
                    if (_added.Add(v)) { Count(_addedByCategory, id); }
                }
                foreach (ElementId id in e.GetModifiedElementIds())
                {
                    long v = ElementResolver.ValueOf(id);
                    if (_added.Contains(v)) { continue; }
                    if (_modified.Add(v)) { Count(_modifiedByCategory, id); }
                }
                foreach (ElementId id in e.GetDeletedElementIds())
                {
                    long v = ElementResolver.ValueOf(id);
                    _added.Remove(v);       // created and deleted again inside the script: no net change
                    _modified.Remove(v);
                    _deleted.Add(v);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("code", "Change tracking failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private bool SameDocument(Document d)
        {
            return ReferenceEquals(d, _doc) || (d.Title == _doc.Title && d.PathName == _doc.PathName);
        }

        private void Count(Dictionary<string, int> bucket, ElementId id)
        {
            string name = "(no category)";
            if (_lookups++ < MaxCategoryLookups)
            {
                try
                {
                    Element el = _doc.GetElement(id);
                    if (el != null && el.Category != null) { name = el.Category.Name; }
                }
                catch (Exception) { name = "(unknown)"; }
            }
            else { name = "(not counted by category)"; }
            int n;
            bucket.TryGetValue(name, out n);
            bucket[name] = n + 1;
        }

        /// <summary>The summary for the tool result: counts, categories and the first element ids of each kind.</summary>
        internal Dictionary<string, object> ToResult()
        {
            var d = new Dictionary<string, object>();
            d["added"] = Section(_added, _addedByCategory);
            d["modified"] = Section(_modified, _modifiedByCategory);
            d["deleted"] = Section(_deleted, null);
            d["total"] = Total;
            return d;
        }

        private static Dictionary<string, object> Section(HashSet<long> ids, Dictionary<string, int> byCategory)
        {
            var s = new Dictionary<string, object>();
            s["count"] = ids.Count;
            if (byCategory != null && byCategory.Count > 0)
            {
                var cats = new Dictionary<string, object>();
                foreach (KeyValuePair<string, int> kv in byCategory) { cats[kv.Key] = kv.Value; }
                s["byCategory"] = cats;
            }
            var list = new List<object>();
            foreach (long id in ids)
            {
                if (list.Count >= MaxIdsListed) { break; }
                list.Add(id);
            }
            s["elementIds"] = list;
            if (ids.Count > MaxIdsListed) { s["moreNotListed"] = ids.Count - MaxIdsListed; }
            return s;
        }
    }

    /// <summary>
    /// The normal undo scope (one named TransactionGroup, one Transaction per step) plus change tracking. The event is
    /// switched on while a step runs and off before the group is rolled back or merged.
    /// </summary>
    internal sealed class TrackingUndoScope : IUndoScope
    {
        private readonly RevitUndoScope _inner;
        private readonly ChangeTracker _tracker;

        internal TrackingUndoScope(Document doc)
        {
            _inner = new RevitUndoScope(doc);
            _tracker = new ChangeTracker(doc);
        }

        internal ChangeTracker Changes { get { return _tracker; } }

        public IList<FailureNote> Warnings { get { return _inner.Warnings; } }
        public IList<FailureNote> Errors { get { return _inner.Errors; } }

        public void BeginGroup(string name) { _inner.BeginGroup(name); }

        public void BeginStep(string name)
        {
            _inner.BeginStep(name);
            _tracker.Start();
        }

        public void CommitStep()
        {
            try { _inner.CommitStep(); }
            finally { _tracker.Stop(); }
        }

        public void RollbackStep()
        {
            _tracker.Stop();
            _inner.RollbackStep();
        }

        public void Assimilate()
        {
            _tracker.Stop();
            _inner.Assimilate();
        }

        public void RollbackGroup()
        {
            _tracker.Stop();
            _inner.RollbackGroup();
        }
    }
}
