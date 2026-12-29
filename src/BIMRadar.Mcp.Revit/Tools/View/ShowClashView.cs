using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.CreateTools;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.Tools.ViewTools
{
    /// <summary>
    /// Shows a clash in one reused 3D view: dark background, item 1 red, item 2 green, everything else faded grey, cut
    /// around the clash. The view is a normal view of the model, so this is a write (docs/decisions/T79-clash-panel.md).
    /// </summary>
    internal sealed class ShowClashView : WriteTool
    {
        internal const string ViewName = "BIMRadar Clash";
        internal const int MaxElements = 2000;
        private const double UpShare = 0.75, NearMm = 3000;
        internal const int AroundMm = 2000, MinAround = 200, MaxAround = 50000;
        // Every faded thing in front dims the clashing elements, so it is nearly clear; at 92 the building is no longer readable.
        internal const int GhostTransparency = 88, MaxGhost = 100;
        internal const int SolidTransparency = 0, MaxItems = 90;
        /// <summary>More elements than this are not faded one by one (see <see cref="Solidify"/>): it would take too long.</summary>
        private const int MaxFaded = 8000, MaxColors = 100;
        private static readonly byte[] Red = { 225, 35, 60 }, Green = { 40, 200, 70 }, Grey = { 150, 150, 155 };
        /// <summary>Cut line colour of elements with a colour of their own (by priority): how they are known again.</summary>
        private static readonly byte[] Mark = { 17, 23, 91 };

        private sealed class State
        {
            internal string Name;
            internal View3D View;
            internal ElementId TypeId;
            internal ElementId Solid;
            internal readonly List<ElementId> First = new List<ElementId>();
            internal readonly List<ElementId> Second = new List<ElementId>();
            internal int Ghost, Items, Missing;
            /// <summary>Other colours than red and green, by element.</summary>
            internal readonly Dictionary<long, Color> Own = new Dictionary<long, Color>();
            internal double[] Box; // feet, internal coordinates, with margin
        }

        public override string Name { get { return "show_clash_view"; } }
        public override string ActionTitle { get { return "Show clash"; } }

        public override string Description
        {
            get
            {
                return "Shows a clash clearly: opens ONE reused 3D view ('" + ViewName + "'; in a workshared model with the user's name behind it) with a dark background, item1 in red, item2 in green, "
                     + "everything else faded grey, and a section box around the clash. The first call creates the view, later calls change it; the user's own views stay as they are. "
                     + "item1 / item2: up to " + MaxElements + " ids each, at least one of them. min_mm / max_mm (optional): the box around the clash points as [x, y, z] in mm in shared coordinates, "
                     + "as Navisworks reports them; without it the box is where the elements meet. whole_box: true cuts around all listed elements instead, for many clashes at once. Elements of linked models cannot be coloured; they stay grey. "
                     + "Inside 'batch' the view is prepared but not opened. Example: {\"item1\":[12345],\"item2\":[12346],\"dry_run\":false}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "item1", Schema.IdList("Elements shown in red.", MaxElements) },
                { "item2", Schema.IdList("Elements shown in green.", MaxElements) },
                { "min_mm", PointSchema("Lowest corner of the box around the clash points, shared coordinates.") },
                { "max_mm", PointSchema("Highest corner of the box around the clash points, shared coordinates.") },
                { "items", new Dictionary<string, object> { { "type", "integer" }, { "minimum", SolidTransparency }, { "maximum", MaxItems }, { "description", "How see-through the clashing elements are, in percent (default 0: solid)." } } },
                { "surroundings", new Dictionary<string, object> { { "type", "integer" }, { "minimum", 2 }, { "maximum", MaxGhost }, { "description", "How clear everything around the clash is, in percent (default " + GhostTransparency + "; 100 hides it)." } } },
                { "around_mm", Schema.Int("How far the section box reaches around the clash, in mm.", MinAround, MaxAround, AroundMm) },
                { "colors", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "maxItems", MaxColors }, { "description", "Other colours than red and green, for example by priority. Only elements that are also in item1 or item2; the first entry wins." },
                        { "items", Schema.Object(new Dictionary<string, object> { { "color", Schema.Str("#RRGGBB") }, { "elements", Schema.IdList("Elements in this colour.", MaxElements) } }, new List<object> { "color", "elements" }) }
                    }
                },
                { "whole_box", Schema.Bool("true: the section box goes around all listed elements (several clashes), not only where item1 and item2 meet.", false) }
            };
        }

        private static Dictionary<string, object> PointSchema(string description)
        {
            return new Dictionary<string, object>
            {
                { "type", "array" }, { "minItems", 3 }, { "maxItems", 3 }, { "items", new Dictionary<string, object> { { "type", "number" } } }, { "description", description }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "item1", "item2", "min_mm", "max_mm", "whole_box", "surroundings", "items", "around_mm", "colors" });
            if (doc.IsFamilyDocument) { throw new RpcException(ErrorCodes.ToolFailed, "This works in projects, not in the family editor."); }

            var state = new State { Ghost = Number(args, "surroundings", GhostTransparency, 2, MaxGhost), Items = Number(args, "items", SolidTransparency, SolidTransparency, MaxItems) };
            var plan = new Plan { State = state };
            List<double[]> points = ClashElements.Points(doc, Point(args, "min_mm"), Point(args, "max_mm"));
            List<double[]> first = Collect(doc, args, "item1", state.First, plan, points), second = Collect(doc, args, "item2", state.Second, plan, points);
            if (state.First.Count + state.Second.Count == 0)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "None of the clashing elements exist in the active document.");
            }

            // Found by type and place, both sides can give the same elements: then the first is item 1, the others item 2.
            if (state.First.Count > 1 && new HashSet<long>(state.First.Select(Ids.Of)).SetEquals(state.Second.Select(Ids.Of)))
            {
                state.Second.RemoveAll(id => id == state.First[0]);
                state.First.RemoveRange(1, state.First.Count - 1);
            }

            ReadColors(doc, args, state, points);

            double[] box = ClashBox.Choose(points, first, second, Feet(NearMm), Arg.Flag(args, "whole_box", false));
            if (box == null) { throw new RpcException(ErrorCodes.ToolFailed, "These elements have no 3D geometry, so there is nothing to show."); }
            int around = Number(args, "around_mm", AroundMm, MinAround, MaxAround);
            state.Box = ClashBox.Grow(box, Feet(around), Feet(around * UpShare));

            state.Name = doc.IsWorkshared ? CleanName(ViewName + " - " + app.Application.Username) : ViewName;
            state.View = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, state.Name, StringComparison.OrdinalIgnoreCase));
            if (state.View == null)
            {
                state.TypeId = CreateHelp.PickViewType(doc, new Dictionary<string, object>(), "view_family_type_id", ViewFamily.ThreeDimensional,
                    new[] { ViewFamily.ThreeDimensional }, "a 3D view").Id;
            }
            state.Solid = SolidFill(doc);
            plan.Items.Add(new PlanItem
            {
                UniqueId = state.View == null ? null : state.View.UniqueId, ElementId = state.View == null ? 0 : Ids.Of(state.View.Id),
                Label = "3D view " + state.Name, Before = state.View == null ? "does not exist" : "another clash", After = "this clash"
            });
            return plan;
        }

        private static List<double[]> Collect(Document doc, Dictionary<string, object> args, string key, List<ElementId> into, Plan plan, List<double[]> points)
        {
            var boxes = new List<double[]>();
            object value = Arg.Get(args, key);
            if (value == null) { return boxes; }
            int missing;
            foreach (Element e in ClashElements.Find(doc, IdRef.ParseList(value, MaxElements), points, out missing))
            {
                into.Add(e.Id);
                BoundingBoxXYZ b = e.get_BoundingBox(null);
                if (b != null) { boxes.Add(new[] { b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z }); }
            }
            ((State)plan.State).Missing += missing;
            if (missing > 0) { plan.Warnings.Add(missing + " element(s) of " + key + " are not in this model."); }
            return boxes;
        }

        private static void ReadColors(Document doc, Dictionary<string, object> args, State state, List<double[]> points)
        {
            object value = Arg.Get(args, "colors");
            if (value == null) { return; }
            var list = value as List<object>;
            if (list == null || list.Count > MaxColors) { throw new RpcException(ErrorCodes.InvalidParams, "'colors' must be a list of at most " + MaxColors + " colours."); }
            var clashing = new HashSet<long>(state.First.Concat(state.Second).Select(Ids.Of));
            foreach (object entry in list)
            {
                var one = entry as Dictionary<string, object>;
                object hex = null, ids = null;
                if (one == null || !one.TryGetValue("color", out hex) || !PriorityColors.IsColor(hex as string) || !one.TryGetValue("elements", out ids))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Each entry of 'colors' needs 'color' (#RRGGBB) and 'elements'.");
                }
                int v = Convert.ToInt32(((string)hex).Substring(1), 16), missing;
                var color = new Color((byte)(v >> 16 & 255), (byte)(v >> 8 & 255), (byte)(v & 255));
                foreach (Element e in ClashElements.Find(doc, IdRef.ParseList(ids, MaxElements), points, out missing))
                {
                    long id = Ids.Of(e.Id);
                    if (clashing.Contains(id) && !state.Own.ContainsKey(id)) { state.Own[id] = color; }
                }
            }
        }

        private static int Number(Dictionary<string, object> args, string key, int normal, int min, int max)
        {
            object v = Arg.Get(args, key);
            if (v == null) { return normal; }
            if (!(v is long) || (long)v < min || (long)v > max) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' must be a whole number from " + min + " to " + max + "."); }
            return (int)(long)v;
        }

        /// <summary>Coloured by this tool for an earlier clash.</summary>
        private static bool IsOurs(OverrideGraphicSettings o)
        {
            Color c = o.SurfaceForegroundPatternColor, cut = o.CutLineColor;
            if (cut != null && cut.IsValid && Is(cut, Mark)) { return true; }
            return c != null && c.IsValid && (Is(c, Red) || Is(c, Green) || Is(c, Grey));
        }

        private static bool Is(Color c, byte[] rgb) { return c.Red == rgb[0] && c.Green == rgb[1] && c.Blue == rgb[2]; }

        private static double[] Point(Dictionary<string, object> args, string key)
        {
            object value = Arg.Get(args, key);
            if (value == null) { return null; }
            var list = value as List<object>;
            if (list == null || list.Count != 3 || list.Any(v => !(v is long) && !(v is double)))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' must be three numbers [x, y, z] in mm.");
            }
            return list.Select(v => Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        }

        internal static double Feet(double mm) { return UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters); }

        private static string CleanName(string name)
        {
            foreach (char c in "\\:{}[]|;<>?`~") { name = name.Replace(c, '_'); }
            return name;
        }

        private static ElementId SolidFill(Document doc)
        {
            FillPatternElement fill = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f =>
            {
                FillPattern p = f.GetFillPattern();
                return p != null && p.IsSolidFill && p.Target == FillPatternTarget.Drafting;
            });
            return fill == null ? null : fill.Id;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            bool created = s.View == null;
            View3D view = s.View;
            if (created)
            {
                view = View3D.CreateIsometric(doc, s.TypeId);
                view.Name = s.Name;
            }
            if (Ids.IsSet(view.ViewTemplateId)) { view.ViewTemplateId = ElementId.InvalidElementId; } // a template would lock the colours

            // The colours of the last clash: those elements are inside the box that is still set.
            if (!created)
            {
                foreach (ElementId id in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().ToElementIds())
                {
                    if (IsOurs(view.GetElementOverrides(id))) { view.SetElementOverrides(id, new OverrideGraphicSettings()); }
                }
            }

            view.SetSectionBox(new BoundingBoxXYZ { Min = new XYZ(s.Box[0], s.Box[1], s.Box[2]), Max = new XYZ(s.Box[3], s.Box[4], s.Box[5]) });
            view.IsSectionBoxActive = true;
            if (created) { Dress(doc, view, s.Solid, s.Ghost); }
            else { Fade(doc, view, s.Solid, s.Ghost, null); }

            bool solid = s.Items == SolidTransparency && Solidify(doc, view, s);
            int items = solid ? 0 : Math.Max(1, s.Items);
            OverrideGraphicSettings red = Paint(s.Solid, new Color(Red[0], Red[1], Red[2]), new Color(120, 10, 25), items);
            OverrideGraphicSettings green = Paint(s.Solid, new Color(Green[0], Green[1], Green[2]), new Color(10, 95, 30), items);
            foreach (ElementId id in s.Second) { view.SetElementOverrides(id, Own(s, id, items) ?? green); }
            foreach (ElementId id in s.First) { view.SetElementOverrides(id, Own(s, id, items) ?? red); }
            Reinforcement(doc, view, s.First.Concat(s.Second));

            return new Dictionary<string, object>
            {
                { "viewId", Ids.Of(view.Id) }, { "view", view.Name }, { "created", created }, { "red", s.First.Count }, { "green", s.Second.Count }, { "solid", solid }, { "missing", s.Missing }
            };
        }

        /// <summary>
        /// Makes really solid elements possible. Revit draws even 1 % transparency as clearly see-through, and 0 on an
        /// element means "as its category". So the categories of the clashing elements are not faded here; their other
        /// elements in the view are, one by one. False when there are too many.
        /// </summary>
        private static bool Solidify(Document doc, View3D view, State s)
        {
            var clashing = new HashSet<long>(s.First.Concat(s.Second).Select(Ids.Of));
            var categories = new HashSet<long>(s.First.Concat(s.Second).Select(doc.GetElement).Where(e => e != null && e.Category != null).Select(e => Ids.Of(e.Category.Id)));
            doc.Regenerate(); // the new box decides what is in the view
            // A linked model follows the categories of this view, so it is faded as a whole.
            List<ElementId> rest = new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType()
                .Where(e => e.Category != null && !clashing.Contains(Ids.Of(e.Id)) && (e is RevitLinkInstance || categories.Contains(Ids.Of(e.Category.Id))))
                .Select(e => e.Id).ToList();
            if (rest.Count > MaxFaded) { return false; }
            OverrideGraphicSettings ghost = Ghost(s.Solid, s.Ghost);
            foreach (ElementId id in rest) { view.SetElementOverrides(id, ghost); }
            Fade(doc, view, s.Solid, s.Ghost, categories);
            return true;
        }

        /// <summary>The bars inside a wall or a slab cover the clash: shown only when one of the two elements is reinforcement.</summary>
        private static void Reinforcement(Document doc, View3D view, IEnumerable<ElementId> clashing)
        {
            var bars = new HashSet<long>(new[]
            {
                BuiltInCategory.OST_Rebar, BuiltInCategory.OST_FabricReinforcement, BuiltInCategory.OST_FabricAreas, BuiltInCategory.OST_AreaRein,
                BuiltInCategory.OST_PathRein, BuiltInCategory.OST_Coupler
            }.Select(c => (long)c));
            bool wanted = clashing.Select(doc.GetElement).Any(e => e != null && e.Category != null && bars.Contains(Ids.Of(e.Category.Id)));
            foreach (long bar in bars)
            {
                ElementId id = ElementResolver.MakeId(bar);
                if (view.CanCategoryBeHidden(id)) { view.SetCategoryHidden(id, !wanted); }
            }
        }

        /// <summary>The look of the view: set once, so what the user changes later stays.</summary>
        private static void Dress(Document doc, View3D view, ElementId solid, int ghost)
        {
            view.DetailLevel = ViewDetailLevel.Fine;
            view.DisplayStyle = DisplayStyle.Shading;
            view.AreAnnotationCategoriesHidden = true;
            view.AreAnalyticalModelCategoriesHidden = true;
            var dark = new Color(24, 24, 28);
            view.SetBackground(ViewDisplayBackground.CreateGradient(dark, dark, dark));
            Fade(doc, view, solid, ghost, null);
        }

        /// <summary>Everything nearly clear, and without lines, cameras and drawings, which would stay bright.</summary>
        /// <param name="clear">Categories that are not faded; null for none.</param>
        private static void Fade(Document doc, View3D view, ElementId solid, int transparency, HashSet<long> clear)
        {
            view.AreImportCategoriesHidden = true;
            foreach (BuiltInCategory line in new[] { BuiltInCategory.OST_Lines, BuiltInCategory.OST_Cameras })
            {
                var id = new ElementId(line);
                if (view.CanCategoryBeHidden(id)) { view.SetCategoryHidden(id, true); }
            }
            OverrideGraphicSettings ghost = Ghost(solid, transparency);
            foreach (Category c in doc.Settings.Categories)
            {
                if (c.CategoryType != CategoryType.Model || !view.IsCategoryOverridable(c.Id)) { continue; }
                bool plain = clear != null && clear.Contains(Ids.Of(c.Id));
                // Only what differs: setting them all takes time, and what the user changed otherwise stays.
                if (view.GetCategoryOverrides(c.Id).Transparency == (plain ? 0 : transparency)) { continue; }
                try { view.SetCategoryOverrides(c.Id, plain ? new OverrideGraphicSettings() : ghost); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { } // a few categories say yes and then refuse
            }
        }

        private static OverrideGraphicSettings Own(State s, ElementId id, int items)
        {
            Color c;
            if (!s.Own.TryGetValue(Ids.Of(id), out c)) { return null; }
            OverrideGraphicSettings o = Paint(s.Solid, c, new Color((byte)(c.Red / 2), (byte)(c.Green / 2), (byte)(c.Blue / 2)), items);
            o.SetCutLineColor(new Color(Mark[0], Mark[1], Mark[2]));
            return o;
        }

        private static OverrideGraphicSettings Ghost(ElementId solid, int transparency)
        {
            OverrideGraphicSettings ghost = Paint(solid, new Color(Grey[0], Grey[1], Grey[2]), new Color(95, 95, 100), transparency);
            ghost.SetProjectionLineWeight(1);
            ghost.SetCutLineWeight(1);
            return ghost;
        }

        private static OverrideGraphicSettings Paint(ElementId solid, Color fill, Color line, int transparency)
        {
            var o = new OverrideGraphicSettings();
            if (solid != null)
            {
                o.SetSurfaceForegroundPatternId(solid);
                o.SetCutForegroundPatternId(solid);
            }
            o.SetSurfaceForegroundPatternColor(fill);
            o.SetCutForegroundPatternColor(fill);
            o.SetProjectionLineColor(line);
            o.SetCutLineColor(line);
            o.SetSurfaceTransparency(transparency);
            return o;
        }

        // ------------------------------------------------------------------ open it

        public override object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            object reply = base.Run(app, arguments);
            var result = reply as Dictionary<string, object>;
            object done, detail;
            if (result == null || !result.TryGetValue("applied", out done) || !true.Equals(done) || !result.TryGetValue("result", out detail)) { return reply; }
            string problem = Open(app.ActiveUIDocument, ElementResolver.MakeId((long)((Dictionary<string, object>)detail)["viewId"]));
            result["opened"] = problem == null;
            if (problem != null) { result["openProblem"] = problem; }
            return reply;
        }

        /// <summary>Brings the view to the front, without a selection (its blue would hide the colours). Changes nothing in the model.</summary>
        private static string Open(UIDocument uidoc, ElementId viewId)
        {
            try
            {
                var view = (Autodesk.Revit.DB.View)uidoc.Document.GetElement(viewId);
                uidoc.Selection.SetElementIds(new List<ElementId>());
                uidoc.ActiveView = view;
                foreach (UIView open in uidoc.GetOpenUIViews())
                {
                    if (Ids.Of(open.ViewId) == Ids.Of(viewId)) { open.ZoomToFit(); }
                }
                return null;
            }
            catch (Exception ex)
            {
                Logger.Error(Host.LastRoute, "Opening the clash view: " + ex);
                return ex.Message;
            }
        }
    }
}
