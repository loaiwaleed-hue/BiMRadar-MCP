# N3 decisions: the Clashes panel inside Navisworks

A docked panel for coordinators: clash results as a short list of problems. No AI, no server, no export of geometry: Navisworks draws the 3D.

## Where it lives
- `DockPanePlugin` in the **main** plugin (`src/BIMRadar.Mcp.Navisworks/Viewer/`), so it also loads in Simulate, where it shows "Clash results need Navisworks Manage." No Clash type is referenced there: the panel gets the `IClashStore` adapter from the clash DLL through `ClashLoader`, as the tools do. No new file in the bundle except two icons.
- **WinForms, not WPF.** WPF would need an `ElementHost`, its known keyboard-focus trouble inside a host window, and a second UI framework that cannot even be type-checked here. The cards are one hand-drawn control (`CardList`), which also gives virtualisation for free: only visible rows are drawn.
- All logic without a screen is in `Pure/Panel*.cs` and unit-tested: reading, grouping, priority, list state, row positions, writes.

## Cards
- One card per (level, main run or element, the other side's category). Only open clashes (not Resolved, not Approved) count; a card with none disappears.
- The **main** side is: the one with a `System Name` (category `Element` or `Element Properties`); else the service (ducts, pipes, trays, conduits, their fittings, equipment); else the one that is not structure; else the one that is in more open clashes.
- A run is the system name plus its source file; without a system name, the element (as for `group_by_element`).
- Titles: "<run or element> through <category>" for a service meeting structure, walls, floors, roofs or ceilings, else "against". Missing data is said plainly ("Unnamed item", "second item not reported"), and a level is shown only when the file has one. A card about a single element shows its Revit id, to tell equal names apart.

## Priority (one place: `PriorityRules`)
| Priority | Rule, first that matches |
|---|---|
| High | deepest overlap 100 mm or more |
| High | a structural category is involved and overlap 25 mm or more |
| Medium | a structural category is involved and the items overlap at all |
| Medium | overlap 25 mm or more |
| Medium | 10 or more different element pairs |
| Low | everything else (also clearance results with no overlap, and unknown depth) |

Structural categories are the English Revit names Structural Framing, Columns, Foundations, Connections, Trusses, Stiffeners, Rebar. Floors and walls are not counted (the file does not say whether they are structural). Localised exports will not match. The tooltip gives the reason. "N need attention" counts High.

## 3D view
- Opening a card: every root item grey and 85 % see-through, the group's item 2 elements green, item 1 elements red (the clash test's sides, as in Clash Detective, whichever side names the card), all as **temporary** overrides.
- "Show all", Esc, closing the card or the pane, a changed document and Run again call `ResetAllTemporaryMaterials`, and only when the panel had painted something. **This also clears temporary colours set by the user or another tool**: they cannot be read back. Permanent overrides are never touched.
- Zoom: there is no verified direct call, so the panel selects the items, asks the view to focus on the selection and puts the user's selection back.

## Actions
Status, Assign, Comment reuse the tool write ops through the same runner: settings switches, one Navisworks undo step (also above 500 results, as several steps of one call), audit log. They apply to the open clashes of the card. More than 50 asks first. Run again uses `run_clash_test`'s op, which confirms. Undo of clash changes is still not verified.

## Speed
Results are read on the main thread in 50 ms slices on a WinForms timer, with "N of M" and Cancel. Listing the result objects (before the first slice) and a test run are not sliced. After a write the cards are rebuilt from memory, not re-read.

## Not done
- **Show in Revit** is left out. The plugin cannot call the MCP server, and doing it here would mean a second pipe client that finds Revit sessions, matches documents and repeats `clash_to_revit`'s rules inside Navisworks. Follow-up: move those rules into `Shared` first. Until then use `clash_to_revit` from the AI client.
- The panel does not notice results changed elsewhere (Clash Detective, the AI tools): press Refresh.
- No screen-reader support for the hand-drawn cards; Status, Assign and Comment need the mouse.
