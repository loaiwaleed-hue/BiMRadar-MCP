# BIMRadar-MCP — Project Context

Standing rules for every ticket in this repo. Read before implementing anything.

## What this is
A local MCP server that lets an AI client (Claude Desktop / Claude Code) work inside a live Revit session,
shipped as a **separate C# Revit add-in** under the BIMRadar brand. Later it may merge with the other
BIMRadar tools into one external add-in; keep the code modular so that merge is easy.

## Hard rules
1. **Original code only.** Everything here is written from scratch. Do not copy code, file layouts,
   identifiers, comments or docs from any other project unless it carries a license that allows it
   and the user has approved that reuse in a ticket.
2. **Local only.** No cloud services, no external MCP servers, no telemetry. The AI client launches a
   local server process; that process talks only to the Revit add-in on the same machine.
3. **Revit 2022–2027** must all be supported, including API differences between versions
   (.NET Framework 4.8 for 2022–2024, .NET 8 for 2025–2026, the 2027 runtime). Guard
   version-specific API calls instead of assuming one version.
4. **All model changes run inside Revit transactions** on Revit's API thread; never call the Revit API
   from a background/network thread.
5. **Ctrl+Z, and a question only when something can be lost.** Every model-changing tool call, batch, `run_code` and
   routine run is wrapped in one named `TransactionGroup` (assimilated), so it appears as a single entry in Revit's
   Undo list (e.g. "BIMRadar: Set parameters") and one Ctrl+Z reverts it completely. No tool may silently clear Revit's
   undo history, and an operation that can't be undone must say so. Failed calls roll back fully, leaving nothing
   half-done. A confirmation is asked only when something can really be lost: replacing an existing file, deleting,
   opening over loaded content, refresh (owner's decision, 2026-12-28, #108). The permission switches, `dry_run` and
   the audit log apply to everything.
6. **License:** MIT. Public repo.

## Revit API reference (mandatory check)
- Every Revit API type/member used must be checked against the official per-year reference before a
  ticket closes: https://www.revitapidocs.com/<year>/ (2022–2027, plus each year's "What's new" page at
  https://www.revitapidocs.com/<year>/news) and/or https://rvtdocs.com/ (version tabs, Compare,
  obsolete/new member filters).
- Check at least the oldest (2022) and newest (2027) year, plus 2025 (.NET 8 switch); any member that is
  missing, renamed, deprecated or changed in a supported year must be guarded with the per-year compile
  symbols or replaced.
- Record the check in the ticket's verification write-up as a table: member · years checked · result.
  Paraphrase; never copy documentation text into the repo.

## BIMRadar conventions
- Ribbon tab: **BIMRadar**. Panels: Health, Check, Fix, Review, Audit.
- Each BIMRadar tool lives in its own repo; some are public, some private.
- **Two delivery routes, same DLL:** the tool must work both as a standalone add-in
  (`.addin` manifest + DLL) and as a pyRevit extension (startup script + buttons that load the
  same DLL). All logic lives in one core DLL with a single start/stop entry point; the two routes
  are thin wrappers only. If both are installed, the second one to load must detect the running
  instance and not start a duplicate listener.

## Routines
- The AI (and the user) can save reusable **routines**: named, parameterised automations that can be
  listed, run and re-run later without rewriting them.
- **Re-running a routine never involves the AI.** A routine is saved as C# code + a parameter
  definition; running it from the ribbon compiles (cached) and executes that code directly inside
  Revit, prompting for parameters in a dialog. It works with Claude Desktop closed and the MCP
  server stopped. The AI is only used to *create* or *edit* a routine.
- Routines must **not** each add a ribbon button. In the ribbon they appear through one compact
  entry point (e.g. a single dropdown/split button or one launcher window). Exact UI is decided in
  Wayfinder.

## Workflow
- Tracker: GitHub Issues on this repo, triage labels `needs-triage`, `needs-info`, `ready-for-agent`,
  `ready-for-human`, `wontfix`.
- Every closed release is listed in `CHANGELOG.md`; only tagged releases are installed.
- Code that can't run here (anything needing a live Revit) needs a mock-based verification write-up
  stating whether it verified reads, writes, or both.

## Open questions (resolve in Wayfinder)
- Initial tool set and which BIMRadar tools (LOI check, Warnings, Clash Viewer, Fix Family Names)
  get exposed as MCP tools.
