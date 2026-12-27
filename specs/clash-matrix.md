# Spec: clash matrix tool

Status: draft, waiting for Loay's confirmation. Decisions: #83 (tickets #84 to #91). Replaces the scope in #81.
The version in dev.119 is a prototype; "Now" says what it already does. Nothing in it has run live yet.

## User stories

### Read the matrix
1. As a BIM coordinator, I want to load any clash matrix Excel (grid or list), so that I do not retype tests. *Now: built.*
2. As a BIM coordinator, I want mistakes in the matrix shown as warnings that block nothing, so that I can go on and tell the author. *Now: built.*

### Prepare the Revit model
3. As a Revit user, I want to choose a shared parameter and types or instances when it is new, and have an existing one used as it is, so that I can follow the project's rules. *Now: built.*
4. As a Revit user, I want a suggested matrix element per type that I can correct, and one button that fills the codes with one Ctrl+Z, so that filling is quick and safe. *Now: built.*
5. As a Revit user, I want to check whether the model is ready before I export, so that the search sets find my elements. *New.*
   - Lists: types or elements without a code; codes that are not in the matrix; several values in one row; matrix elements nothing in this model uses.
   - A click on a line selects its elements. It reports and never blocks.

### Bring the model to Navisworks
6. As a Revit user, I want one button that exports the NWC over the same file and updates the open Navisworks model, so that I do not do it by hand after each change. *New.*
   - The first time I choose the NWC file and what to export; later it is remembered for this model.
   - A file that is loaded is refreshed; otherwise it is appended. It is never loaded twice.
   - With Navisworks closed, only the export runs, and the message says so. With several Navisworks windows open, I choose one.
   - An open NWD cannot be refreshed: the message says to open the NWF.
   - The export replaces a file and cannot be undone: it asks once before replacing a file for the first time.

### Create the sets and tests
7. As a clash coordinator, I want elements found by the parameter in the models that have it and by category in the others, so that mixed models are complete. *New; fixes a gap in the prototype.*
   - The window shows for each element what was found and in which models.
8. As a clash coordinator, I want every test of the matrix created with its name, type, tolerance and priority, so that the file matches the matrix. *Change: now skips tests with an empty side by default.*
   - A tolerance the matrix does not give is asked for, never assumed.
9. As a clash coordinator, I want a list of what was not found and which tests it affects, so that I can fix the model. *New.* The list can be saved to Excel.

### New revision of the matrix
10. As a clash coordinator, I want a new revision to update the existing tests and keep clash status, comments and assignments, so that no review work is lost. *Change: now off by default.*
    - A test whose name changed is recognised by its two elements.
    - Before anything changes I see how many tests are new, changed and no longer in the matrix.
11. As a clash coordinator, I want tests that are no longer in the matrix kept and listed, with one button to delete them after a confirmation, so that nothing disappears unasked. *New.*
    - Only tests BIMRadar made from the matrix are listed, never tests made by hand.

## Rules for all
- Simple windows, no JSON for the user, nothing tied to one project.
- Local only. Every button works without an AI client.
- Revit 2022 to 2027; Navisworks Manage 2022 to 2027 for sets and tests.
- One Ctrl+Z in Revit for each change to the model. What Undo does in Navisworks is tested live first, then stated in the window.
- No client data in the repo, issues or tests.

## To prove live, before the rest is built on it
- Editing a test keeps the status, comments and assignments of its clashes. If not, changed tests are not updated without a warning.
- A refresh in Navisworks picks up an NWC that was written over the old one.

## Not in this version
- Revit view filters; sharing type choices between users; PDF matrices; running the tests automatically after creating them.
