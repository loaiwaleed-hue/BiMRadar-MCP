# N3 checklist: the Clashes panel (Navisworks Manage 2024 first)

Use a **copy** of a model with at least one clash test with results.

## Loading
- [ ] The plugin still loads; Start, Stop, Status and the AI tools work as before.
- [ ] BIMRadar tab has a large **Clashes** button with an icon. It shows and hides the panel.
- [ ] Closing the panel with its X, then pressing the button, brings it back.

## Reading
- [ ] Tests are listed; the clash count matches Clash Detective. Without a rules file the header is "N groups" only.
- [ ] On a large test, Navisworks stays usable while reading; "N of M" counts up; Cancel stops; Refresh reads again. Note the time.
- [ ] Titles make sense; system names appear for ducts and pipes; levels are right.
- [ ] No test: the empty state. No model: "Open a model". Simulate: the one-line message, no errors.

## 3D view
- [ ] Open a card: zooms to it, item 1 red, item 2 green (same sides as Clash Detective), the rest grey and see-through.
- [ ] Your selection is as before afterwards.
- [ ] Previous / Next and the arrow keys move between cards; Esc and **Show all** restore the normal look.
- [ ] Closing the panel restores it. Auto-hiding the panel does NOT.
- [ ] Opening another file restores it, and the panel reloads.
- [ ] Set your own temporary colour first: note that Show all clears it too (expected). A permanent colour stays.

## Actions (copy of the model)
- [ ] Status: menu, applied to the card's clashes, visible in Clash Detective; Resolved removes the card. Does one Ctrl+Z revert it?
- [ ] Assign and Comment: visible in Clash Detective; existing comments kept. Undo?
- [ ] More than 50 clashes: asks first. With `allowWrites` off: refused with the message.
- [ ] Run again: confirmation, runs, panel reloads.

## Looks
- [ ] Panel 280 px wide: nothing cut off. Windows scaling 125 % and 150 %.
- [ ] Arabic element, system and assignee names read correctly.
- [ ] Tooltip on a card with a priority names the rule and its source.

## Clash rules (N3b)
- [ ] No rules file: no badges, biggest group first, "No priority rules set for this project" with a **Rules** button; its tooltip shows where the file would be.
- [ ] Rules window: add priorities (name, colour, need attention), then a rule by categories, one by search set, one by test name. Edit, Remove, Move up / down, Save; Cancel writes nothing.
- [ ] The file appears next to the NWF, is readable, and a second Save leaves a `.bak`.
- [ ] Panel: badges in the chosen colours, ordered as the priorities; "No rule" section visible; "need attention" only when a priority is marked.
- [ ] A rule by search set matches the clashes of items in that set. A wrong set name is reported under the header.
- [ ] Open an NWC straight from a temporary export folder: the panel shows the team or personal path. Do the same from a read-only folder.
- [ ] Break the file by hand: a clear message, no badges; Save is disabled and nothing overwrites it.
- [ ] AI: `get_clash_rules`; `save_clash_rules` preview then apply (with `allowWrites` off: refused); the open panel updates.
- [ ] AI: `clash_between` without tolerance on a matching rule: the preview says which rule gave it. `run_clash_test` with `priority` and `responsible`: the card shows both.

## Show in Revit (N3c; Navisworks 2024 and Revit, BIMRadar started in Revit, Claude closed)
- [ ] Open a card, press **Show in Revit**: "Looking in Revit…", then "Selected N of M"; Revit comes to the front, the elements are selected and zoomed to. The Navisworks panel stayed usable.
- [ ] Two sides in two Revit windows: both select; the card says to switch to Revit.
- [ ] Revit closed: "Revit is not open". Revit open, BIMRadar stopped: "press Start".
- [ ] Model not open: it is named. Element deleted in Revit: "not found". "N of M" is right.
- [ ] Model only linked in the open one: the card names the link and the host.
- [ ] A dialog open in Revit: busy message after about 10 s; Navisworks does not freeze; close it and press again.
- [ ] Elements in no open view: what Revit asks, and what the panel says meanwhile.
- [ ] Same model in two Revit windows: the menu lists both; the picked one selects.
- [ ] Combined NWD, detached model, local copy (`_username`): the right document is chosen.
- [ ] A card with more than 200 elements: the note appears; time it.
- [ ] Revit minimised: it is restored. Maximised: it stays maximised.
- [ ] Panel 280 px wide and 150 % scaling: button and message are readable.

## Overview (N3d; a model with several tests)
- [ ] Opens on the Overview with more than one test, on the cards with one. No tests, no model, Simulate: as before, no errors.
- [ ] Total, Open (New + Active) and Closed match Clash Detective summed over all tests. Status, Assign or Run again on a card, then back: the numbers are updated.
- [ ] Large project (75,000 clashes, 100+ tests): note the time; Navisworks stays usable; Cancel says only a part is counted; Refresh reads again.
- [ ] Switch to Test cards while reading, then back: it goes on.
- [ ] No disciplines set: the columns are the model files and can be told apart. **Also open the published NWD: is there still one column per file?** Anything under "Unknown"?
- [ ] Disciplines: set several models at once, pick a name already used, clear one, Save; Cancel writes nothing. The file is next to the NWF; a second Save leaves a `.bak`; the rules still work.
- [ ] Matrix: symmetric; a test inside one discipline is on the diagonal once; tooltip gives the exact number; darker = more.
- [ ] Click a cell, then a heading: the list and the cards of a test show only that; **Clear** returns to all.
- [ ] Without priorities: no priority line, badge or chip. With rules: the lines add up to the total; badges and chips make sense; a rule by search set counts like on the cards (note the extra time).
- [ ] A test never run and one out of date say so.
- [ ] Filter box and Outstanding only.
- [ ] Panel 280 px wide, a low panel, and 125 % / 150 % scaling: nothing overlaps; the matrix scrolls.
