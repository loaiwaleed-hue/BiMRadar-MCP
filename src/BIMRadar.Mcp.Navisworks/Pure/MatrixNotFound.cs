using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>A test that has nothing to clash on one side or both.</summary>
    public sealed class MatrixMissedTest
    {
        public string Name;
        /// <summary>"A: Walls", "B: Doors" or "both".</summary>
        public string EmptySide;
    }

    /// <summary>One element that finds nothing.</summary>
    public sealed class MatrixNotFoundLine
    {
        /// <summary>Its number in the matrix.</summary>
        public int Index;
        public string Element;
        public string Discipline;
        public string Code;
        public string Reason;
        public readonly List<MatrixMissedTest> Tests = new List<MatrixMissedTest>();
    }

    /// <summary>
    /// What the matrix did not find and why, worked out from the searches already made for the counts: no search of its
    /// own.
    /// </summary>
    public sealed class MatrixNotFound
    {
        public readonly List<MatrixNotFoundLine> Lines = new List<MatrixNotFoundLine>();
        /// <summary>Models that have the parameter, in which none of the codes looked for was found.</summary>
        public readonly List<string> NotFilled = new List<string>();
        public int EmptyTests;
        public int AllTests;

        public string Totals
        {
            get
            {
                Func<int, string> text = n => n.ToString("N0", CultureInfo.CurrentCulture);
                return text(EmptyTests) + " of " + text(AllTests) + " tests have an empty side. " + text(Lines.Count) + " element(s) find nothing."
                    + (NotFilled.Count == 0 ? "" : " Not filled yet: " + string.Join(", ", NotFilled.ToArray()) + ".");
            }
        }

        /// <param name="r">With every element counted.</param>
        public static MatrixNotFound Of(MatrixRequest r)
        {
            var result = new MatrixNotFound { AllTests = r.Matrix.Tests.Count };
            IList<MatrixModel> models = r.Finds.Select(f => f.Models).FirstOrDefault(m => m != null) ?? new MatrixModel[0];
            List<int> unfilled = Enumerable.Range(0, models.Count).Where(m => Unfilled(r, models[m], m)).ToList();
            result.NotFilled.AddRange(unfilled.Select(m => models[m].Name));

            Dictionary<MatrixTest, string> names = MatrixTestsOp<object>.TestNames(r);
            Func<int, bool> empty = i => MatrixTestsOp<object>.IsEmpty(r, i);
            result.EmptyTests = r.Matrix.Tests.Count(t => empty(t.A) || empty(t.B));
            for (int i = 0; i < r.Matrix.Elements.Count; i++)
            {
                if (!empty(i)) { continue; }
                MatrixElement e = r.Matrix.Elements[i];
                var line = new MatrixNotFoundLine { Index = i, Element = e.Label, Discipline = e.Discipline, Code = e.Value, Reason = Reason(r, i, models, unfilled) };
                foreach (MatrixTest t in r.Matrix.Tests.Where(t => t.A == i || t.B == i))
                {
                    string side = empty(t.A) && empty(t.B) ? "both" : empty(t.A) ? "A: " + r.Matrix.Elements[t.A].Label : "B: " + r.Matrix.Elements[t.B].Label;
                    line.Tests.Add(new MatrixMissedTest { Name = names[t], EmptySide = side });
                }
                result.Lines.Add(line);
            }
            return result;
        }

        private static string Error(MatrixRequest r, int element) { return r.Errors == null ? null : r.Errors[element]; }

        /// <summary>A failed or missing search proves nothing, so then the model is not called unfilled.</summary>
        private static bool Unfilled(MatrixRequest r, MatrixModel model, int number)
        {
            List<int> asked = Enumerable.Range(0, r.Finds.Count).Where(i => r.Finds[i].AsksCodeIn(model)).ToList();
            return asked.Count > 0 && asked.All(i => Error(r, i) == null && r.Counts[i].HasValue && r.In != null && r.In[i] != null && !r.In[i].Contains(number));
        }

        private static string Reason(MatrixRequest r, int element, IList<MatrixModel> models, List<int> unfilled)
        {
            MatrixFind find = r.Finds[element];
            if (Error(r, element) != null) { return "The search failed: " + Error(r, element); }
            if (!find.Usable)
            {
                string none = find.RuleUsable ? "The " + find.RuleWords + " has no file to search in." : "No category chosen.";
                if (!find.Waits || !find.MentionsParameter) { return none; }
                return none + (models.Any(m => m.Tabs.ContainsKey(find.WaitName)) ? " No model in the chosen files has " : " No model has ") + find.WaitName + ".";
            }

            List<int> asked = Enumerable.Range(0, models.Count).Where(m => find.AsksCodeIn(models[m])).ToList();
            if (asked.Count == 0)
            {
                // Named only when the user chose it.
                string name = find.RuleOnly || string.IsNullOrEmpty(find.Parameter) && !find.WaitChosen ? null : find.WaitName;
                string no = !string.IsNullOrEmpty(name) && !models.Any(m => m.Tabs.ContainsKey(name)) ? "No model has " + name + ", and the " : "The ";
                return no + find.RuleWords + " finds nothing.";
            }
            // The models of its own discipline say more, when there are any.
            string discipline = r.Matrix.Elements[element].Discipline;
            List<int> own = discipline == null ? new List<int>()
                : asked.Where(m => models[m].Discipline != null && MatrixSuggestions.Alike(models[m].Discipline, discipline)).ToList();
            if (own.Count > 0) { asked = own; }
            List<int> notFilled = asked.Where(unfilled.Contains).ToList();
            string names = string.Join(", ", notFilled.Select(m => models[m].Name).ToArray());
            string reason = notFilled.Count == asked.Count
                ? "Not filled yet: none of the codes looked for is in " + names + "."
                : find.Parameter + " is in the models, but no element has the code " + find.Code + "." + (notFilled.Count == 0 ? "" : " Not filled yet: " + names + ".");
            if (!find.RuleUsable) { return "No category chosen. " + reason; }
            return find.RuleAppliesBesideCode ? reason + " In the other models the " + find.RuleWords + " finds nothing." : reason;
        }

        /// <summary>For Excel, on one sheet: a row per element and test, under one header row.</summary>
        public IList<IList<string>> Rows()
        {
            var rows = new List<IList<string>> { new[] { "Element", "Discipline", "Code", "Why nothing is found", "Tests affected", "Test", "Empty side" } };
            foreach (MatrixNotFoundLine line in Lines)
            {
                string count = line.Tests.Count.ToString(CultureInfo.InvariantCulture);
                if (line.Tests.Count == 0) { rows.Add(new[] { line.Element, line.Discipline, line.Code, line.Reason, count, "", "" }); }
                foreach (MatrixMissedTest t in line.Tests) { rows.Add(new[] { line.Element, line.Discipline, line.Code, line.Reason, count, t.Name, t.EmptySide }); }
            }
            return rows;
        }
    }
}
