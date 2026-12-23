# N3 checklist: the Clashes panel (Navisworks Manage 2024 first)

Use a **copy** of a model with at least one clash test with results.

## Loading
- [ ] The plugin still loads; Start, Stop, Status and the AI tools work as before.
- [ ] BIMRadar tab has a large **Clashes** button with an icon. It shows and hides the panel.
- [ ] Closing the panel with its X, then pressing the button, brings it back.

## Reading
- [ ] Tests are listed; the line "N groups, M need attention" and the clash count match Clash Detective.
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
- [ ] Tooltip on a card gives the priority reason; "Show N lower priority groups" opens and closes.
