using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The sets of the document and what is in them.</summary>
    public interface ISetContents<T> where T : class
    {
        IList<SetNode> Tree();
        /// <summary>The items of a set; a search set is run.</summary>
        IEnumerable<T> ItemsOf(SetNode set);
    }

    /// <summary>
    /// The project rules applied to the clashes of one test in the Clashes panel. A search set of a rule holds a clash
    /// side when it holds the clashing item or any item above it. Main thread only.
    /// </summary>
    public sealed class PanelRules<T> where T : class
    {
        private readonly ClashRuleSet _rules;
        private readonly string _test;
        private readonly ISetContents<T> _sets;
        private readonly IModelTree<T> _model;
        private readonly Dictionary<string, HashSet<T>> _contents = new Dictionary<string, HashSet<T>>(StringComparer.OrdinalIgnoreCase);
        private IList<SetNode> _tree;

        /// <summary>Set names of rules that no set of the document has.</summary>
        public readonly List<string> MissingSets = new List<string>();

        public PanelRules(ClashRuleSet rules, string test, ISetContents<T> sets, IModelTree<T> model)
        {
            _rules = rules;
            _test = test;
            _sets = sets;
            _model = model;
        }

        /// <summary>False when nothing gives this test a priority: the panel then shows no priorities at all.</summary>
        public bool Ruled { get { return _rules.AppliesTo(_test); } }

        /// <summary>The cards of the test with what the rules say about them.</summary>
        public List<PanelGroup<T>> Build(IList<PanelClash<T>> clashes, bool closed = false)
        {
            // An entry that only names who is responsible still has something to show.
            bool anything = Ruled || _rules.Override(_test) != null;
            List<PanelGroup<T>> groups = PanelGrouping.Build(clashes, anything ? (Func<PanelClash<T>, RuleHit>)Evaluate : null, closed);
            if (!Ruled) { foreach (PanelGroup<T> g in groups) { g.Reason = null; } }
            return groups;
        }

        public bool MarksAttention { get { return _rules.MarksAttention; } }

        /// <summary>What the rules say about one clash of this test; null when nothing.</summary>
        public RuleHit Hit(PanelClash<T> clash) { return Evaluate(clash); }

        private RuleHit Evaluate(PanelClash<T> clash)
        {
            return _rules.Evaluate(new ClashFacts
            {
                Test = _test,
                OverlapMm = clash.DepthMm,
                Level = (clash.First == null ? null : clash.First.Level) ?? (clash.Second == null ? null : clash.Second.Level),
                A = Facts(clash.First, clash.FirstItem),
                B = Facts(clash.Second, clash.SecondItem)
            });
        }

        private SideFacts Facts(PanelSide<T> side, T item)
        {
            var facts = new SideFacts();
            if (side == null) { return facts; }
            if (side.Element.Category != null) { facts.Categories = new[] { side.Element.Category }; }
            T piece = item ?? side.Element.Item;
            facts.InSet = pattern => InSet(pattern, piece);
            return facts;
        }

        private bool InSet(string pattern, T item)
        {
            HashSet<T> contents = Contents(pattern);
            T current = item;
            for (int level = 0; current != null && level < ItemId.MaxPathLength; level++)
            {
                if (contents.Contains(current)) { return true; }
                current = _model.Parent(current);
            }
            return false;
        }

        /// <summary>Everything in the sets whose name or path fits the pattern; read once.</summary>
        private HashSet<T> Contents(string pattern)
        {
            HashSet<T> items;
            if (_contents.TryGetValue(pattern, out items)) { return items; }
            _contents[pattern] = items = new HashSet<T>();
            if (_tree == null) { _tree = _sets.Tree(); }
            if (Add(_tree, pattern, items) == 0) { MissingSets.Add(pattern); }
            return items;
        }

        private int Add(IList<SetNode> nodes, string pattern, HashSet<T> into)
        {
            int found = 0;
            foreach (SetNode node in nodes)
            {
                if (node.Kind == SetKind.Folder) { found += Add(node.Children, pattern, into); continue; }
                if (!ClashRuleSet.Wildcard(pattern, node.Name) && !ClashRuleSet.Wildcard(pattern, node.Path)) { continue; }
                found++;
                foreach (T item in _sets.ItemsOf(node)) { into.Add(item); }
            }
            return found;
        }
    }
}
