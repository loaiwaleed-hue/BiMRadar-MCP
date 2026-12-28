using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>list_sets.</summary>
    public static class SetQueries<T> where T : class
    {
        public static Dictionary<string, object> List(ISetStore<T> store, Dictionary<string, object> args, ScanBudget budget)
        {
            object v;
            bool count = args != null && args.TryGetValue("count_search", out v) && v is bool && (bool)v;
            var all = new List<SetNode>(SetPaths.Flatten(store.Tree()));
            PageWindow page = PageWindow.Create(args, all.Count, 100, 500);
            var list = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                SetNode n = all[i];
                var d = new Dictionary<string, object> { { "name", n.Name }, { "path", n.Path }, { "type", n.KindName } };
                if (n.Kind == SetKind.Selection && n.ExplicitCount.HasValue) { d["itemCount"] = n.ExplicitCount.Value; }
                // Running searches is the expensive part, so only on request and only while there is time.
                if (n.Kind == SetKind.Search && count && budget.Take()) { d["itemCount"] = store.CountSet(n); }
                if (n.Kind == SetKind.Folder) { d["children"] = n.Children.Count; }
                list.Add(d);
            }
            var result = new Dictionary<string, object> { { "sets", list } };
            page.AddTo(result);
            return result;
        }
    }

    /// <summary>Base of the set write tools (one Navisworks transaction each, through the shared WriteRunner).</summary>
    public abstract class SetWriteOp<T> : IWriteOp<ISetStore<T>> where T : class
    {
        public const string UndoNotVerified =
            "It has not been verified in a live Navisworks that Undo reverts changes to sets; check with a copy of the model first.";

        public abstract string Name { get; }
        public abstract string ActionTitle { get; }
        public virtual PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        public Plan BuildPlan(ISetStore<T> store, Dictionary<string, object> arguments)
        {
            var plan = new Plan();
            Build(store, arguments ?? new Dictionary<string, object>(), plan);
            plan.Warnings.Add(UndoNotVerified);
            return plan;
        }

        protected abstract void Build(ISetStore<T> store, Dictionary<string, object> arguments, Plan plan);

        public abstract Dictionary<string, object> Apply(ISetStore<T> store, Plan plan);
    }

    /// <summary>Where a new or replaced set goes, shared by the two create tools and clash_between.</summary>
    public sealed class SetTarget
    {
        public List<string> Folder;
        public string Name;
        /// <summary>The set of this name already in the folder, or null.</summary>
        public SetNode Existing;

        public string Path
        {
            get { return string.Join("/", new List<string>(Folder) { Name }); }
        }

        /// <summary>Adds the preview line; an existing set without overwrite, or a folder of that name, blocks the plan.</summary>
        public PlanItem Preview(Plan plan, string after, bool overwrite)
        {
            var item = new PlanItem
            {
                UniqueId = Path,
                Label = "set " + Path,
                Before = Existing == null ? "does not exist" : "existing " + Existing.KindName + " set",
                After = (Existing == null ? "create " : "replace with ") + after,
                State = this
            };
            if (Existing != null && Existing.Kind == SetKind.Folder)
            {
                item.Before = "existing folder";
                item.Error = "'" + Path + "' is a folder; choose another name.";
            }
            else if (Existing != null && !overwrite)
            {
                item.Error = "A set '" + Path + "' already exists. Pass overwrite=true to replace it.";
            }
            plan.Items.Add(item);
            return item;
        }

        public static SetTarget Locate(IList<SetNode> tree, List<string> folder, string name)
        {
            var walked = new List<string>();
            foreach (string part in folder)
            {
                SetNode at = SetPaths.Child(tree, walked, part);
                if (at != null && at.Kind != SetKind.Folder)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + at.Path + "' is a set, not a folder.");
                }
                walked.Add(part);
            }
            return new SetTarget { Folder = folder, Name = name, Existing = SetPaths.Child(tree, folder, name) };
        }
    }

    public sealed class CreateSearchSetOp<T> : SetWriteOp<T> where T : class
    {
        public override string Name { get { return "create_search_set"; } }
        public override string ActionTitle { get { return "Create search set"; } }

        protected override void Build(ISetStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            string name = SetPaths.Name(ReadArgs.Text(arguments, "name", true), "name");
            List<string> folder = SetPaths.Folder(ReadArgs.Text(arguments, "folder", false));
            object conditions, groups;
            arguments.TryGetValue("conditions", out conditions);
            arguments.TryGetValue("or_groups", out groups);
            if ((conditions == null) == (groups == null))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Give either 'conditions' (ANDed) or 'or_groups' (a list of condition lists).");
            }
            SearchSpec spec = SearchSpec.Parse(conditions ?? groups, conditions != null ? "conditions" : "or_groups");
            bool overwrite = SetArgs.Flag(arguments, "overwrite");

            SetTarget target = SetTarget.Locate(store.Tree(), folder, name);
            int count = store.CountMatches(spec);
            target.Preview(plan, "search set: " + spec.Text + " (" + count + " item(s) now)", overwrite);
            if (count == 0) { plan.Warnings.Add("The search finds no items now; check the category, property and value spelling (case matters)."); }
            plan.State = new object[] { target, spec, count };
        }

        public override Dictionary<string, object> Apply(ISetStore<T> store, Plan plan)
        {
            var state = (object[])plan.State;
            var target = (SetTarget)state[0];
            store.SaveSearchSet(target.Folder, target.Name, (SearchSpec)state[1]);
            return new Dictionary<string, object> { { "set", target.Path }, { "type", "search" }, { "itemCount", state[2] } };
        }
    }

    public sealed class CreateSelectionSetOp<T> : SetWriteOp<T> where T : class
    {
        public const int MaxIds = 5000;

        private readonly INavisModel<T> _model;
        private readonly PathCache _cache;
        private readonly ScanBudget _budget;

        public CreateSelectionSetOp(INavisModel<T> model, PathCache cache, ScanBudget budget)
        {
            _model = model;
            _cache = cache;
            _budget = budget;
        }

        public override string Name { get { return "create_selection_set"; } }
        public override string ActionTitle { get { return "Create selection set"; } }

        protected override void Build(ISetStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            string name = SetPaths.Name(ReadArgs.Text(arguments, "name", true), "name");
            List<string> folder = SetPaths.Folder(ReadArgs.Text(arguments, "folder", false));
            bool current = SetArgs.Flag(arguments, "from_selection");
            object raw;
            bool hasIds = arguments.TryGetValue("item_ids", out raw) && raw != null;
            if (current == hasIds)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Give either 'item_ids' or 'from_selection': true.");
            }
            var items = new List<T>();
            if (current)
            {
                if (_model.SelectionCount == 0) { throw new RpcException(ErrorCodes.InvalidParams, "Nothing is selected in Navisworks."); }
                items.AddRange(_model.Selection);
            }
            else
            {
                IList<string> ids = ReadArgs.Ids(arguments, "item_ids", MaxIds);
                if (ids.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "'item_ids' is empty."); }
                foreach (Located<T> found in new ItemLocator<T>(_model, _cache).Resolve(ids, _budget)) { items.Add(found.Item); }
            }

            SetTarget target = SetTarget.Locate(store.Tree(), folder, name);
            target.Preview(plan, "selection set of " + items.Count + " item(s)", SetArgs.Flag(arguments, "overwrite"));
            plan.State = new object[] { target, items };
        }

        public override Dictionary<string, object> Apply(ISetStore<T> store, Plan plan)
        {
            var state = (object[])plan.State;
            var target = (SetTarget)state[0];
            var items = (List<T>)state[1];
            store.SaveSelectionSet(target.Folder, target.Name, items);
            return new Dictionary<string, object> { { "set", target.Path }, { "type", "selection" }, { "itemCount", items.Count } };
        }
    }

    public sealed class DeleteSetOp<T> : SetWriteOp<T>, IAsksBeforeLoss where T : class
    {
        public override string Name { get { return "delete_set"; } }
        public override string ActionTitle { get { return "Delete set"; } }
        public override PermissionLevel Level { get { return PermissionLevel.Delete; } }

        protected override void Build(ISetStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            SetNode node = SetPaths.Find(store.Tree(), ReadArgs.Text(arguments, "set", true), true);
            int inside = 0;
            foreach (SetNode child in SetPaths.Flatten(node.Children)) { inside++; }
            var item = new PlanItem
            {
                UniqueId = node.Path,
                Label = node.KindName + " " + node.Path,
                Before = node.Kind == SetKind.Folder ? "folder with " + inside + " entr(ies)" : node.KindName + " set",
                After = "deleted",
                State = node
            };
            if (inside > 0 && !SetArgs.Flag(arguments, "include_contents"))
            {
                item.Error = "The folder is not empty. Pass include_contents=true to delete it with everything in it.";
            }
            plan.Items.Add(item);
            plan.Warnings.Add("Clash tests that use a deleted set lose that link.");
        }

        /// <summary>Whether Undo brings a set back is not verified, so a delete always asks.</summary>
        public string LossQuestion(Plan plan)
        {
            var node = (SetNode)plan.Items[0].State;
            int inside = 0;
            foreach (SetNode child in SetPaths.Flatten(node.Children)) { inside++; }
            return "Delete '" + node.Path + "'" + (inside > 0 ? " and the " + inside + " item(s) in it" : "") + "?\n\n"
                + "Clash tests that use it lose that link. It has not been verified that Undo brings it back.";
        }

        public override Dictionary<string, object> Apply(ISetStore<T> store, Plan plan)
        {
            var node = (SetNode)plan.Items[0].State;
            store.Delete(node);
            return new Dictionary<string, object> { { "deleted", node.Path } };
        }
    }

    public static class SetArgs
    {
        /// <summary>A boolean argument, false when absent.</summary>
        public static bool Flag(Dictionary<string, object> args, string name)
        {
            object v;
            if (args == null || !args.TryGetValue(name, out v) || v == null) { return false; }
            if (v is bool) { return (bool)v; }
            throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be true or false.");
        }
    }
}
