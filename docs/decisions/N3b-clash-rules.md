# N3b decisions: clash priorities come from the project

## Owner's decision
There are no fixed priority rules. Priorities come from the project's BEP or are set when a clash test is run. The built-in thresholds and structural category list are removed, with no default and no fallback.

## Without rules
No badges, no "need attention", no folded section. "N groups", largest number of clashes first, one line "No priority rules set for this project" and a Rules button.

The service / wall-floor-roof-ceiling category lists that decide which side **names** a card stay: they never rank anything.

## The file
`bimradar-clash-rules.json`, format `version` 1:

```
{ "version": 1,
  "priorities": [ { "name": "...", "color": "#RRGGBB", "needs_attention": true } ],   // order = rank
  "rules": [ { "test": "name, * allowed"  |  "side_a": { "categories": [...], "set": "..." }, "side_b": {...},
               "min_overlap_mm": 0, "level": "...", "priority": "...", "tolerance_mm": 0, "responsible": "...", "source": "..." } ],
  "tests": [ { "test": "name", "priority": "...", "responsible": "..." } ] }
```

- Unknown keys, a priority that is not listed, or any other mistake make the whole file count as **no rules**, with the reason shown. It is never overwritten in that state. Ignoring a misspelt condition would silently widen a rule.
- **Lookup order** (first existing file): next to the open model (not when that folder is under `%TEMP%` or `Documents\BIMRadar\Exports`, where every export gets a new dated folder); `<team folder>\clash-rules\<project>\`; `Documents\BIMRadar\ClashRules\<project>\`. When none exists, a save creates it in the first of these that can be written. `<project>` is the model's file name without extension, so two projects with the same file name share a team / personal file. The team folder is the existing `teamRoutinesFolder` setting.
- Writes: temporary file then replace, previous version kept as `.bak`; refused when the file changed since it was read. Navisworks Undo does not cover it.

## Matching
- First rule wins, per clash. A card takes the most important priority among its clashes; the tooltip names the rule and source and says when only some clashes have one.
- Sides match in either order. A side left out means anything. `*` is the only wildcard; matching ignores case.
- `set` matches when the clashing item, or any item above it, is in a search or selection set of that name or path.
- `min_overlap_mm` is inclusive; a clash of unknown depth never meets it.
- A per-test entry wins over the matrix, field by field (priority, responsible). It is stored under the test's **name**: renaming the test loses the link.
- Cards no rule matches stand under "No rule", always visible. "No rule" appears only when the matrix has rules or this test has a priority.

## Test tools
- `priority` / `responsible`: `""` clears. A new label is appended to the priorities (least important) and the preview says so; this lets the first test of a project define one without a rules file.
- Omitted `tolerance_mm`: the first rule with a tolerance that fits the **test**: by name, or by sides where the categories are known from search conditions or the set is one the rule names. Level rules are skipped; a minimum overlap does not matter. No fit: 0 as before for new tests, unchanged on update. `update_clash_test` does this only when it changes the test itself. `run_clash_test` never changes a tolerance.
- `get_clash_rules` / `save_clash_rules` are in the main plugin, so they work in Simulate. `save_clash_rules` replaces the lists it is given; its description forbids inventing values.
- Saving in the Rules window is a person's action: no permission switch, but it is written to the audit log.
