# Clashes panel in Revit (#79)

## Data
- The Navisworks panel saves the open clashes of every test that was run to `%LOCALAPPDATA%\BIMRadar\Mcp\clashes\<document>\<test>-<last run>.json`. Nothing to export or import; the user never sees the files.
- It saves when it reads a test, and works through the other tests in 25 ms pieces. Every 5 seconds it looks whether a test was run in Clash Detective. The Clashes panel must have been opened in that Navisworks session. **Refresh** saves everything again (status changes made in Clash Detective do not change the last run).
- One PC only: the lists are not shared.

## Revit
- Shows only cards with an element in the active model (N1d name rules). Elements of other models are named, and stay grey: Revit cannot colour single elements of a link.
- Add-in route: a docked panel. pyRevit route: a window, because Revit accepts new docked panels only while it starts.
- `show_clash_view` makes one view, `BIMRadar Clash`, and reuses it. In a workshared model the user name is added, so that two people do not create the same view name.
- The look is set once, when the view is created; later clicks change only the section box and the colours. An element override of 0 % transparency means "as the category", so the clash elements get 1 %; this also marks which colours to take off at the next click.
- The section box is cut at the clash points when these lie within 3 m of the elements (shared coordinates first, then internal), else where the elements meet.
- One undo step per click. The view is a write: with "Allow changes to the model" off, the elements are selected and zoomed instead.

## Not verified
Compiled for Revit 2022-2027 and Navisworks 2022-2027; not yet run live, except the look of the view (prototype in Revit 2022).
