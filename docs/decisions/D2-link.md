# D2 — Server <-> Revit link (Research) — #3

**Decision (proposed): Windows named pipes for every Revit year.**

- `System.IO.Pipes` exists in .NET Framework 4.8, .NET 8 and .NET 10 → one code path.
- No TCP port: no firewall prompt, no port clashes, not reachable from the network at all.
- Pipe ACL restricted to the current Windows user; plus a random **session token** written to a
  discovery file the server must present on connect (defence in depth).

**Several Revit sessions:** each Revit process opens `\\.\pipe\BIMRadarMcp-<pid>` and writes
`%LOCALAPPDATA%\BIMRadar\Mcp\sessions\<pid>.json` (pid, Revit year, active document, pipe name,
token). The server reads that folder; tools `list_sessions` / `attach_session` let the AI pick one
(default: the only one, or the one with the active document). Stale files (dead pid) are ignored
and cleaned.

**Threading:** the pipe listener runs on a background thread; every request is queued and executed
through an `ExternalEvent` on Revit's API thread, with a timeout and a clear "Revit is busy / modal
dialog open" error instead of a silent hang. Several clients may be connected to one Revit session at the same
time (up to 8, each with its own hello/token handshake); their tool calls share one queue and one
`ExternalEvent`, so they run strictly one at a time on the API thread.
