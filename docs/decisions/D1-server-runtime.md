# D1 — Server runtime & packaging (Research) — #2

**Decision (proposed):** one stdio MCP server, `BIMRadar.Mcp.Server.exe`, for all Revit years.

- Built on **.NET 8, self-contained, single-file, win-x64** — nothing to install, no Node/Python.
- It never references the Revit API; it only speaks MCP (JSON-RPC over stdio) to the AI client and
  forwards tool calls to whichever Revit session it is attached to (see D2). So one exe serves
  Revit 2022–2027.
- The MCP protocol layer is written in-repo (small JSON-RPC loop), keeping zero third-party runtime
  dependencies. Revisit only if the official C# MCP SDK becomes clearly worth the dependency.
- Tool *definitions* (names, JSON schemas, descriptions) are fetched from the Revit side at
  connect time, so adding a tool never requires rebuilding the server.

Why .NET 8 not 10: the server runs outside Revit, so Revit's runtime choice doesn't constrain it;
bump to .NET 10 at the next LTS refresh.
