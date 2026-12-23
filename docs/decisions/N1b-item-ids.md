# N1b decision: ids of Navisworks items (#43)

## Format
- `InstanceGuid` in "D" form (`8-4-4-4-12`), when it is not the empty GUID.
- Otherwise a path id `path:<model index>/<child index>/...`, all indexes from 0. `path:1` is the root item of the second model; `path:0/2/5` is child 5 of child 2 of the first model's root.
- Every listed item also carries `pathId` (when its position can be found), even when `id` is a GUID.

## Resolving (`Pure/ItemTree.cs`, `ItemLocator`)
1. A path id is followed index by index.
2. A GUID is first looked up in a cache of GUID to path, filled from every item returned to the AI. A hit counts only if the item at that path still has that GUID.
3. Otherwise the tree is walked in pre-order, once for all missing GUIDs of the call, limited to 500 000 items and 20 s (the request times out at 30 s and the main thread cannot be interrupted).
4. An id that is not found is an error. `select_items` resolves every id before touching the selection.

## Why not other options
- Path ids only: they break whenever a model is appended, removed or refreshed. A GUID survives that.
- The API's own GUID lookup: it would add members we cannot verify without Navisworks. Revisit if the walk proves too slow.
- Revit ElementId as the item id: not unique across appended files and absent for other formats. It is reported as a property (`revit`), not used as the id.

## Limits
- **A GUID is not guaranteed to be unique** (the same file appended twice, or copied objects). The id then resolves to the last listed item with that GUID, or else the first in tree order. Use `pathId` when that matters.
- Path ids are only valid until the set or content of loaded models changes; an old path can point at a different item without any error. Check `name` / `class`.
- Items without a GUID need their position found by comparing siblings with `Equals`; this assumes `ModelItem.Equals` compares the underlying item, not the .NET wrapper (to verify). If it does not, those items get a null id and no `pathId`.

## Revit ids (`Pure/Properties.cs`, `RevitIds`)
Category and property display names, ignoring case and surrounding spaces; first rule with a well-formed value wins.
- `elementId` (positive whole number): `Element ID`/`Value`, `Element ID`/`Id`, `Element`/`Id`, `Revit`/`Id`.
- `uniqueId` (GUID + `-` + 8 hex): `UniqueId` in `Element Properties`, then `Element`, `Revit`, `Element ID` (never another category: see live-fixes-1.md).
- When the item has neither, its ancestors are checked, nearest first, stopping at the first that has one (`foundOnAncestorId`).

These names are what Revit-sourced files are expected to use; localised Navisworks or other export settings may differ (to verify).

## search_items
The host `Search` is used only to find items that **have** the property (`SearchCondition.HasPropertyByDisplayName`, names exact); `equals` / `contains` are then applied in our code to the same display strings `get_item_properties` shows, ignoring case (numbers also compare numerically). This avoids building `VariantData` values whose type has to match the stored one. If the host search throws, the tree is scanned instead (`method: "scan"`). `total` is exact when `complete` is true; after 500 000 candidates or 20 s it is a lower bound. The host `FindAll` call itself is not bounded by us.
