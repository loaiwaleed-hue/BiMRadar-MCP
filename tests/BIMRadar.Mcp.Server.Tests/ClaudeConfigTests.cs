using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BIMRadar.Mcp.Server;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private const string ExeA = @"C:\Users\me\AppData\Local\BIMRadar\Mcp\server\BIMRadar.Mcp.Server.exe";
        private const string ExeB = @"C:\Users\me\AppData\Local\BIMRadar\Mcp\server\v0.2.0\BIMRadar.Mcp.Server.exe";
        private static readonly DateTime T0 = new DateTime(2026, 12, 15, 10, 30, 0);

        private sealed class Sandbox : IDisposable
        {
            internal readonly string Root = Path.Combine(Path.GetTempPath(), "bimradar-cfg-" + Guid.NewGuid().ToString("N"));
            internal string AppData { get { return Path.Combine(Root, "Roaming"); } }
            internal string Local { get { return Path.Combine(Root, "Local"); } }
            internal string Classic { get { return ClaudeConfig.ClassicPath(AppData); } }
            internal Sandbox() { Directory.CreateDirectory(AppData); Directory.CreateDirectory(Local); }
            internal string MsixDir(string suffix) { return Path.Combine(Local, "Packages", "Claude_" + suffix, "LocalCache", "Roaming", "Claude"); }
            internal void Write(string path, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            internal string[] Siblings(string path)
            {
                return Directory.GetFiles(Path.GetDirectoryName(path)).Where(f => f != path).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            }
            public void Dispose() { try { Directory.Delete(Root, true); } catch (Exception) { } }
        }

        private const string OtherServers =
            "{\n  \"globalShortcut\": \"Ctrl+Space\",\n  \"mcpServers\": {\n    \"filesystem\": {\n      \"command\": \"npx\",\n      \"args\": [\"-y\", \"fs\", \"C:\\\\data\"],\n      \"env\": { \"LEVEL\": \"3\", \"RATIO\": 1.5, \"ON\": true, \"NONE\": null }\n    },\n    \"م\u0643\u062a\u0628\u0629\": { \"command\": \"lib.exe\" }\n  },\n  \"preferences\": { \"theme\": \"dark\" }\n}\n";


        private static Dictionary<string, object> ReadJson(string path)
        {
            return Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
        }

        private static Dictionary<string, object> ServersOf(string path)
        {
            return Obj(ReadJson(path)["mcpServers"]);
        }

        private static void RegisterClaudeConfig()
        {
            Add("claude config: creates the file when it does not exist (classic path, no backup)", () =>
            {
                using (var sb = new Sandbox())
                {
                    ConfigChange c = ClaudeConfig.Register(sb.Classic, ExeA, T0);
                    Equal(ConfigOutcome.Added, c.Outcome, "outcome");
                    True(File.Exists(sb.Classic), "file created");
                    Equal(ExeA, Obj(ServersOf(sb.Classic)["bimradar"])["command"], "command");
                    Equal(0, sb.Siblings(sb.Classic).Length, "no backup and no temp file");
                }
            });

            Add("claude config: empty or whitespace file is treated as {}", () =>
            {
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, "  \n");
                    ConfigChange c = ClaudeConfig.Register(sb.Classic, ExeA, T0);
                    Equal(ConfigOutcome.Added, c.Outcome, "outcome");
                    Equal(ExeA, Obj(ServersOf(sb.Classic)["bimradar"])["command"], "command");
                }
            });

            Add("claude config: keeps other servers, other keys, unknown fields, numbers, unicode and order", () =>
            {
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, OtherServers);
                    string before = Json.Serialize(Json.Parse(OtherServers));
                    ConfigChange c = ClaudeConfig.Register(sb.Classic, ExeA, T0);
                    Equal(ConfigOutcome.Added, c.Outcome, "outcome");

                    var root = ReadJson(sb.Classic);
                    Equal("globalShortcut,mcpServers,preferences", string.Join(",", root.Keys), "top-level order");
                    var servers = Obj(root["mcpServers"]);
                    Equal("filesystem,\u0645\u0643\u062a\u0628\u0629,bimradar", string.Join(",", servers.Keys), "server order, bimradar last");

                    // everything except the new entry equals the original, byte for byte after normalizing
                    servers.Remove("bimradar");
                    Equal(before, Json.Serialize(root), "original content intact");
                    Equal(1.5, Obj(Obj(servers["filesystem"])["env"])["RATIO"], "double kept");
                    Equal(3L, long.Parse((string)Obj(Obj(servers["filesystem"])["env"])["LEVEL"]), "string kept");

                    // backup is the exact original text
                    string[] extra = sb.Siblings(sb.Classic);
                    Equal(1, extra.Length, "one backup, no temp files");
                    True(Path.GetFileName(extra[0]) == "claude_desktop_config.json.bak-20261215-103000", "backup name: " + Path.GetFileName(extra[0]));
                    Equal(OtherServers, File.ReadAllText(extra[0], Encoding.UTF8), "backup content");
                }
            });

            Add("claude config: second run is idempotent (no write, no new backup, same bytes)", () =>
            {
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, OtherServers);
                    ClaudeConfig.Register(sb.Classic, ExeA, T0);
                    byte[] bytes = File.ReadAllBytes(sb.Classic);
                    ConfigChange c = ClaudeConfig.Register(sb.Classic, ExeA, T0.AddMinutes(5));
                    Equal(ConfigOutcome.Unchanged, c.Outcome, "outcome");
                    True(bytes.SequenceEqual(File.ReadAllBytes(sb.Classic)), "file untouched");
                    Equal(1, sb.Siblings(sb.Classic).Length, "still only the first backup");
                }
            });

            Add("claude config: upgrade updates the path in place, keeps position and custom fields, no duplicate", () =>
            {
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, "{\"mcpServers\":{\"a\":{\"command\":\"x\"},\"bimradar\":{\"command\":\"old.exe\",\"args\":[\"--v\"],\"env\":{\"K\":\"V\"}},\"z\":{\"command\":\"y\"}}}");
                    ConfigChange c = ClaudeConfig.Register(sb.Classic, ExeB, T0);
                    Equal(ConfigOutcome.Updated, c.Outcome, "outcome");
                    var servers = ServersOf(sb.Classic);
                    Equal("a,bimradar,z", string.Join(",", servers.Keys), "position kept");
                    var entry = Obj(servers["bimradar"]);
                    Equal(ExeB, entry["command"], "command");
                    Equal("V", Obj(entry["env"])["K"], "custom env kept");
                    Equal(1, ((List<object>)entry["args"]).Count, "custom args kept");
                    Equal(1, sb.Siblings(sb.Classic).Length, "backup made");
                }
            });

            Add("claude config: invalid JSON is left untouched and reported", () =>
            {
                using (var sb = new Sandbox())
                {
                    string bad = "{ \"mcpServers\": { \"a\": }";
                    sb.Write(sb.Classic, bad);
                    ConfigChange c = ClaudeConfig.Register(sb.Classic, ExeA, T0);
                    Equal(ConfigOutcome.Failed, c.Outcome, "outcome");
                    Equal(bad, File.ReadAllText(sb.Classic), "file untouched");
                    Equal(0, sb.Siblings(sb.Classic).Length, "no backup, no temp file");
                }
            });

            Add("claude config: mcpServers that is not an object, or a non-object root, fails without changes", () =>
            {
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, "{\"mcpServers\": [1,2]}");
                    Equal(ConfigOutcome.Failed, ClaudeConfig.Register(sb.Classic, ExeA, T0).Outcome, "array servers");
                    Equal("{\"mcpServers\": [1,2]}", File.ReadAllText(sb.Classic), "untouched 1");
                    sb.Write(sb.Classic, "[1]");
                    Equal(ConfigOutcome.Failed, ClaudeConfig.Register(sb.Classic, ExeA, T0).Outcome, "array root");
                    Equal("[1]", File.ReadAllText(sb.Classic), "untouched 2");
                    Equal(0, sb.Siblings(sb.Classic).Length, "no backups");
                }
            });

            Add("claude config: a UTF-8 BOM in the existing file is accepted", () =>
            {
                using (var sb = new Sandbox())
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(sb.Classic));
                    File.WriteAllText(sb.Classic, "{\"mcpServers\":{\"a\":{\"command\":\"x\"}}}", new UTF8Encoding(true));
                    Equal(ConfigOutcome.Added, ClaudeConfig.Register(sb.Classic, ExeA, T0).Outcome, "outcome");
                    Equal("a,bimradar", string.Join(",", ServersOf(sb.Classic).Keys), "servers");
                }
            });

            Add("claude config: targets - the classic path is always written, even when Claude is not detected", () =>
            {
                using (var sb = new Sandbox())
                {
                    var t = ClaudeConfig.RegisterTargets(sb.AppData, sb.Local);
                    Equal(1, t.Count, "one target");
                    Equal(sb.Classic, t[0], "classic");
                }
            });

            Add("claude config: targets - classic folder only, MSIX only, and both", () =>
            {
                using (var sb = new Sandbox())
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(sb.Classic));
                    var t = ClaudeConfig.RegisterTargets(sb.AppData, sb.Local);
                    Equal(1, t.Count, "classic only");
                    Equal(1, ClaudeConfig.PresentTargets(sb.AppData, sb.Local).Count, "present: classic");
                }
                using (var sb = new Sandbox())
                {
                    // Store package present, its Roaming\Claude folder not created yet
                    Directory.CreateDirectory(Path.Combine(sb.Local, "Packages", "Claude_pzs8sxrjxfjjc"));
                    var t = ClaudeConfig.RegisterTargets(sb.AppData, sb.Local);
                    Equal(2, t.Count, "classic plus msix");
                    Equal(sb.Classic, t[0], "classic first");
                    True(t[1].EndsWith(Path.Combine("Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming", "Claude", "claude_desktop_config.json")), "msix path " + t[1]);
                    Equal(ConfigOutcome.Added, ClaudeConfig.Register(t[1], ExeA, T0).Outcome, "created in package");
                    Equal(1, ClaudeConfig.PresentTargets(sb.AppData, sb.Local).Count, "present: only the package");
                }
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, "{}");
                    sb.Write(Path.Combine(sb.MsixDir("abc"), "claude_desktop_config.json"), "{\"mcpServers\":{\"other\":{\"command\":\"q\"}}}");
                    // an unrelated package must not match
                    Directory.CreateDirectory(Path.Combine(sb.Local, "Packages", "NotClaude_1"));
                    var t = ClaudeConfig.RegisterTargets(sb.AppData, sb.Local);
                    Equal(2, t.Count, "both");
                    foreach (string p in t) { Equal(ConfigOutcome.Added, ClaudeConfig.Register(p, ExeA, T0).Outcome, "added " + p); }
                    Equal("other,bimradar", string.Join(",", ServersOf(t[1]).Keys), "msix kept other server");
                }
            });

            Add("claude config: unregister removes only bimradar, keeps everything else, backs up", () =>
            {
                using (var sb = new Sandbox())
                {
                    sb.Write(sb.Classic, OtherServers);
                    string before = Json.Serialize(Json.Parse(OtherServers));
                    ClaudeConfig.Register(sb.Classic, ExeA, T0);
                    ConfigChange c = ClaudeConfig.Unregister(sb.Classic, T0.AddMinutes(1));
                    Equal(ConfigOutcome.Removed, c.Outcome, "outcome");
                    Equal(before, Json.Serialize(ReadJson(sb.Classic)), "back to the original content");
                    Equal(2, sb.Siblings(sb.Classic).Length, "two backups (register, unregister)");
                    Equal(ConfigOutcome.NotPresent, ClaudeConfig.Unregister(sb.Classic, T0.AddMinutes(2)).Outcome, "again");
                    Equal(2, sb.Siblings(sb.Classic).Length, "no extra backup when nothing to remove");
                }
            });

            Add("claude config: unregister with no file or no entry changes nothing", () =>
            {
                using (var sb = new Sandbox())
                {
                    Equal(ConfigOutcome.NotPresent, ClaudeConfig.Unregister(sb.Classic, T0).Outcome, "no file");
                    True(!File.Exists(sb.Classic), "no file created");
                    sb.Write(sb.Classic, "{\"mcpServers\":{\"a\":{\"command\":\"x\"}}}");
                    Equal(ConfigOutcome.NotPresent, ClaudeConfig.Unregister(sb.Classic, T0).Outcome, "no entry");
                    Equal(0, sb.Siblings(sb.Classic).Length, "no backup");
                    sb.Write(sb.Classic, "not json");
                    Equal(ConfigOutcome.Failed, ClaudeConfig.Unregister(sb.Classic, T0).Outcome, "bad json");
                    Equal("not json", File.ReadAllText(sb.Classic), "untouched");
                }
            });

            Add("claude cli: register, re-run, unregister end to end with other servers kept", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = Path.Combine(sb.Root, "server.exe");
                    File.WriteAllText(exe, "x");
                    sb.Write(sb.Classic, OtherServers);
                    string[] reg = { "--register-claude", "--exe", exe, "--appdata", sb.AppData, "--localappdata", sb.Local };
                    var o1 = new StringWriter();
                    Equal(0, ClaudeCli.Run(reg, null, "", "", T0, o1), "register exit");
                    True(o1.ToString().Contains("claude mcp add bimradar"), "prints the one-liner for other clients");
                    True(o1.ToString().Contains("restart Claude Desktop") || o1.ToString().Contains("Start (or restart) Claude Desktop"), "prints restart hint");
                    Equal(Path.GetFullPath(exe), Obj(ServersOf(sb.Classic)["bimradar"])["command"], "command");
                    Equal(0, ClaudeCli.Run(reg, null, "", "", T0.AddMinutes(1), new StringWriter()), "re-run exit");
                    Equal(1, sb.Siblings(sb.Classic).Length, "re-run made no second backup");
                    string[] unreg = { "--unregister-claude", "--appdata", sb.AppData, "--localappdata", sb.Local };
                    Equal(0, ClaudeCli.Run(unreg, null, "", "", T0.AddMinutes(2), new StringWriter()), "unregister exit");
                    Equal("filesystem,\u0645\u0643\u062a\u0628\u0629", string.Join(",", ServersOf(sb.Classic).Keys), "others kept");
                }
            });

            Add("claude cli: exit codes for a bad config, a missing exe and unknown options", () =>
            {
                using (var sb = new Sandbox())
                {
                    string exe = Path.Combine(sb.Root, "server.exe");
                    File.WriteAllText(exe, "x");
                    sb.Write(sb.Classic, "oops");
                    string[] reg = { "--register-claude", "--exe", exe, "--appdata", sb.AppData, "--localappdata", sb.Local };
                    Equal(2, ClaudeCli.Run(reg, null, "", "", T0, new StringWriter()), "bad config");
                    Equal("oops", File.ReadAllText(sb.Classic), "untouched");
                    string[] missing = { "--register-claude", "--exe", Path.Combine(sb.Root, "nope.exe"), "--appdata", sb.AppData, "--localappdata", sb.Local };
                    Equal(1, ClaudeCli.Run(missing, null, "", "", T0, new StringWriter()), "missing exe");
                    string[] unknown = { "--register-claude", "--bogus" };
                    Equal(1, ClaudeCli.Run(unknown, exe, "", "", T0, new StringWriter()), "unknown option");
                    True(ClaudeCli.IsCliCall(new[] { "--unregister-claude" }), "detects flag");
                    True(!ClaudeCli.IsCliCall(new string[0]), "no args is the normal stdio server");
                }
            });
        }
    }
}
