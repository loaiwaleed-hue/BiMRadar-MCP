using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>Where a step's parameter value comes from, as the builder shows it.</summary>
    public enum ValueSource
    {
        /// <summary>A value typed in the builder; empty = the routine's own default.</summary>
        Fixed,
        /// <summary>Asked once when the workflow starts; steps with the same question share the answer.</summary>
        Ask,
        /// <summary>Taken from what an earlier step returned.</summary>
        FromStep,
        /// <summary>Something the builder has no simple control for (for example text with a value inside it). Kept as it is.</summary>
        Custom
    }

    public sealed class DraftValue
    {
        public string Name;
        public ValueSource Source = ValueSource.Fixed;
        /// <summary>Fixed: the value. Ask: the question name. FromStep: the name of the returned value, empty = all of it.</summary>
        public string Text = "";
        /// <summary>FromStep only; 0 when the step it used was removed.</summary>
        public int FromStep;
        /// <summary>The stored argument the row was read from (null = none).</summary>
        public object Raw;
        public string RawText;
    }

    public sealed class DraftStep
    {
        public string Routine;
        public string Store;
        public bool Enabled = true;
        public bool SkipIfEmpty;
        public List<DraftValue> Values = new List<DraftValue>();
    }

    /// <summary>A plain-words problem and where it belongs: step 0 = the workflow itself; Parameter may be null.</summary>
    public sealed class DraftProblem
    {
        public int Step;
        public string Parameter;
        public string Text;
        public override string ToString() { return (Step > 0 ? "Step " + Step + ": " : "") + Text; }
    }

    /// <summary>The workflow builder's model: a recipe made of routine steps, edited as rows. Revit-free.</summary>
    public sealed class WorkflowDraft
    {
        /// <summary>A step number no recipe can have: what a reference to a removed step is turned into.</summary>
        private const int Gone = 99;
        private static readonly Regex StepNumber = new Regex(@"(\{\{\s*steps\.)([1-9][0-9]?)(?=\.result)", RegexOptions.CultureInvariant);

        public string Id;
        public string Name = "";
        public string Group = "";
        public string Description = "";
        public string Author = "";
        public readonly List<DraftStep> Steps = new List<DraftStep>();
        private List<RoutineParameter> _questions = new List<RoutineParameter>();
        private readonly Func<string, string, RoutineEntry> _find;

        public WorkflowDraft(Func<string, string, RoutineEntry> find) { _find = find; }

        public RoutineEntry RoutineOf(DraftStep s)
        {
            try
            {
                RoutineEntry e = _find(s.Routine, s.Store);
                return e != null && e.IsValid ? e : null;
            }
            catch (RoutineException) { return null; }
        }

        private RoutineParameter Definition(DraftStep s, string name)
        {
            RoutineEntry e = RoutineOf(s);
            return e == null ? null : e.Definition.Parameters.Find(p => p.Name == name);
        }

        // ------------------------------------------------------------------ read

        public static WorkflowDraft FromRecipe(RecipeDefinition r, Func<string, string, RoutineEntry> find)
        {
            var d = new WorkflowDraft(find)
            {
                Id = r.Id, Name = r.Name ?? "", Group = r.Group ?? "", Description = r.Description ?? "", Author = r.Author ?? "",
                _questions = new List<RoutineParameter>(r.Parameters)
            };
            foreach (RecipeStep s in r.Steps)
            {
                var step = new DraftStep { Routine = s.Routine, Store = s.Store, Enabled = !s.Disabled, SkipIfEmpty = s.SkipIfEmpty };
                RoutineEntry e = d.RoutineOf(step);
                var done = new HashSet<string>(StringComparer.Ordinal);
                if (e != null)
                {
                    foreach (RoutineParameter p in e.Definition.Parameters)
                    {
                        object raw;
                        bool has = s.Arguments.TryGetValue(p.Name, out raw);
                        step.Values.Add(Row(p, p.Name, has, raw));
                        done.Add(p.Name);
                    }
                }
                // Values the routine does not have (any more) are kept, so that nothing is lost by opening a workflow.
                foreach (var kv in s.Arguments)
                {
                    if (!done.Contains(kv.Key)) { step.Values.Add(new DraftValue { Name = kv.Key, Source = ValueSource.Custom, Raw = kv.Value }); }
                }
                d.Steps.Add(step);
            }
            return d;
        }

        private static DraftValue Row(RoutineParameter p, string name, bool has, object raw)
        {
            var v = new DraftValue { Name = name };
            if (!has || raw == null) { return v; }
            v.Raw = raw;
            List<RecipeReference> refs = Placeholders.All(raw);
            if (refs.Count == 0)
            {
                v.Text = v.RawText = ParameterTable.Text(p, raw);
                return v;
            }
            var s = raw as string;
            RecipeReference only = null;
            if (s != null)
            {
                List<object> parts = Placeholders.Split(s);
                if (parts.Count == 1) { only = parts[0] as RecipeReference; }
            }
            if (only != null && only.Step == 0)
            {
                v.Source = ValueSource.Ask;
                v.Text = only.Parameter;
                return v;
            }
            if (only != null && only.Path.Count > 0 && "value".Equals(only.Path[0]))
            {
                v.Source = ValueSource.FromStep;
                v.FromStep = only.Step;
                int at = only.Text.IndexOf(".result.value", StringComparison.Ordinal);
                v.Text = only.Text.Substring(at + ".result.value".Length).TrimStart('.');
                return v;
            }
            v.Source = ValueSource.Custom;
            return v;
        }

        // ------------------------------------------------------------------ steps

        public DraftStep Add(RoutineEntry routine)
        {
            var step = new DraftStep { Routine = routine.Id, Store = routine.Store };
            foreach (RoutineParameter p in routine.Definition.Parameters)
            {
                var v = new DraftValue { Name = p.Name };
                // A value the routine cannot do without starts as a question.
                if (p.Required && p.Default == null) { v.Source = ValueSource.Ask; v.Text = p.Name; }
                step.Values.Add(v);
            }
            Steps.Add(step);
            return step;
        }

        public void Remove(int index)
        {
            Steps.RemoveAt(index);
            Renumber(old => old == index + 1 ? Gone : old > index + 1 ? old - 1 : old);
        }

        /// <summary>Moves a step up (-1) or down (+1); references follow the step they meant.</summary>
        public bool Move(int index, int by)
        {
            int to = index + by;
            if (index < 0 || index >= Steps.Count || to < 0 || to >= Steps.Count) { return false; }
            DraftStep s = Steps[index];
            Steps[index] = Steps[to];
            Steps[to] = s;
            Renumber(old => old == index + 1 ? to + 1 : old == to + 1 ? index + 1 : old);
            return true;
        }

        private void Renumber(Func<int, int> map)
        {
            foreach (DraftStep s in Steps)
            {
                foreach (DraftValue v in s.Values)
                {
                    if (v.Source == ValueSource.FromStep && v.FromStep > 0)
                    {
                        int to = map(v.FromStep);
                        v.FromStep = to == Gone ? 0 : to;
                    }
                    else if (v.Source == ValueSource.Custom) { v.Raw = Rewrite(v.Raw, map); }
                }
            }
        }

        private static object Rewrite(object value, Func<int, int> map)
        {
            var s = value as string;
            if (s != null)
            {
                return StepNumber.Replace(s, m => m.Groups[1].Value
                    + map(int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
            }
            var d = value as Dictionary<string, object>;
            if (d != null)
            {
                var copy = new Dictionary<string, object>();
                foreach (var kv in d) { copy[kv.Key] = Rewrite(kv.Value, map); }
                return copy;
            }
            var l = value as List<object>;
            if (l != null) { return l.ConvertAll(x => Rewrite(x, map)); }
            return value;
        }

        // ------------------------------------------------------------------ write

        /// <summary>The recipe to save or test. Problems are in plain words; the recipe is only usable when there are none.</summary>
        public RecipeDefinition ToRecipe(List<DraftProblem> problems)
        {
            var r = new RecipeDefinition
            {
                Id = Id, Name = (Name ?? "").Trim(), Group = (Group ?? "").Trim(), Description = (Description ?? "").Trim(), Author = Author ?? ""
            };
            if (r.Name.Length == 0) { Add(problems, 0, null, "Give the workflow a name."); }
            else if (r.Name.Length > RoutineValidation.MaxNameLength) { Add(problems, 0, null, "The name is too long (at most " + RoutineValidation.MaxNameLength + " characters)."); }
            if (r.Group.Length > RoutineValidation.MaxGroupLength) { Add(problems, 0, null, "The group is too long (at most " + RoutineValidation.MaxGroupLength + " characters)."); }
            if (Steps.Count == 0) { Add(problems, 0, null, "Add at least one routine."); }
            if (Steps.Count > RecipeValidation.MaxSteps) { Add(problems, 0, null, "At most " + RecipeValidation.MaxSteps + " steps."); }

            var questions = new Dictionary<string, RoutineParameter>(StringComparer.Ordinal);
            var order = new List<string>();
            for (int i = 0; i < Steps.Count; i++)
            {
                DraftStep step = Steps[i];
                int number = i + 1;
                var s = new RecipeStep
                {
                    Routine = step.Routine, Store = step.Store, App = RecipeStep.Revit, Disabled = !step.Enabled, SkipIfEmpty = step.SkipIfEmpty
                };
                if (RoutineOf(step) == null && step.Enabled) { Add(problems, number, null, "The routine '" + step.Routine + "' is missing or damaged. Remove the step or restore the routine."); }
                foreach (DraftValue v in step.Values)
                {
                    RoutineParameter p = Definition(step, v.Name);
                    switch (v.Source)
                    {
                        case ValueSource.Custom:
                            if (v.Raw != null) { s.Arguments[v.Name] = v.Raw; }
                            if (p == null && RoutineOf(step) != null && step.Enabled)
                            {
                                Add(problems, number, v.Name, "The routine no longer has a parameter '" + v.Name + "'.");
                            }
                            foreach (RecipeReference reference in References(v.Raw))
                            {
                                if (reference.Step == 0) { Question(questions, order, reference.Parameter, null, problems, number, v.Name); }
                                else if (reference.Step >= number) { Add(problems, number, v.Name, "'" + v.Name + "' uses a step that does not run before this one."); }
                            }
                            break;
                        case ValueSource.Fixed:
                            Fixed(s, v, p, step, problems, number);
                            break;
                        case ValueSource.Ask:
                            string question = (v.Text ?? "").Trim();
                            string bad = question == "steps" ? "x" : RoutineValidation.ParameterNameProblem(question);
                            if (bad != null) { Add(problems, number, v.Name, "The question name uses only letters, digits and _ and starts with a letter."); break; }
                            s.Arguments[v.Name] = "{{" + question + "}}";
                            Question(questions, order, question, p, problems, number, v.Name);
                            break;
                        case ValueSource.FromStep:
                            From(s, v, problems, number);
                            break;
                    }
                }
                r.Steps.Add(s);
            }
            foreach (string name in order) { r.Parameters.Add(questions[name]); }

            // A last pass with the store's own rules, for anything the rows above cannot express.
            if (problems.Count == 0)
            {
                RecipeDefinition check = r.Id != null ? r : Copy(r, "x");
                foreach (string p in RecipeValidation.Validate(check)) { Add(problems, 0, null, p); }
            }
            return r;
        }

        private static RecipeDefinition Copy(RecipeDefinition r, string id)
        {
            return new RecipeDefinition { Id = id, Name = r.Name, Group = r.Group, Description = r.Description, Author = r.Author, Parameters = r.Parameters, Steps = r.Steps };
        }

        private static List<RecipeReference> References(object raw)
        {
            try { return Placeholders.All(raw); }
            catch (RecipeException) { return new List<RecipeReference>(); }
        }

        private void Fixed(RecipeStep s, DraftValue v, RoutineParameter p, DraftStep step, List<DraftProblem> problems, int number)
        {
            if (p == null)
            {
                if (v.Raw != null) { s.Arguments[v.Name] = v.Raw; }
                return;
            }
            if (v.Raw != null && v.Text == v.RawText && References(v.Raw).Count == 0)
            {
                s.Arguments[v.Name] = v.Raw;   // untouched: stored exactly as it was
                object converted; string why;
                if (step.Enabled && !ParameterBinder.TryConvert(p, v.Raw, out converted, out why)) { Add(problems, number, v.Name, "'" + v.Name + "' " + why + "."); }
                return;
            }
            if ((v.Text ?? "").IndexOf("{{", StringComparison.Ordinal) >= 0) { Add(problems, number, v.Name, "A fixed value cannot contain '{{'."); return; }
            object value; string error;
            if (!ParameterTable.TryValue(p, v.Text, out value, out error)) { Add(problems, number, v.Name, "'" + v.Name + "': " + error); return; }
            if (value == null)
            {
                if (step.Enabled && p.Required && p.Default == null) { Add(problems, number, v.Name, "'" + v.Name + "' needs a value."); }
                return;
            }
            s.Arguments[v.Name] = value;
        }

        private void From(RecipeStep s, DraftValue v, List<DraftProblem> problems, int number)
        {
            if (v.FromStep <= 0) { Add(problems, number, v.Name, "'" + v.Name + "' used a step that was removed. Choose again."); return; }
            if (v.FromStep >= number) { Add(problems, number, v.Name, "'" + v.Name + "' uses step " + v.FromStep + ", which does not run before this one."); return; }
            if (!Steps[v.FromStep - 1].Enabled && Steps[number - 1].Enabled)
            {
                Add(problems, number, v.Name, "'" + v.Name + "' uses step " + v.FromStep + ", which is switched off.");
            }
            string path = (v.Text ?? "").Trim();
            string tail = path.Length == 0 ? "" : path.StartsWith("[", StringComparison.Ordinal) ? path : "." + path;
            string text = "{{steps." + v.FromStep + ".result.value" + tail + "}}";
            try { Placeholders.Split(text); }
            catch (RecipeException) { Add(problems, number, v.Name, "Write one name (letters, digits, - and _), or leave it empty."); return; }
            if (path.IndexOf("}", StringComparison.Ordinal) >= 0) { Add(problems, number, v.Name, "Write one name, or leave it empty."); return; }
            s.Arguments[v.Name] = text;
        }

        private void Question(Dictionary<string, RoutineParameter> questions, List<string> order, string name, RoutineParameter p,
            List<DraftProblem> problems, int number, string parameter)
        {
            RoutineParameter existing;
            if (!questions.TryGetValue(name, out existing))
            {
                RoutineParameter old = _questions.Find(q => q.Name == name);
                if (old != null && (p == null || WorkflowPlanner.Incompatible(old, p) == null)) { existing = RoutineEditing.Clone(old); }
                else if (p != null)
                {
                    existing = RoutineEditing.Clone(p);
                    existing.Name = name;
                }
                else { existing = new RoutineParameter { Name = name }; }
                questions[name] = existing;
                order.Add(name);
            }
            if (p == null) { return; }
            string why = WorkflowPlanner.Incompatible(existing, p);
            if (why != null) { Add(problems, number, parameter, "The question '" + name + "' is shared with a value of another kind: " + why + ". Use another question name."); return; }
            if (p.Required && p.Default == null) { existing.Required = true; }
        }

        private static void Add(List<DraftProblem> problems, int step, string parameter, string text)
        {
            problems.Add(new DraftProblem { Step = step, Parameter = parameter, Text = text });
        }

        /// <summary>A free recipe id made from the name; names without a-z or digits become "workflow".</summary>
        public static string FreeId(RecipeStore store, string name)
        {
            string basis = RoutineValidation.Slugify(name);
            if (basis.Length == 0) { basis = "workflow"; }
            if (basis.Length > 58) { basis = basis.Substring(0, 58).TrimEnd('-'); }
            string id = basis;
            for (int n = 2; System.IO.Directory.Exists(store.FolderFor(id)); n++) { id = basis + "-" + n; }
            return id;
        }
    }
}
