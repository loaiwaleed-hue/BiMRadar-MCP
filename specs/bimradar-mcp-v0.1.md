# BIMRadar-MCP v0.1 — Spec

Source decisions: `docs/decisions/` (D1–D8, issues #1–#9). Standing rules: `CONTEXT.md`.

## Roles
- **BIM user** — works in Revit, talks to Claude Desktop.
- **BIM manager** — installs it for a team, shares routines.
- **Developer** — maintains and releases BIMRadar-MCP.

## A. Install & connect
1. As a **BIM user**, I want to install BIMRadar-MCP as a standalone add-in (no pyRevit needed), so that
   anyone on the team can use it.
2. As a **BIM user**, I want to install it as a pyRevit extension instead, so that it fits the way I load
   my other BIMRadar tools.
3. As a **BIM user** with both routes installed, I want only one listener to start, so that nothing
   conflicts and I see one set of buttons.
4. As a **BIM user**, I want one install script to set up the add-in for every Revit year I have
   (2022–2027) and register the server in Claude Desktop, so that I don't edit config files by hand.
5. As a **BIM user**, I want Start / Stop / Status buttons on the BIMRadar tab, so that I can see whether
   Claude is connected and turn it off when I want.

## B. Local, private link
6. As a **BIM user**, I want everything to run on my machine (named pipe, current Windows user only,
   token check), so that no model data leaves my computer and no network port is opened.
7. As a **BIM user** with several Revit windows/versions open, I want Claude to list them and attach to
   the one I mean (defaulting to the only/active one), so that it never edits the wrong model.
8. As a **BIM user**, I want a clear message when Revit is busy or a dialog is open, instead of a silent
   hang, so that I know what to fix.

## C. Tools (v0.1 — all four groups)
9. As a **BIM user**, I want Claude to **read & navigate** the model — query elements and parameters,
   list levels/views/sheets/rooms/categories/types, select, isolate, hide, colour-override, and take a
   view screenshot — so that it can understand and show me what it found.
10. As a **BIM user**, I want Claude to **modify** — set parameters (single and bulk), rename, move,
    rotate, mirror, copy, change type, delete, set workset — so that repetitive edits are done for me.
11. As a **BIM user**, I want Claude to **create & export** — walls, floors, ceilings, columns, beams,
    levels, grids, rooms, views, sections, sheets, schedules, filters, view templates, dimensions,
    tags, text; and export PDF, IFC and images — so that it can build and document.
12. As a **BIM user**, I want a `run_code` tool that runs C# inside Revit, so that Claude can handle
    anything the fixed tools don't cover.
13. As a **BIM user**, I want a `batch` tool that runs several tool calls as one action, so that a
    multi-step change is fast and undoes as one step.

## D. Undo & safety (Ctrl+Z always works)
14. As a **BIM user**, I want every model-changing call, batch, `run_code` and routine run to appear as
    one named entry in Revit's Undo list, so that one Ctrl+Z reverts it fully.
15. As a **BIM user**, I want a failed call to roll back completely, so that the model is never left
    half-changed.
16. As a **BIM user**, I want to be asked before any action that can't be undone (sync with central,
    save-as, link reload/unload, overwriting exports), so that I never lose undo history by surprise.

## E. Routines
17. As a **BIM user**, I want Claude to save a working automation as a named, parameterised routine,
    so that I can re-run it later without rewriting it.
18. As a **BIM user**, I want my routines stored in my personal folder, and as a **BIM manager** I want an
    optional shared team folder (path in settings), so that the team uses the same routines.
19. As a **BIM user**, I want one **Routines** dropdown on the ribbon listing personal and team routines,
    with a last item that opens a **Manage** window (search, view, edit, delete), so that routines never
    fill the ribbon with icons.
20. As a **BIM user**, I want read-only routines to run directly and model-changing routines to ask me
    first, so that nothing changes without my OK.
21. As a **BIM user**, I want Claude to list and run routines through MCP tools, so that I can ask for
    them by name in chat.
22. As a **BIM user**, I want a saved routine to run **like a normal tool, with no AI involved**: picking
    it from the Routines dropdown runs the saved code directly inside Revit, asks for its parameters
    in a small dialog (with saved defaults), and gives the same result every time — so that re-runs
    are instant, free (no tokens) and repeatable.
23. As a **BIM user**, I want routines to work even when Claude Desktop is closed or the MCP server is
    stopped, so that the team can use them without any AI setup at all.

## F. Build & release
24. As a **developer**, I want one codebase that builds for Revit 2022–2027 (net48 / net8 / net10), so
    that every year is supported without forks.
25. As a **developer**, I want GitHub Actions to build all years on each version tag and publish one
    release zip (add-in package + pyRevit extension + install script), so that releases are repeatable.
26. As a **developer**, I want tool definitions to come from the Revit side at connect time, so that
    adding a tool doesn't require rebuilding the server.

## Out of scope for v0.1
- Exposing BIMRadar tools (LOI, Warnings, Clash Viewer, Fix Family Names) — v0.2+, via their installed DLLs.
- MSI installer, code signing.
- Any cloud/remote access.
