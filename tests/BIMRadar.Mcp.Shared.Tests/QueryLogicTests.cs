using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static Dictionary<string, object> Args(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) { d[(string)kv[i]] = kv[i + 1]; }
            return d;
        }

        private static ParamCondition Filter(string op, object value = null)
        {
            var d = Args("parameter", "Mark", "op", op);
            if (value != null) { d["value"] = value; }
            return ParamCondition.Parse(d);
        }

        private static void RegisterQueryLogic()
        {
            // ---------------------------------------------------------------- paging
            Add("paging: defaults, first page of many", () =>
            {
                var p = PageWindow.Create(Args(), 1000, 200, 2000);
                Equal(200, p.Limit, "default limit");
                Equal(0, p.Offset, "default offset");
                Equal(200, p.Returned, "returned");
                True(p.Truncated, "more follow");
                Equal(200, p.NextOffset.Value, "next offset");
            });

            Add("paging: last page is short and not truncated", () =>
            {
                var p = PageWindow.Create(Args("limit", 200L, "offset", 900L), 1000, 200, 2000);
                Equal(100, p.Returned, "returned");
                True(!p.Truncated, "last page");
                True(!p.NextOffset.HasValue, "no next offset");
            });

            Add("paging: exact fit is not truncated; empty result; offset past the end", () =>
            {
                Equal(false, PageWindow.Create(Args("limit", 10L), 10, 200, 2000).Truncated, "exact fit");
                var empty = PageWindow.Create(Args(), 0, 200, 2000);
                Equal(0, empty.Returned, "none returned");
                Equal(false, empty.Truncated, "not truncated");
                var past = PageWindow.Create(Args("offset", 5000L), 10, 200, 2000);
                Equal(0, past.Returned, "past the end returns nothing");
                Equal(false, past.Truncated, "and is not truncated");
            });

            Add("paging: limit above the max, zero, negative offset and non-numbers are refused (never clamped)", () =>
            {
                Throws<RpcException>(() => PageWindow.Create(Args("limit", 2001L), 5, 200, 2000));
                Throws<RpcException>(() => PageWindow.Create(Args("limit", 0L), 5, 200, 2000));
                Throws<RpcException>(() => PageWindow.Create(Args("offset", -1L), 5, 200, 2000));
                Throws<RpcException>(() => PageWindow.Create(Args("limit", "ten"), 5, 200, 2000));
                Throws<RpcException>(() => PageWindow.Create(Args("limit", 1.5), 5, 200, 2000));
                Equal(2000, PageWindow.Create(Args("limit", 2000L), 5, 200, 2000).Limit, "the max itself is fine");
                Equal(7, PageWindow.Create(Args("limit", 7.0), 50, 200, 2000).Limit, "a whole double is fine");
            });

            Add("paging: AddTo writes total, offset, limit, returned, truncated, nextOffset", () =>
            {
                var r = new Dictionary<string, object>();
                PageWindow.Create(Args("limit", 3L, "offset", 3L), 8, 200, 2000).AddTo(r);
                Equal(8, r["total"], "total");
                Equal(3, r["returned"], "returned");
                Equal(true, r["truncated"], "truncated");
                Equal(6, r["nextOffset"], "nextOffset");
                var last = new Dictionary<string, object>();
                PageWindow.Create(Args("limit", 5L, "offset", 5L), 8, 200, 2000).AddTo(last);
                True(!last.ContainsKey("nextOffset"), "no nextOffset on the last page");
            });

            // ---------------------------------------------------------------- filter ops
            Add("filter ops: all six names parse (any case, padded); others are refused with the list", () =>
            {
                Equal(FilterOp.EqualTo, ParamCondition.ParseOp("equals"), "equals");
                Equal(FilterOp.Contains, ParamCondition.ParseOp(" Contains "), "contains");
                Equal(FilterOp.GreaterThan, ParamCondition.ParseOp("GT"), "gt");
                Equal(FilterOp.LessThan, ParamCondition.ParseOp("lt"), "lt");
                Equal(FilterOp.Empty, ParamCondition.ParseOp("empty"), "empty");
                Equal(FilterOp.NotEmpty, ParamCondition.ParseOp("not_empty"), "not_empty");
                var ex = Throws<RpcException>(() => ParamCondition.ParseOp("like"));
                True(ex.Message.Contains("not_empty") && ex.Code == ErrorCodes.InvalidParams, "message lists the valid ops");
            });

            Add("filter parse: shape errors are refused", () =>
            {
                Throws<RpcException>(() => ParamCondition.Parse("Mark=1"));
                Throws<RpcException>(() => ParamCondition.Parse(Args("op", "equals", "value", "x")));            // no parameter
                Throws<RpcException>(() => ParamCondition.Parse(Args("parameter", "Mark", "value", "x")));       // no op
                Throws<RpcException>(() => ParamCondition.Parse(Args("parameter", "Mark", "op", "equals")));     // no value
                Throws<RpcException>(() => ParamCondition.Parse(Args("parameter", "Mark", "op", "gt", "value", "tall")));
                Throws<RpcException>(() => ParamCondition.Parse(Args("parameter", "Mark", "op", "empty", "value", "x")));
                Throws<RpcException>(() => ParamCondition.Parse(Args("parameter", "Mark", "op", "equals", "value", "x", "extra", 1L)));
                Equal("Mark", Filter("empty").Parameter, "empty needs no value");
            });

            Add("filter match: equals ignores case for text, tolerates tiny float noise for numbers, compares bools", () =>
            {
                True(Filter("equals", "Door-01").Matches("door-01"), "text, any case");
                True(!Filter("equals", "Door-01").Matches("Door-02"), "different text");
                True(Filter("equals", 3000L).Matches(3000.0000001), "number with noise");
                True(Filter("equals", "3000").Matches(3000L), "number given as text");
                True(!Filter("equals", 3000L).Matches(2999.0), "different number");
                True(Filter("equals", true).Matches(true), "bool");
                True(Filter("equals", "yes").Matches(true), "bool as yes");
                True(!Filter("equals", false).Matches(true), "bool differs");
                True(!Filter("equals", "x").Matches(null), "a missing parameter never equals");
            });

            Add("filter match: contains is case-insensitive substring", () =>
            {
                True(Filter("contains", "FIRE").Matches("Fire rated 2h"), "found");
                True(!Filter("contains", "smoke").Matches("Fire rated 2h"), "not found");
                True(Filter("contains", "30").Matches(3000L), "numbers by their text");
                True(!Filter("contains", "a").Matches(null), "missing");
            });

            Add("filter match: gt and lt are strict numeric comparisons; text never matches", () =>
            {
                True(Filter("gt", 2500L).Matches(3000.0), "3000 > 2500");
                True(!Filter("gt", 3000L).Matches(3000.0), "strict");
                True(Filter("lt", 3000.5).Matches(3000L), "3000 < 3000.5");
                True(!Filter("lt", 10L).Matches("5"), "text is not a number here");
                True(!Filter("gt", 1L).Matches(null), "missing");
                True(!Filter("gt", 1L).Matches(true), "bool is not a number");
            });

            Add("filter match: empty and not_empty treat null and empty text as empty; 0 and false are values", () =>
            {
                True(Filter("empty").Matches(null), "missing is empty");
                True(Filter("empty").Matches(""), "empty text");
                True(!Filter("empty").Matches("a"), "text");
                True(!Filter("empty").Matches(0L), "zero is a value");
                True(!Filter("empty").Matches(false), "false is a value");
                True(Filter("not_empty").Matches(0L), "zero counts as filled");
                True(!Filter("not_empty").Matches(null), "missing");
                True(!Filter("not_empty").Matches(""), "empty text");
            });

            // ---------------------------------------------------------------- category names
            Add("category names: display names and enum names give the enum candidates to try", () =>
            {
                var walls = CategoryNames.EnumCandidates("Walls");
                True(walls.Contains("OST_Walls"), "Walls -> OST_Walls");
                var same = CategoryNames.EnumCandidates("OST_Rooms");
                Equal("OST_Rooms", same[0], "enum name is tried as given first");
                True(!same.Any(c => c.StartsWith("OST_OST_")), "no double prefix");
                var multi = CategoryNames.EnumCandidates("Structural Columns");
                True(multi.Contains("OST_StructuralColumns") && multi.Contains("OST_Structural_Columns"), "spaces: joined and underscored");
                Equal(0, CategoryNames.EnumCandidates("  ").Count, "blank");
                Equal(1, CategoryNames.EnumCandidates("ost_walls").Count(c => string.Equals(c, "ost_walls", StringComparison.OrdinalIgnoreCase)), "no duplicates");
            });

            // ---------------------------------------------------------------- colours
            Add("colour: hex, short hex and r,g,b parse; junk does not", () =>
            {
                Equal("#FF8000", Rgb.Parse("#ff8000").Value.ToHex(), "hex");
                Equal("#FF8000", Rgb.Parse("FF8000").Value.ToHex(), "hex without #");
                Equal("#FFAA00", Rgb.Parse("#fa0").Value.ToHex(), "short hex");
                Equal("#0A141E", Rgb.Parse("10, 20, 30").Value.ToHex(), "r,g,b");
                True(!Rgb.Parse("red").HasValue, "names are not accepted");
                True(!Rgb.Parse("300,0,0").HasValue, "out of range");
                True(!Rgb.Parse("1,2").HasValue, "too few parts");
                True(!Rgb.Parse("#12345").HasValue, "wrong length");
                True(!Rgb.Parse(null).HasValue, "null");
            });

            Add("palette: every distinct value gets its own colour, deterministic and order-independent", () =>
            {
                var a = ColorPalette.Assign(new[] { "Beta", "alpha", "Gamma", "beta", "ALPHA" });
                Equal(3, a.Count, "case-insensitive distinct values");
                Equal("alpha", a[0].Key, "sorted ignoring case");
                Equal("Beta", a[1].Key, "first spelling kept");
                Equal(3, a.Select(x => x.Value.ToHex()).Distinct().Count(), "distinct colours");
                var b = ColorPalette.Assign(new[] { "Gamma", "Beta", "alpha" });
                Equal(string.Join(",", a.Select(x => x.Key + x.Value.ToHex())), string.Join(",", b.Select(x => x.Key + x.Value.ToHex())), "same result in any input order");
            });

            Add("palette: blank values share one '(empty)' entry, listed last", () =>
            {
                var a = ColorPalette.Assign(new[] { "B", null, "", "  ", "A" });
                Equal(3, a.Count, "A, B and (empty)");
                Equal(ColorPalette.EmptyLabel, a[2].Key, "empty last");
            });

            Add("palette: the full maximum gets all-different colours; one more is refused", () =>
            {
                var values = Enumerable.Range(0, ColorPalette.MaxGroups).Select(i => "v" + i.ToString("D3")).ToList();
                var a = ColorPalette.Assign(values);
                Equal(ColorPalette.MaxGroups, a.Count, "all values coloured");
                Equal(ColorPalette.MaxGroups, a.Select(x => x.Value.ToHex()).Distinct().Count(), "no repeated colour");
                var ex = Throws<RpcException>(() => ColorPalette.Assign(values.Concat(new[] { "extra" })));
                True(ex.Code == ErrorCodes.InvalidParams && ex.Message.Contains("distinct values"), "clear message");
                Equal(0, ColorPalette.Assign(new string[0]).Count, "nothing in, nothing out");
            });

            Add("text limit: caps long text with an ellipsis, keeps short text", () =>
            {
                Equal("abc", TextLimit.Cap("abc", 5), "short");
                Equal(5, TextLimit.Cap("abcdefgh", 5).Length, "capped length");
                True(TextLimit.Cap("abcdefgh", 5).EndsWith("…"), "ellipsis");
                Equal(null, TextLimit.Cap(null, 5), "null");
            });
        }
    }
}
