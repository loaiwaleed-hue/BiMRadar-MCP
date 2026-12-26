# N3d decisions: the Overview page of the Clashes panel

The whole project at a glance, in the panel that already exists. No new window or ribbon button.

## Pages
- A switch at the top: **Overview | Test cards**. A newly opened document starts on the Overview when it has more than one test, else on the cards; the choice then stays. No tests, no document or Simulate: the empty state as before, without the switch.

## Counting
- **Open = New + Active; Closed = Reviewed + Approved + Resolved.** One place: `ClashSplit` in `Pure/Overview.cs`. To move Reviewed to open, remove it there. A status nobody knows counts as open.
- The cards are unchanged: they still show everything not Approved or Resolved, so **Reviewed clashes are on cards but count as closed**. The line above the cards now says "not approved or resolved" instead of "open".
- "Outstanding" is the same as Open. The tick changes the matrix, hides tests with nothing outstanding (not tests that were not run or are out of date) and applies to the priority chips. The totals strip always shows all three.
- Only counts are kept: per test, per (model, model, priority). No clash objects.

## Priorities
- Only from the project's rules file, per clash, by the same matching as the cards (a test entry wins). Shown only when priorities exist **and** a rule or test entry can give one. Unmatched clashes are a "No priority" line, so the lines add up to the total.
- Test badge: what was set on the test, else the most important priority among its outstanding clashes.
- A chip keeps the tests that **contain** clashes of that priority.
- Item properties are read only when a rule needs them (categories, level). A search set that cannot be run: counts are shown, priorities are not, and the reason is said.

## Matrix and filters
- One cell per unordered pair, mirrored; a clash within one discipline counts once. Light to dark navy, darker = more (square-root scale); "–" for none. Numbers are cut, not rounded up (4,999 is "4.9k"); the tooltip has the exact number.
- Headings stay, cells scroll; cells are never narrower than 44 px.
- A clicked cell or heading filters the test list (which then shows the numbers of that selection) and the cards of a test opened from it. **Clear** removes every filter. Pressing "Test cards" at the top shows all cards.

## Disciplines
- A model's discipline is that of the loaded model whose top item is above the clashing item. Items are walked up once and remembered.
- Not set: the file name, without the whole parts shared by all loaded files, shortened; full name in the tooltip. Nothing is guessed and no suggestions are offered. Two unassigned files never share a column. A side with no item or no model is "Unknown".
- **A file of its own, `bimradar-disciplines.json`**, not a new key in the rules file: released versions refuse unknown keys in `bimradar-clash-rules.json` and would then apply no rules. Same places, lookup, atomic write, `.bak`, "changed meanwhile" and "damaged is never overwritten". The lookup code moved to `Pure/ProjectFile.cs` and is shared.
- Models are keyed by file name without extension, ignoring case. A re-issued file with a new name has to be set again.

## Speed and caching
- 50 ms slices on a timer, listing included, with progress, Cancel, and tables filling in test by test. After Cancel the page says that only a part is counted.
- Kept until Refresh or a document change; also read again after a change made from the panel (status, assign, comment, run) or a save of the rules, because the counts or priorities would be wrong.

## Not done
- Changes made in Clash Detective or by the AI tools are not noticed: press Refresh.
- Disciplines saved by a colleague are read at the next full read.
- The test list has no keyboard navigation.

## Published NWD files

A published NWD can be one loaded model that holds the others. The Overview then uses the files inside it: children with the same class as the loaded file and a name with a file extension, up to 8 levels down. The class is compared, not spelled out, because its name follows the Navisworks language. An item placed directly in the container shows as "Unknown". That an NWD keeps these file items is to be verified live.
