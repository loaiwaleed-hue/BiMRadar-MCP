using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared.Clashes;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>Answers given in Revit: the line 'N answers from Revit', and reading again what was changed by a tool or by them.</summary>
    internal sealed partial class ClashPanel
    {
        private const string RepliesCaption = "BIMRadar Clashes";

        private readonly AnswerStore _answers = new AnswerStore(AnswerStore.DefaultRoot());
        private readonly Label _answersLine = new Label();
        private Button _apply, _look;
        private List<ClashAnswer> _waiting = new List<ClashAnswer>();
        private string _answersStamp, _answersDocument;
        private int _editsSeen;
        private readonly Label _saveLine = new Label { Visible = false, Text = "Not saved as an NWF: tests, statuses and comments are lost when this file is closed. Use File > Save As > NWF." };

        private void BuildReplies()
        {
            _apply = Flat("Apply");
            _look = Flat("Look");
            _apply.BackColor = PanelTheme.Accent;
            _answersLine.ForeColor = PanelTheme.Warning;
            _answersLine.AutoEllipsis = true;
            _answersLine.Visible = _apply.Visible = _look.Visible = false;
            _saveLine.ForeColor = PanelTheme.Warning;
            Controls.AddRange(new Control[] { _answersLine, _apply, _look, _saveLine });
            _apply.Click += (s, e) => Safe(() => ApplyAnswers(false));
            _look.Click += (s, e) => Safe(() => ApplyAnswers(true));
        }

        /// <returns>Where the next line starts.</returns>
        private int ArrangeReplies(int pad, int y, int width, Func<int, int> px)
        {
            if (_saveLine.Visible)
            {
                _saveLine.SetBounds(pad, y, width, px(36));
                y += px(40);
            }
            if (_waiting.Count == 0) { return y; }
            _answersLine.SetBounds(pad, y + px(6), width - px(140), px(20));
            _apply.SetBounds(pad + width - px(136), y, px(66), px(30));
            _look.SetBounds(pad + width - px(66), y, px(66), px(30));
            return y + px(30) + px(4);
        }

        /// <summary>Once a second from the watch.</summary>
        private void WatchReplies()
        {
            if (_busy || _running != null) { return; }
            if (_editsSeen != ClashEdits.Changes) { Edited(); }
            Document doc = Current();
            string name = doc == null || !NavisworksProduct.IsManage ? null : FeedSaver.Name(doc);
            // An opened NWC keeps no tests: they are gone when it is closed.
            bool unsaved = doc != null && _entries.Count > 0 && !(doc.FileName ?? "").EndsWith(".nwf", StringComparison.OrdinalIgnoreCase)
                && !(doc.FileName ?? "").EndsWith(".nwd", StringComparison.OrdinalIgnoreCase);
            if (unsaved != _saveLine.Visible)
            {
                _saveLine.Visible = unsaved;
                Arrange();
            }
            string stamp = _answers.Stamp();
            if (name == _answersDocument && stamp == _answersStamp) { return; }
            _answersDocument = name;
            _answersStamp = stamp;
            var problems = new List<string>();
            _waiting = name == null ? new List<ClashAnswer>() : _answers.Load(name, problems);
            foreach (string p in problems) { Logger.Error("nw", "Answer from Revit not read: " + p); }
            _answersLine.Text = _waiting.Count == 1 ? "1 answer from Revit" : _waiting.Count + " answers from Revit";
            _answersLine.Visible = _apply.Visible = _look.Visible = _waiting.Count > 0;
            Arrange();
        }

        /// <summary>Apply: everything that fits, then the rest is shown. Look: everything is shown first.</summary>
        private void ApplyAnswers(bool look)
        {
            Document doc = Current();
            if (doc == null || _busy || _running != null || Key(doc) != _documentKey) { return; }
            IClashStore<ModelItem> store = ClashLoader.Store(doc);
            string name = FeedSaver.Name(doc);
            if (store == null || name == null) { return; }
            _busy = true; // dialogs pump messages
            try
            {
                if (!look)
                {
                    List<AnswerLine> lines = Lines(store, name);
                    int clashes = lines.Where(l => l.Choice == AnswerChoice.Apply).Sum(l => l.Clashes.Count);
                    if (clashes > PanelActions.ConfirmAbove && MessageBox.Show("This changes " + clashes + " clashes. Continue?", RepliesCaption,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    {
                        return;
                    }
                    if (clashes > 0) { Apply(doc, store, lines); }
                }
                // What is left needs a decision (or a look).
                List<AnswerLine> left = Lines(store, name);
                if (left.Count == 0 || !look && left.All(l => l.Problem == AnswerProblem.None)) { return; }
                float scale;
                using (System.Drawing.Graphics g = CreateGraphics()) { scale = g.DpiX / 96f; }
                using (var window = new RepliesWindow(scale, left))
                {
                    if (window.ShowDialog() != DialogResult.OK || Key(Current()) != _documentKey) { return; }
                }
                Apply(doc, store, left);
            }
            finally
            {
                _busy = false;
                _answersStamp = null;
                WatchReplies();
            }
        }

        private List<AnswerLine> Lines(IClashStore<ModelItem> store, string name)
        {
            return AnswerCheck.Lines(_answers.Load(name, new List<string>()), (test, ids) => AnswerApply.Read(store, test, ids));
        }

        private void Apply(Document doc, IClashStore<ModelItem> store, IList<AnswerLine> lines)
        {
            _detail.Text = "Saving\u2026";
            _detail.Refresh();
            AnswerResult result = AnswerApply.Run(lines, _answers, NavisWrites.Runner<IClashStore<ModelItem>>(), store, NavisWrites.Scope(doc),
                doc.Title, Environment.UserName);
            var problems = new List<string>(result.Failures);
            foreach (string assignee in result.Names)
            {
                string problem = NavisRules.RememberName(doc, assignee);
                if (problem != null) { problems.Add(problem); }
            }
            _detail.Text = "From Revit: " + result.Applied + (result.Applied == 1 ? " clash" : " clashes") + " changed"
                + (result.Dropped > 0 ? ", " + result.Dropped + " dropped." : ".");
            if (problems.Count > 0) { MessageBox.Show("Not everything was done; what failed stays in the list.\n\n" + string.Join("\n", problems.Take(10)), RepliesCaption); }
        }

        /// <summary>A name assigned over the pipe is kept for the project like a typed one; offered names are ignored there.</summary>
        private static void RememberAssignees(Document doc, IEnumerable<IDictionary<string, ClashNow>> tests)
        {
            foreach (string name in tests.SelectMany(t => t.Values).Select(c => c.Assigned).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList())
            {
                string problem = NavisRules.RememberName(doc, name);
                if (problem != null) { Logger.Error("nw", "Name not remembered: " + problem); }
            }
        }

        /// <summary>Clashes were changed by a tool or by an answer: the cards, the counts and the list for Revit follow.</summary>
        private void Edited()
        {
            IDictionary<string, ICollection<string>> changed = ClashEdits.Since(_editsSeen);
            _editsSeen = ClashEdits.Changes;
            Document doc = Current();
            IClashStore<ModelItem> store = doc == null || Key(doc) != _documentKey || !NavisworksProduct.IsManage ? null : ClashLoader.Store(doc);
            if (store == null) { return; }
            // Before the list for Revit is saved: it carries the names to assign to.
            var now = new Dictionary<string, IDictionary<string, ClashNow>>(StringComparer.Ordinal);
            foreach (var test in changed) { now[test.Key] = AnswerApply.Read(store, test.Key, test.Value); }
            RememberAssignees(doc, now.Values);
            _overview.Discard();
            if (_scan != null) { StartCounting(_scan.WithIds); }
            else if (_info != null) { StartCounting(_infoHasIds); }

            var others = new List<string>(changed.Keys);
            string selected = SelectedTest();
            IDictionary<string, ClashNow> read;
            if (selected != null && now.TryGetValue(selected, out read))
            {
                if (_reader != null && _reader.Finished && !_cardsStale)
                {
                    // Only what changed is read again, so that the open card and its colours stay.
                    foreach (PanelClash<ModelItem> c in _reader.Clashes)
                    {
                        ClashNow value;
                        if (!read.TryGetValue(c.Id, out value)) { continue; }
                        c.Status = value.Status;
                        c.AssignedTo = value.Assigned;
                    }
                    Regroup(); // saves it for Revit too
                    _cards.Rebuild();
                    if (_list.Open == null) { _focus.Clear(); }
                    others.Remove(selected);
                }
                else if (_reader != null) { StartReading(); }
            }
            if (others.Count > 0)
            {
                string key = _documentKey;
                _saver.Add(doc, store.Tests(), others, () => Key(Current()) == key);
            }
            if (_onOverview && _hasSwitch) { ShowPage(); }
        }
    }
}
