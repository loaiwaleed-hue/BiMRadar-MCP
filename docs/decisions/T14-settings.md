# T14 decisions: Settings window, switch names, export_schedule (#38)

## Settings button
- **Add-in route:** Status and Settings are one stack (two small buttons), so the panel does not get wider than before. If either button already exists, the missing one is added on its own.
- **pyRevit route:** a separate `Settings.pushbutton`, not a pyRevit stack. Moving `Status.pushbutton` into a stack folder would leave the old folder behind on upgrade (Setup copies over, it does not clear the extension), giving two Status buttons. A panel `bundle.yaml` fixes the order Start, Stop, Status, Settings.
- When the add-in owns the Revit session, pyRevit's Settings button is hidden like its other duplicates, but only when the add-in really shows its own.
- Both routes open the same window from the same DLL (`SettingsWindow.Open`).
- Like Start, Stop and Status, the button is a plain external command: Revit greys it out when no document is open.

## The window
- Shows the values of a fresh read of `settings.json`. A missing key shows as on. A file that cannot be read shows the switches off (that is how the gates behave) with the reason.
- Save writes the four switches. The team folder is written only when its text changed, so `%USERPROFILE%` and similar stay as typed. Unknown keys and the key order are kept; the write is temp file plus atomic replace, previous version in `settings.json.bak`. A file that is not valid JSON is never overwritten.
- A file that still carries the `_note` of the old generated default gets the current note on Save. Without this, switching all four off could look exactly like the old default, and the start-up upgrade (T11b) would switch everything on again.
- Every save is written to the audit log (`tool: settings`, `source: ribbon`).
- The folder picker and the "folder not found" question are the ones of the Manage window (now static methods of `TeamFolderDialog`).

## Switch names
One class, `Switches` (src/Shared/Permissions.cs), gives the names to the window, the refusal messages and the tool descriptions. The `settings.json` keys are unchanged.

## export_schedule
- Built on the other export tools: same folder rule, `dry_run` true by default, same overwrite rule (flag **and** switch), same audit. The preview reports row and column counts.
- `format` defaults to xlsx. `file_name` is optional.
- `rows` excludes the column headings. The schedule title is not a row; it is the sheet name.
- XLSX holds the cell texts as Revit shows them (`ViewSchedule.GetCellText`, body section). A cell is a number only when it is a plain invariant number (no unit, no thousands separator, no decimal comma, no leading zero, at most 15 digits); "12.50" is stored as the number 12.50 and Excel shows it as 12.5.
- Grouped headings: the header depth comes from the merged cells of the first body row; freeze and autofilter go below the last heading row. When the schedule hides its headings, the field headings are written so the file still has a header row.
- CSV is Revit's own export (comma, double quotes, one heading row, no title). Revit writes into an empty temporary folder and the file is then copied, so Revit can never replace a user's file by itself. The text encoding is Revit's.
- The writer is our own, in `src/Shared/XlsxWriter.cs` (System.IO.Compression only; net48 references the framework assembly).
- A limit of 500,000 cells keeps the read inside the request timeout.
