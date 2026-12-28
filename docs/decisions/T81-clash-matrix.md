# T81: clash matrix

The project's clash matrix (Excel) becomes the search sets and clash tests in Navisworks. Optionally its codes are
written into the Revit models first.

## Reading the file
- No template and no column names of one project. BIMRadar looks at the shape of a table: a grid with the same elements
  along the top and the side, or a list with a test name and a priority or type. A file can hold several; the user picks.
- Search set tables, code tables and colour legends in other sheets of the same file are used when they are there.
- What looks wrong (a code used twice, a cell that cannot be read) is shown as a note and never corrected silently.
- Only .xlsx and .xlsm. A PDF has to be converted first.

## Navisworks (Clashes panel > Matrix; Manage only)
- One line per element: how it is found and how many items that finds. Counting is one search at a time, so the window
  stays usable.
- How an element is found is decided per loaded model (M2): by its code where the model has the parameter, by Revit
  category (inside the discipline's files) in the others. A set rule of the matrix, and what the user chose last time,
  come first. Each line can be edited.
- Test names, types, tolerances and priorities come from the matrix. A tolerance the matrix does not give must be typed;
  BIMRadar does not assume one.
- Sets and tests are made in one transaction. Existing tests stay as they are unless "Change tests" is ticked. Tests are
  not run.
- Priorities are saved as overrides per test in the project's clash rules.
- The choices are kept in `bimradar-clash-matrix.json` next to the clash rules.

## Revit (Clashes panel > Clash matrix, optional)
- A shared text parameter, on types unless the user chooses instances. Revit allows one of the two per parameter and
  model, so an existing parameter decides.
- The GUID follows from the name (UUID version 5), so all models and PCs get the same parameter without passing a file
  around. A definition in the user's own shared parameter file, or one the model has already, wins.
- Revit takes new shared parameters only from a file: a temporary one is used and the user's setting is put back.
- One row per type (per type and system for instances). The matrix element is a suggestion by name; when two fit equally
  well the row stays empty.
- Values that are there already are kept unless the user ticks "Replace". Elements owned by others are skipped and counted.
- One Ctrl+Z for the parameter and all values.

## Not verified yet
Shown live (M1, #93, 2026-12-28; Navisworks Manage 2024 and Revit 2022, on copies):
- Status, comments and assignments are kept after changing a test's tolerance, and after replacing a search set of the
  test and running it again. The test follows the replaced set.
- A set and a test whose search finds nothing can be created.
- Element / Category equals, OR groups and Item / Source File contains work.
- An NWC loaded in Navisworks can be exported over only with "Close NWC/NWD files on load" on before it was loaded;
  Refresh then reads the new file and keeps the review work.

Not shown:
- Whether one undo in Navisworks takes back sets and tests together (Undo was not tried at all).
- A renamed test, a changed type or changed sides, and what happens to clash groups.
- A search limited to one model.
- The matrix windows, the revision comparison and `update_nwc` in a live host; Navisworks years other than 2024. The
  reader, the test creation and the comparison are covered by unit tests only.
