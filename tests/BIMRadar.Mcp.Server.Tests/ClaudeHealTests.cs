using System;
using System.IO;
using BIMRadar.Mcp.Server;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        /// <summary>A fake server exe on disk, as Setup would install it (plain folder).</summary>
        private static string FakeServer(Sandbox sb, string sub)
        {
            string exe = Path.Combine(sb.Local, "BIMRadar", "Mcp", "server", sub, "BIMRadar.Mcp.Server.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe));
            File.WriteAllText(exe, "x");
            return exe;
        }

        private static string DataDirOf(Sandbox sb) { return Path.Combine(sb.Local, "BIMRadar", "Mcp"); }

        private static void RegisterClaudeHeal()
        {
            // ---------------------------------------------------------------- self-heal decision (pure)
            Add("self-heal decision: add when the entry is missing, fix when its exe is gone, leave alone when fine or unreadable", () =>
            {
                Equal(HealAction.Register, ClaudeSelfHeal.Decide(EntryState.NoEntry), "no entry");
                Equal(HealAction.Register, ClaudeSelfHeal.Decide(EntryState.BrokenCommand), "exe missing");
                Equal(HealAction.Register, ClaudeSelfHeal.Decide(EntryState.FileMissing), "file missing");
                Equal(HealAction.Nothing, ClaudeSelfHeal.Decide(EntryState.Ok), "ok");
                Equal(HealAction.LeaveAlone, ClaudeSelfHeal.Decide(EntryState.Unreadable), "unreadable");
            });

            Add("self-heal inspect: classifies the entry from the file", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    Equal(EntryState.FileMissing, ClaudeConfig.Inspect(sb.Classic), "missing");
                    sb.Write(sb.Classic, "{}");
                    Equal(EntryState.NoEntry, ClaudeConfig.Inspect(sb.Classic), "no entry");
                    sb.Write(sb.Classic, "{\"mcpServers\":{\"bimradar\":{\"command\":\"C:\\\\gone\\\\x.exe\"}}}");
                    Equal(EntryState.BrokenCommand, ClaudeConfig.Inspect(sb.Classic), "broken");
                    ClaudeConfig.Register(sb.Classic, exe, T0);
                    Equal(EntryState.Ok, ClaudeConfig.Inspect(sb.Classic), "ok");
                    sb.Write(sb.Classic, "{ nope");
                    Equal(EntryState.Unreadable, ClaudeConfig.Inspect(sb.Classic), "bad json");
                    sb.Write(sb.Classic, "{\"mcpServers\":[1]}");
                    Equal(EntryState.Unreadable, ClaudeConfig.Inspect(sb.Classic), "mcpServers not an object");
                }
            });

            Add("self-heal: finds the server exe (recorded, plain, newest versioned) or none", () =>
            {
                using (var sb = new Sandbox())
                {
                    Equal(null, ClaudeSelfHeal.FindServerExe(DataDirOf(sb), null), "not installed");
                    string v1 = FakeServer(sb, "v0.1.0");
                    File.SetLastWriteTimeUtc(v1, new DateTime(2026, 1, 1));
                    string v2 = FakeServer(sb, "v0.2.0");
                    File.SetLastWriteTimeUtc(v2, new DateTime(2026, 6, 1));
                    Equal(v2, ClaudeSelfHeal.FindServerExe(DataDirOf(sb), null), "newest versioned");
                    string plain = FakeServer(sb, "");
                    Equal(plain, ClaudeSelfHeal.FindServerExe(DataDirOf(sb), null), "plain wins");
                    Equal(v1, ClaudeSelfHeal.FindServerExe(DataDirOf(sb), v1), "recorded wins while it exists");
                    Equal(plain, ClaudeSelfHeal.FindServerExe(DataDirOf(sb), Path.Combine(sb.Root, "gone.exe")), "recorded but gone: falls back");
                }
            });

            Add("self-heal: adds a dropped entry, keeps the other servers, backs up, and is quiet when all is well", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    sb.Write(sb.Classic, OtherServers);
                    HealReport r = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0);
                    True(r.Changed && !r.Failed, string.Join("|", r.Lines));
                    Equal(exe, Obj(ServersOf(sb.Classic)["bimradar"])["command"], "added");
                    True(ServersOf(sb.Classic).ContainsKey("filesystem"), "other server kept");
                    Equal(1, sb.Siblings(sb.Classic).Length, "one backup");
                    string bytes = File.ReadAllText(sb.Classic);
                    HealReport again = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0.AddMinutes(1));
                    True(!again.Changed && !again.Failed, "second run changes nothing");
                    Equal(bytes, File.ReadAllText(sb.Classic), "same bytes");
                    Equal(1, sb.Siblings(sb.Classic).Length, "no new backup");
                }
            });

            Add("self-heal: fixes an entry whose exe is gone, in both the classic and the Store config", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    string msix = Path.Combine(sb.MsixDir("abc"), "claude_desktop_config.json");
                    string stale = "{\"mcpServers\":{\"bimradar\":{\"command\":\"C:\\\\old\\\\v0.0.1\\\\BIMRadar.Mcp.Server.exe\",\"args\":[]},\"x\":{\"command\":\"y\"}}}";
                    sb.Write(sb.Classic, stale);
                    sb.Write(msix, stale);
                    HealReport r = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0);
                    True(r.Changed && !r.Failed, string.Join("|", r.Lines));
                    Equal(exe, Obj(ServersOf(sb.Classic)["bimradar"])["command"], "classic fixed");
                    Equal(exe, Obj(ServersOf(msix)["bimradar"])["command"], "store fixed");
                    Equal("bimradar,x", string.Join(",", ServersOf(msix).Keys), "no duplicate, order kept");
                }
            });

            Add("self-heal: does nothing without Claude, without the server, or with a config it cannot parse", () =>
            {
                using (var sb = new Sandbox())
                {
                    FakeServer(sb, "");
                    HealReport none = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0);
                    True(!none.Changed && !File.Exists(sb.Classic), "no Claude: nothing created");
                    sb.Write(sb.Classic, "{ broken");
                    HealReport bad = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0);
                    True(!bad.Changed && !bad.Failed, "unparsable: left alone");
                    Equal("{ broken", File.ReadAllText(sb.Classic), "untouched");
                }
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, "{}");
                    HealReport nosrv = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0);
                    True(!nosrv.Changed && nosrv.Lines[0].Contains("not installed"), "no server: skipped");
                    Equal("{}", File.ReadAllText(sb.Classic), "untouched");
                }
            });

            Add("self-heal: Claude folder exists but no config file yet (Claude installed later): the file is created", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    Directory.CreateDirectory(Path.GetDirectoryName(sb.Classic));
                    HealReport r = ClaudeSelfHeal.Run(sb.AppData, sb.Local, DataDirOf(sb), null, T0);
                    True(r.Changed, string.Join("|", r.Lines));
                    Equal(exe, Obj(ServersOf(sb.Classic)["bimradar"])["command"], "created");
                }
            });

            // ---------------------------------------------------------------- read-back verification and the new CLI options
            Add("verify: reads the file back and reports a missing entry, a wrong path and a missing exe", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    True(ClaudeConfig.Verify(sb.Classic, exe) != null, "no file");
                    sb.Write(sb.Classic, "{}");
                    True(ClaudeConfig.Verify(sb.Classic, exe).Contains("no bimradar entry"), "no entry");
                    ClaudeConfig.Register(sb.Classic, exe, T0);
                    Equal(null, ClaudeConfig.Verify(sb.Classic, exe), "fine");
                    True(ClaudeConfig.Verify(sb.Classic, Path.Combine(sb.Root, "other.exe")).Contains("should be"), "wrong path");
                    File.Delete(exe);
                    True(ClaudeConfig.Verify(sb.Classic, null).Contains("does not exist"), "exe gone");
                }
            });

            Add("claude cli: Claude not detected - the classic config is still written, the Store path too when a package exists, and everything is verified", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    string[] reg = { "--register-claude", "--exe", exe, "--appdata", sb.AppData, "--localappdata", sb.Local };
                    var o = new StringWriter();
                    Equal(0, ClaudeCli.Run(reg, null, "", "", T0, o), "exit " + o);
                    True(File.Exists(sb.Classic), "classic written without any Claude folder");
                    True(o.ToString().Contains("VERIFIED"), "says verified");
                    Directory.CreateDirectory(Path.Combine(sb.Local, "Packages", "Claude_zzz"));
                    var o2 = new StringWriter();
                    Equal(0, ClaudeCli.Run(reg, null, "", "", T0.AddMinutes(1), o2), "exit 2nd " + o2);
                    True(File.Exists(Path.Combine(sb.MsixDir("zzz"), "claude_desktop_config.json")), "Store path written");
                    string[] ver = { "--verify-claude", "--exe", exe, "--appdata", sb.AppData, "--localappdata", sb.Local };
                    Equal(0, ClaudeCli.Run(ver, null, "", "", T0, new StringWriter()), "verify ok");
                    File.WriteAllText(sb.Classic, "{}");
                    var o3 = new StringWriter();
                    Equal(2, ClaudeCli.Run(ver, null, "", "", T0, o3), "verify fails after Claude dropped the entry");
                    True(o3.ToString().Contains("FAILED to verify") && !o3.ToString().Contains("Start (or restart)"), o3.ToString());
                }
            });

            Add("claude cli: a failed read-back is exit code 2 with the reason", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = FakeServer(sb, "");
                    sb.Write(sb.Classic, "{ not json");
                    string[] reg = { "--register-claude", "--exe", exe, "--appdata", sb.AppData, "--localappdata", sb.Local, "--quiet", "--out", Path.Combine(sb.Root, "r.txt") };
                    var o = new StringWriter();
                    Equal(2, ClaudeCli.Run(reg, null, "", "", T0, o), "exit");
                    True(o.ToString().Contains("not valid JSON"), o.ToString());
                    Equal("{ not json", File.ReadAllText(sb.Classic), "file untouched");
                    Equal(Path.Combine(sb.Root, "r.txt"), ClaudeCli.OutFile(reg), "out file parsed");
                    True(ClaudeCli.Quiet(reg), "quiet parsed");
                }
            });

            Add("claude cli: --ensure-settings creates all-on settings, keeps a usable file, replaces a broken one after copying it", () =>
            {
                using (var sb = new Sandbox())
                {
                    string[] a = { "--ensure-settings", "--appdata", sb.AppData };
                    string path = Path.Combine(sb.AppData, "BIMRadar", "Mcp", "settings.json");
                    Equal(0, ClaudeCli.Run(a, null, "", "", T0, new StringWriter()), "create");
                    McpSettings s = new SettingsStore(path).Load();
                    True(s.AllowWrites && s.AllowDelete && s.AllowRunCode && s.AllowExportOverwrite, "all on");
                    File.WriteAllText(path, "{\"allowWrites\": false}");
                    Equal(0, ClaudeCli.Run(a, null, "", "", T0, new StringWriter()), "keep");
                    Equal("{\"allowWrites\": false}", File.ReadAllText(path), "existing file unchanged");
                    File.WriteAllText(path, "{ broken");
                    Equal(0, ClaudeCli.Run(a, null, "", "", T0, new StringWriter()), "repair");
                    True(new SettingsStore(path).Load().Problem == null, "usable again");
                    Equal(1, Directory.GetFiles(Path.GetDirectoryName(path), "settings.json.invalid-*").Length, "broken copy kept");
                }
            });
        }
    }
}
