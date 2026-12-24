using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static void RegisterNavisworksShowInRevit()
        {
            Add("show in revit: both sides, each element once, with its model's files as plain text", () =>
            {
                var model = new FakeModel();
                var arc = new Node { Name = "arc" };
                var mep = new Node { Name = "mep" };
                model.RootList.Add(arc);
                model.RootList.Add(mep);
                var wall = Element("w", arc.Add("Level 1").Add("Wall"), 11, null, "arc.rvt");
                var duct = Element("d", mep.Add("Duct"), null, WallUniqueId, null);
                var mesh = new ElementInfo<Node> { Key = "m", Name = "Mesh", Item = mep.Add("Mesh") };

                ShowRequest request = RevitTargets.Collect(Card(Pair(wall, duct), Pair(wall, duct), Pair(wall, mesh)), model);

                Equal(2, request.Targets.Count, "each element once");
                Equal(2, request.Total, "with an id");
                Equal(1, request.NoId, "without an id");
                RevitTarget first = request.Targets[0];
                Equal(11L, first.ElementId.Value, "item 1 first");
                Equal("arc.rvt", first.ItemSource, "the item's own source file");
                Equal(@"C:\j\arc.rvt|C:\j\arc.nwc", string.Join("|", first.Sources.ToArray()), "design file, then loaded file");
                Equal(WallUniqueId, request.Targets[1].UniqueId, "uid");
                Equal(@"C:\j\mep.rvt|C:\j\mep.nwc", string.Join("|", request.Targets[1].Sources.ToArray()), "its own model");
            });

            Add("show in revit: more than 200 elements are cut, keeping both sides", () =>
            {
                var model = new FakeModel();
                var root = new Node { Name = "m" };
                model.RootList.Add(root);
                var pairs = new List<PanelClash<Node>>();
                for (int i = 0; i < 150; i++)
                {
                    pairs.Add(Pair(Element("a" + i, root.Add("a", false), 1000 + i, null, null), Element("b" + i, root.Add("b", false), 5000 + i, null, null)));
                }
                ShowRequest request = RevitTargets.Collect(Card(pairs.ToArray()), model);
                Equal(RevitTargets.MaxElements, request.Targets.Count, "limit");
                Equal(300, request.Total, "all counted");
                Equal(100, request.Targets.Count(t => t.ElementId < 5000), "half from each side");
            });
        }

        private static ElementInfo<Node> Element(string key, Node item, long? elementId, string uniqueId, string source)
        {
            return new ElementInfo<Node>
            {
                Key = key, Item = item, Name = item.Name, SourceFile = source,
                Revit = new RevitIdentity { ElementId = elementId, UniqueId = uniqueId }
            };
        }

        private static PanelClash<Node> Pair(ElementInfo<Node> a, ElementInfo<Node> b)
        {
            return new PanelClash<Node> { Id = "r", Status = "New", First = new PanelSide<Node> { Element = a }, Second = new PanelSide<Node> { Element = b } };
        }

        private static PanelGroup<Node> Card(params PanelClash<Node>[] clashes)
        {
            var group = new PanelGroup<Node>();
            group.Clashes.AddRange(clashes);
            return group;
        }
    }
}
