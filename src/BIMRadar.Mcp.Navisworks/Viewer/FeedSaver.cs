using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared.Clashes;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// Saves the open clashes of every test that was run, for the Clashes panel in Revit. Works through the tests in
    /// small pieces on a timer, on the Navisworks main thread. A problem here is logged and never disturbs the panel.
    /// </summary>
    internal sealed class FeedSaver : IDisposable
    {
        private const int SliceMs = 25;

        private readonly ClashFeedStore _store = new ClashFeedStore(ClashFeedStore.DefaultRoot());
        private readonly Timer _timer = new Timer { Interval = 120 };
        private readonly Queue<ClashTestEntry> _queue = new Queue<ClashTestEntry>();
        private readonly Func<bool> _pause;
        /// <summary>Tests whose clashes were changed and that are not saved since.</summary>
        private readonly HashSet<string> _changed = new HashSet<string>(StringComparer.Ordinal);
        private Document _doc;
        private Func<bool> _sameDocument;
        private ClashTestEntry _test;
        private PanelReader<ModelItem> _reader;

        /// <param name="pause">True while the panel itself is busy: the saver then waits.</param>
        internal FeedSaver(Func<bool> pause)
        {
            _pause = pause;
            _timer.Tick += (s, e) => Tick();
        }

        /// <summary>The name the lists of a document are kept under; null for one that was never saved and has no title.</summary>
        internal static string Name(Document doc)
        {
            return !string.IsNullOrEmpty(doc.FileName) ? doc.FileName : string.IsNullOrEmpty(doc.Title) ? null : doc.Title;
        }

        /// <param name="all">False: only the tests that were run since they were last saved.</param>
        internal void Start(Document doc, IList<ClashTestEntry> tests, bool all, Func<bool> sameDocument)
        {
            Stop();
            Safe(() =>
            {
                string name = Name(doc);
                if (name == null) { return; }
                _doc = doc;
                _sameDocument = sameDocument;
                var ids = new List<string>();
                foreach (ClashTestEntry t in tests)
                {
                    ids.Add(t.Id);
                    bool neverRun = !t.LastRun.HasValue && string.Equals(t.Status, "New", StringComparison.OrdinalIgnoreCase);
                    if (!neverRun && (all || _changed.Contains(t.Id) || !_store.Has(name, t.Id, t.LastRun))) { _queue.Enqueue(t); }
                }
                _store.Prune(name, ids);
                if (_queue.Count > 0) { _timer.Start(); }
            });
        }

        /// <summary>Saves these tests again after their clashes were changed; what is queued stays.</summary>
        internal void Add(Document doc, IList<ClashTestEntry> tests, ICollection<string> ids, Func<bool> sameDocument)
        {
            Safe(() =>
            {
                if (Name(doc) == null) { return; }
                _doc = doc;
                _sameDocument = sameDocument;
                foreach (ClashTestEntry t in tests)
                {
                    if (!ids.Contains(t.Id)) { continue; }
                    _changed.Add(t.Id);
                    _queue.Enqueue(t);
                }
                if (_queue.Count > 0) { _timer.Start(); }
            });
        }

        internal void Stop()
        {
            _timer.Stop();
            _queue.Clear();
            _reader = null;
            _test = null;
        }

        /// <summary>The cards the panel has just made itself.</summary>
        internal void Save(Document doc, ClashTestEntry test, IList<PanelGroup<ModelItem>> cards, IList<PanelGroup<ModelItem>> closed)
        {
            Safe(() =>
            {
                string name = Name(doc);
                if (name == null) { return; }
                ClashFeed feed = ClashFeedBuilder.Build(name, test, cards, new NavisModel(doc), DateTime.UtcNow, closed);
                feed.Names.AddRange(NavisRules.AssignNames(doc));
                feed.KeepElements(_store.Load(name, test.Id));
                _store.Save(feed);
                _changed.Remove(test.Id);
            });
        }

        private void Tick()
        {
            if (_pause()) { return; }
            Safe(() =>
            {
                if (!_sameDocument()) { Stop(); return; }
                if (_reader == null)
                {
                    if (_queue.Count == 0) { _timer.Stop(); return; }
                    ClashTestEntry wanted = _queue.Dequeue();
                    IClashStore<ModelItem> store = ClashLoader.Store(_doc);
                    // Read again: the test can have been deleted or run since it was put in the queue.
                    foreach (ClashTestEntry t in store.Tests()) { if (t.Id == wanted.Id) { _test = t; } }
                    if (_test == null || _test.Id != wanted.Id) { return; }
                    _reader = new PanelReader<ModelItem>(store, new NavisModel(_doc), _test);
                }
                var watch = Stopwatch.StartNew();
                _reader.Read(() => watch.ElapsedMilliseconds < SliceMs);
                if (!_reader.Finished) { return; }
                IList<PanelClash<ModelItem>> clashes = _reader.Clashes;
                _reader = null;
                ClashRulesFile rules = NavisRules.For(_doc).Load();
                var ruled = new PanelRules<ModelItem>(rules.Rules, _test.Name, new NavisSetStore(_doc), new NavisModel(_doc));
                Save(_doc, _test, ruled.Build(clashes), ruled.Build(clashes, true));
            });
        }

        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                _reader = null; // go on with the next test
                Logger.Error("nw", "Saving clashes for Revit: " + ex);
            }
        }

        public void Dispose()
        {
            Stop();
            _timer.Dispose();
        }
    }
}
