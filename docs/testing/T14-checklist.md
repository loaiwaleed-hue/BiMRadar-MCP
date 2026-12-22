# T14 live checklist: Settings and export_schedule (needs Revit)

Do on Revit 2022, 2025 and 2027 where you can.

## Ribbon
- [ ] Add-in route: MCP panel shows Start, Stop, then Status above Settings (small, with icons), then Routines. Status still works.
- [ ] pyRevit route alone: Start, Stop, Status, Settings in this order; Settings opens the same window.
- [ ] Both installed: only one Settings button shows (also after pyRevit Reload).

## Settings window
- [ ] Fresh install: all four switches show on. Turn one off by hand in settings.json: the window shows it off.
- [ ] Switches look right (blue on, grey off) and toggle with mouse and Space; Cancel changes nothing.
- [ ] Turn "Allow changes to the model" off, Save: the next Claude write is refused with "turn on Allow changes to the model in BIMRadar → MCP Settings". Turn it on: works, no restart.
- [ ] Same for delete, run code and overwriting export files.
- [ ] All four off, restart Revit: they are still off.
- [ ] Browse picks a team folder; Save: its routines appear in the Routines dropdown. Clear + Save removes them. A missing folder asks first.
- [ ] A key you added by hand to settings.json survives Save; settings.json.bak exists.
- [ ] Break the JSON by hand: window shows the problem; Save refuses and leaves the file as it is.

## export_schedule
- [ ] dry_run on an open schedule: correct row and column counts.
- [ ] xlsx: opens in Excel with no repair message; header frozen; autofilter works; numbers are numbers; marks such as 007 stay text; same values and order as in Revit.
- [ ] Schedules with: grouped headers, hidden headers, hidden fields, grouping with blank lines and totals, Arabic text, no data rows.
- [ ] csv: comma separated, one heading row, Arabic readable (also when opened in Excel).
- [ ] Same folder and name again: refused; overwrite=true with the switch off: refused; with it on: replaced. File open in Excel: clear error.
- [ ] schedule_id of a non-schedule, and no id with a plan view active: clear errors.
- [ ] A large schedule (some thousands of rows) finishes inside 30 s; note elapsedMs.
