using System;
using System.Collections.Generic;
using System.Text;

namespace BIMRadar.Mcp.Shared.Pins
{
    /// <summary>One pinned ribbon button: which routine or workflow (kind + store + id), and how it looks. The slot is the command class behind it.</summary>
    public sealed class Pin
    {
        public const string Routine = "routine";
        public const string Workflow = "workflow";

        public int Slot = -1;
        public string Kind = Routine;
        public string Store;
        public string Id;
        public string Name;
        /// <summary>A built-in icon name (see <see cref="PinIcons"/>) or "user:&lt;file stem&gt;" for the person's own picture.</summary>
        public string Icon = PinIcons.Default;
        public string Panel = PinText.DefaultPanel;
        /// <summary>The routine's description at pin time, for the tooltip (the routine folders are not read to draw the ribbon).</summary>
        public string Tip = "";

        /// <summary>What the button is bound to. Never a row number.</summary>
        public string Key { get { return KeyOf(Kind, Store, Id); } }

        public static string KeyOf(string kind, string store, string id) { return kind + ":" + store + "/" + id; }

        public Pin Copy() { return (Pin)MemberwiseClone(); }
    }

    public static class PinIcons
    {
        public const string Default = "play";
        public const string UserPrefix = "user:";

        /// <summary>The built-in icons, in the order the pin dialog shows them (tools/icons/make_pin_icons.py draws them).</summary>
        public static readonly string[] BuiltIn = { "play", "list", "check", "tag", "door", "ruler", "sheet", "export", "search", "brush", "warning", "star" };

        public static bool IsUser(string icon) { return icon != null && icon.StartsWith(UserPrefix, StringComparison.Ordinal); }

        /// <summary>The stem of a user picture's file names; null when it is not a safe one (letters and digits only, so it cannot leave the folder).</summary>
        public static string UserStem(string icon)
        {
            if (!IsUser(icon)) { return null; }
            string stem = icon.Substring(UserPrefix.Length);
            if (stem.Length == 0 || stem.Length > 64) { return null; }
            foreach (char c in stem) { if (!char.IsLetterOrDigit(c)) { return null; } }
            return stem;
        }

        /// <summary>An icon value that can be drawn; anything unknown becomes the default.</summary>
        public static string Clean(string icon)
        {
            if (UserStem(icon) != null) { return icon; }
            return Array.IndexOf(BuiltIn, icon) >= 0 ? icon : Default;
        }
    }

    public static class PinText
    {
        public const string DefaultPanel = "My Tools";
        public const int MaxName = 40;
        public const int MaxPanel = 30;
        private const int MaxTip = 300;
        /// <summary>The panel of BIMRadar MCP's own buttons; pins never go there.</summary>
        private const string ReservedPanel = "MCP";

        /// <summary>Null when the button name is fine.</summary>
        public static string NameProblem(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) { return "Type a name for the button."; }
            if (n.Length > MaxName) { return "The button name can have at most " + MaxName + " characters."; }
            return HasControl(n) ? "The button name must be one line of text." : null;
        }

        /// <summary>Null when the panel name is fine.</summary>
        public static string PanelProblem(string panel)
        {
            string p = (panel ?? "").Trim();
            if (p.Length == 0) { return "Pick a panel or type a new panel name."; }
            if (p.Length > MaxPanel) { return "The panel name can have at most " + MaxPanel + " characters."; }
            if (string.Equals(p, ReservedPanel, StringComparison.OrdinalIgnoreCase)) { return "\"MCP\" is BIMRadar's own panel. Pick another name."; }
            return HasControl(p) ? "The panel name must be one line of text." : null;
        }

        private static bool HasControl(string s)
        {
            foreach (char c in s) { if (char.IsControl(c)) { return true; } }
            return false;
        }

        /// <summary>A name cut to fit a button (used to prefill the dialog).</summary>
        public static string Prefill(string name)
        {
            string n = (name ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return n.Length <= MaxName ? n : n.Substring(0, MaxName).Trim();
        }

        /// <summary>Breaks a longer name into two lines at the space nearest the middle, so a large ribbon button stays narrow.</summary>
        public static string Wrap(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length <= 10) { return n; }
            int best = -1;
            for (int i = 1; i < n.Length - 1; i++)
            {
                if (n[i] == ' ' && (best < 0 || Math.Abs(i - n.Length / 2) < Math.Abs(best - n.Length / 2))) { best = i; }
            }
            return best < 0 ? n : n.Substring(0, best) + "\n" + n.Substring(best + 1);
        }

        public static string Tooltip(Pin p)
        {
            var sb = new StringBuilder();
            string d = (p.Tip ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (d.Length > 0) { sb.Append(d.Length > MaxTip ? d.Substring(0, MaxTip) + "…" : d).Append('\n'); }
            sb.Append(p.Kind == Pin.Workflow ? "Runs a pinned workflow" : "Runs a pinned routine").Append(" (").Append(p.Store).Append(" store). No AI needed.");
            return sb.ToString();
        }

        /// <summary>The pinned panels that exist, plus the default one first, for the dialog's list.</summary>
        public static List<string> PanelChoices(IEnumerable<Pin> pins)
        {
            var list = new List<string> { DefaultPanel };
            foreach (Pin p in pins)
            {
                if (!list.Exists(x => string.Equals(x, p.Panel, StringComparison.OrdinalIgnoreCase))) { list.Add(p.Panel); }
            }
            return list;
        }
    }
}
