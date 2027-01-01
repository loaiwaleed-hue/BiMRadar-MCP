using System;
using System.Linq;
using BIMRadar.Mcp.Shared.Compare;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static ModelState Model(params ElementState[] elements)
        {
            var m = new ModelState { Title = "m", Time = new DateTime(2026, 1, 1) };
            foreach (ElementState e in elements) { m.Add(e); }
            return m;
        }

        private static ElementState Item(string uid, double x = 0, double width = 100, string type = "T", string mark = "1")
        {
            var e = new ElementState { Uid = uid, Id = uid[0], Category = "Walls", Name = "W", Type = type, Box = new[] { x, 0, 0, x + width, 100, 100 } };
            e.Parameters["Mark"] = mark;
            return e;
        }

        private static void RegisterModelCompare()
        {
            Add("model compare: added, changed with what changed, deleted; tiny moves ignored", () =>
            {
                ModelState old = Model(Item("a"), Item("b"), Item("c"), Item("d"), Item("e"));
                ModelState now = Model(Item("a", 2), Item("b", 50), Item("c", 0, 200), Item("d", 0, 100, "U", "2"), Item("f"));
                var changes = ModelDiff.Compare(ModelState.FromJson(old.ToJson()), now);
                Equal("Added f;Changed b moved;Changed c shape or size;Changed d type: T to U; parameters: Mark;Deleted e",
                    string.Join(";", changes.Select(c => (c.Kind + " " + c.Element.Uid + " " + c.What).Trim()).ToArray()), "changes");
                True(ModelDiff.Csv(changes).Contains("Deleted"), "csv");
            });
            Add("model compare: two different models are refused", () =>
                Throws<InvalidOperationException>(() => ModelDiff.Compare(Model(Item("a")), Model(Item("b")))));
        }
    }
}
