using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Content of %LOCALAPPDATA%\BIMRadar\Mcp\sessions\&lt;pid&gt;.json.</summary>
    public sealed class SessionInfo
    {
        public const string RevitApp = "revit";
        public const string NavisworksApp = "navisworks";

        private string _app;
        private string _appYear;

        /// <summary>Host application: "revit" or "navisworks". Files written before this field existed are Revit.</summary>
        public string App
        {
            get { return string.IsNullOrEmpty(_app) ? RevitApp : _app; }
            set { _app = value; }
        }

        /// <summary>Product year of the host application. Old Revit files only have revitYear.</summary>
        public string AppYear
        {
            get { return _appYear ?? (App == RevitApp ? RevitYear : null); }
            set { _appYear = value; }
        }

        public int Pid { get; set; }
        public string RevitYear { get; set; }
        public string ActiveDocTitle { get; set; }
        /// <summary>Short pipe name, e.g. "BIMRadarMcp-1234" (full path: \\.\pipe\BIMRadarMcp-1234).</summary>
        public string PipeName { get; set; }
        public string Token { get; set; }
        public string StartedUtc { get; set; }
        public string Route { get; set; }

        public Dictionary<string, object> ToDictionary()
        {
            var d = new Dictionary<string, object>();
            d["pid"] = Pid;
            d["app"] = App;
            d["appYear"] = AppYear;
            if (App == RevitApp) { d["revitYear"] = RevitYear; }
            d["activeDocTitle"] = ActiveDocTitle;
            d["pipeName"] = PipeName;
            d["token"] = Token;
            d["startedUtc"] = StartedUtc;
            d["route"] = Route;
            return d;
        }

        public string ToJson() { return Json.Serialize(ToDictionary()); }

        /// <summary>Returns null when the text is not a valid session description.</summary>
        public static SessionInfo TryParse(string json)
        {
            try
            {
                var d = Json.Parse(json) as Dictionary<string, object>;
                if (d == null) { return null; }
                object pid;
                if (!d.TryGetValue("pid", out pid) || !(pid is long)) { return null; }
                var s = new SessionInfo
                {
                    Pid = (int)(long)pid,
                    App = Str(d, "app"),
                    AppYear = Str(d, "appYear"),
                    RevitYear = Str(d, "revitYear"),
                    ActiveDocTitle = Str(d, "activeDocTitle"),
                    PipeName = Str(d, "pipeName"),
                    Token = Str(d, "token"),
                    StartedUtc = Str(d, "startedUtc"),
                    Route = Str(d, "route")
                };
                if (string.IsNullOrEmpty(s.PipeName) || string.IsNullOrEmpty(s.Token)) { return null; }
                return s;
            }
            catch (JsonParseException)
            {
                return null;
            }
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }
    }

    /// <summary>Reads/writes the sessions folder. Pure file logic, no Revit or Windows-only APIs.</summary>
    public static class SessionStore
    {
        public static string FilePath(string dir, int pid)
        {
            return Path.Combine(dir, pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");
        }

        /// <summary>Writes the file (temp file, then rename). afterCreate runs on the temp file, e.g. to restrict its ACL.</summary>
        public static void Write(string dir, SessionInfo info, Action<string> afterCreate)
        {
            Directory.CreateDirectory(dir);
            string dest = FilePath(dir, info.Pid);
            string tmp = dest + ".tmp";
            File.WriteAllText(tmp, info.ToJson(), new UTF8Encoding(false));
            if (afterCreate != null) { afterCreate(tmp); }
            if (File.Exists(dest)) { File.Delete(dest); }
            File.Move(tmp, dest);
        }

        public static void Delete(string dir, int pid)
        {
            try
            {
                string path = FilePath(dir, pid);
                if (File.Exists(path)) { File.Delete(path); }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>
        /// Returns the sessions whose process is alive. Files of dead processes are deleted (when cleanStale).
        /// Unreadable/partial files are skipped, never deleted (they may be mid-write).
        /// </summary>
        public static List<SessionInfo> ReadAll(string dir, Func<int, bool> isAlive, bool cleanStale)
        {
            var result = new List<SessionInfo>();
            if (!Directory.Exists(dir)) { return result; }
            if (isAlive == null) { isAlive = ProcessUtil.IsAlive; }

            foreach (string file in Directory.GetFiles(dir, "*.json"))
            {
                SessionInfo info;
                try
                {
                    info = SessionInfo.TryParse(File.ReadAllText(file, Encoding.UTF8));
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (info == null) { continue; }

                string expectedName = Path.GetFileNameWithoutExtension(file);
                if (expectedName != info.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture)) { continue; }

                if (isAlive(info.Pid))
                {
                    result.Add(info);
                }
                else if (cleanStale)
                {
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            return result;
        }
    }

    public static class ProcessUtil
    {
        public static bool IsAlive(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !p.HasExited;
                }
            }
            catch (ArgumentException) { return false; }      // no such process
            catch (InvalidOperationException) { return false; }
        }
    }

    /// <summary>Session token creation and checking (D2: defence in depth next to the pipe ACL).</summary>
    public static class Auth
    {
        /// <summary>256-bit random token as 64 hex characters.</summary>
        public static string NewToken()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            var sb = new StringBuilder(64);
            foreach (byte b in bytes) { sb.Append(b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)); }
            return sb.ToString();
        }

        /// <summary>Length-independent, constant-time comparison. Empty/null never matches.</summary>
        public static bool TokensEqual(string expected, string provided)
        {
            if (string.IsNullOrEmpty(expected) || provided == null) { return false; }
            int diff = expected.Length ^ provided.Length;
            int n = Math.Max(expected.Length, provided.Length);
            for (int i = 0; i < n; i++)
            {
                char a = i < expected.Length ? expected[i] : '\0';
                char b = i < provided.Length ? provided[i] : '\0';
                diff |= a ^ b;
            }
            return diff == 0;
        }
    }
}
