# N3c decisions: Show in Revit from the Clashes panel

A button on the open card. It works with the AI client closed and without the MCP server.

## How
- The Navisworks plugin is a client of the Revit add-in's existing named pipe: same discovery files, token and `hello` as the server. The token stays in memory for one click and is never stored or logged.
- The client (`HostClient`, `PipeLink`, discovery catalog, `AppProfile`) and the name rules (`DocumentNames`) moved from the server to `src/Shared/Client`. The server behaves as before.
- A click connects to every live Revit session, works and disconnects, so it uses a client slot (of 8) only while it runs.
- Card data is read on the Navisworks main thread into plain text (`Pure/RevitTargets.cs`); the pipe work runs on a background thread (`Pure/ShowInRevit.cs`).

## What is shown
- Both sides of the card's open clashes, each element once, at most 200 (the sides take turns, so a cut list has both). The message says when it was cut.
- The document is chosen by the N1d rules. Sources: the loaded model's source and file path, then the element's own `Source File`. The N1d renamed-file fallback is kept: one UniqueId per source is looked for in every open document, and a single holder is used with a warning.
- Elements are found by `select_elements` itself: first by UniqueId (Element ID when there is none), then the missing ones by Element ID with `add`. Two calls per document at most, however many elements. `clash_to_revit` asks `get_element` per element; that is too slow for 200 behind a button.

## Revit side
- `select_elements` has a new optional `zoom` (default false): `UIDocument.ShowElements`. Read level, no transaction. When the add-in is too old to know it, the panel selects without it and says so.

## Choices
- Several windows with the same best name match: a small menu lists them ("ARC, Revit 2024 (process 1234)"). Nothing is selected before the pick. "The window in front" is not guessed.
- The Revit window is brought forward (`SetForegroundWindow`, restored if minimised) only when exactly one window got a selection. Otherwise, or when Windows refuses, the card says to switch to Revit.
- One request waits 10 s. Revit answers at once when free, so silence is reported as "busy or a dialog is open".
- The result is text on the card, not a message box.

## Not done
- No Revit links: elements inside a linked model are not selected through the host; the card says which model to open.
- No document map, as `clash_to_revit` has: a file the rules cannot match stays "not open".
