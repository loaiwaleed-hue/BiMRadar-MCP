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

## Reconnect / takeover policy (added in T3, #12)

- **One long-lived connection.** The stdio server (`BIMRadar.Mcp.Server.exe`) opens the pipe of the attached
  Revit session once (`hello` with the token from the discovery file, then `tools/list`) and keeps it open.
  There is no idle timeout on the server side for now.
- **Drop = detach, reconnect on the next call.** If the pipe breaks (Revit closed, Stop pressed, Revit restarted),
  the server marks itself detached and on the **next tool call** re-reads the discovery files and reconnects
  (fresh token and pipe name) without the AI having to do anything.
  - If the session it was attached to was closed (its process is gone, or the pid is no longer a Revit) and exactly one other session is live, it attaches to that one;
    if several are live it returns an error asking the AI to choose with `attach_session`.
  - If that Revit is still running but its MCP was stopped (discovery entry gone), the error says so and tells the user to press Start. The server does **not** switch to another Revit, and stays attached to the same session so Start reconnects.
  - A call is re-sent on a new connection **only if it provably never left the server** (the write failed).
    If the connection dies after the request was sent, the result is unknown, so the AI gets an error that says so
    and the call is **not** retried (important once write tools exist: no double execution).
- **Several clients per Revit session.** Revit's pipe accepts up to 8 clients at once (each with its own handshake),
  and their tool calls are serialized on Revit's API thread. Claude Desktop, for example, starts two server
  processes; both can be attached to the same Revit session. Takeover (kicking a client) is therefore not needed.
  If the pipe limit is reached, or Revit is not responding (modal dialog / long command), the server reports a
  tool error saying so and the AI can retry.
- **Tool-list changes.** After a (re)connect or `attach_session` the Revit tool set is compared with what the AI client
  last saw; if it differs the server sends `notifications/tools/list_changed` after the response.
- **Revit-side idle timeout** stays out of scope until a real need appears; a silent connected client only
  occupies one of the 8 slots until it disconnects or Stop is pressed in Revit.
