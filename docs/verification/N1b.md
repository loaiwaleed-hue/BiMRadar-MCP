# N1b verification: Navisworks read tools (#43)

**This ticket covers READS (`list_models`, `get_selection_tree`, `get_item_properties`, `search_items`, `get_current_selection`) and one change of the UI selection (`select_items`). It writes nothing to the model. Nothing has been run in Navisworks.**

Proven by unit tests on a fake model (`NavisReadTests.cs`): id format, resolving and caching, paging and bounds, search filtering (both routes), Revit id rules, selection handling.
Type-checked locally: the plugin sources against the stubs, on net8.0 with a temporary WinForms stand-in outside the repository. The net48 build and re-targeting run only in CI.
Not proven: that any API member below exists with this signature or behaves as described. The stubs compile whatever we declare. Live checks: `docs/testing/N1b-checklist.md`.

## Members added to the stubs
No web check was made for this ticket: **every row is from general knowledge of the Navisworks .NET API and is to verify.** Confidence says how sure we are of the exact signature. All are in `Autodesk.Navisworks.Api` unless a namespace is given.

| Member | Confidence | If wrong |
|---|---|---|
| `Model.RootItem : ModelItem` | high | tree, search scan, ids fail |
| `ModelItem.DisplayName : string`, `ClassDisplayName : string`, `InstanceGuid : System.Guid` | high | all listings fail |
| `ModelItem.Parent : ModelItem` (null for a root) | medium-high | path ids of picked / found items |
| `ModelItem.Children : ModelItemEnumerableCollection` (enumerable) | high | tree |
| `ModelItem.PropertyCategories : PropertyCategoryCollection` (enumerable) | high | properties, search |
| `PropertyCategory.DisplayName`, `.Properties : DataPropertyCollection` (enumerable) | high | properties, search |
| `DataProperty.DisplayName`, `.Value : VariantData` | high | properties, search |
| `VariantData.IsDisplayString` / `ToDisplayString()`, `IsBoolean` / `ToBoolean()`, `IsInt32` / `ToInt32()`, `IsDouble` / `ToDouble()`, `IsNamedConstant` / `ToNamedConstant()`, `IsDateTime` / `ToDateTime()` | high | **any one missing breaks all property reading** (one method) |
| `VariantData.IsIdentifierString` / `ToIdentifierString()`, `IsNone`, `IsDoubleLength` / `ToDoubleLength()`, `IsDoubleArea` / `ToDoubleArea()`, `IsDoubleVolume` / `ToDoubleVolume()`, `IsDoubleAngle` / `ToDoubleAngle()` | medium-high | same |
| `NamedConstant.DisplayName : string` | high | same |
| `new Search()`, `Search.Selection : Selection`, `Selection.SelectAll()` | high | search falls back to scan |
| `Search.Locations : SearchLocations` (get/set); member name `DescendantsAndSelf`, parsed at run time so no number is compiled in | high | scan fallback |
| `Search.SearchConditions : SearchConditionCollection`, `.Add(SearchCondition)` | medium (if `Add` is inherited from a generic base it will not bind) | scan fallback |
| `SearchCondition.HasPropertyByDisplayName(string, string)` (static) | high | scan fallback |
| `Search.FindAll(Document, bool) : ModelItemCollection` | high | scan fallback |
| `ModelItemCollection` public constructor, `Count : int`, `Add(ModelItem)`, implements `IEnumerable<ModelItem>` | high | selection tools |
| `Document.CurrentSelection : DocumentParts.DocumentCurrentSelection` | high | selection tools |
| `DocumentCurrentSelection.SelectedItems : ModelItemCollection`, `Clear()` | high | selection tools |
| `DocumentCurrentSelection.CopyFrom(IEnumerable<ModelItem>)` | **medium-low** (the parameter type is the doubt) | `select_items` with ids fails with `MissingMethodException` |

## Behaviour assumed (to verify)
- `ModelItem.Equals` compares the underlying item, not the wrapper object. Path ids of guid-less items depend on it.
- The order of `Children` is stable while the document is unchanged.
- `HasPropertyByDisplayName` with all items selected returns every item having the property, including descendants of matches.
- `InstanceGuid` is stable across reopening and refresh for Revit-sourced files.
- Which category and property names Revit-sourced files use for ElementId and UniqueId (`docs/decisions/N1b-item-ids.md`). UniqueId may not be exported at all.
- Lengths, areas, volumes and angles are reported as the raw numbers Navisworks holds (expected: document units; angle unit unknown).
- Walking large models through .NET is fast enough for the 20 s budget.

## Confirmed live in 2024
Navisworks Manage 2024 (API 21.0.0.0), first live run: **confirmed live in 2024**: selection tree, `Search` (search_items), item properties. **Not confirmed**: selection from code (`select_items`). This covers 2024 only.
