using System;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// The text a script writes (Output.WriteLine ...). Bounded so a runaway loop cannot fill memory; whatever does not
    /// fit is dropped and Truncated is set.
    /// </summary>
    public sealed class ScriptOutput
    {
        public const int MaxChars = 64 * 1024;

        private readonly StringBuilder _text = new StringBuilder();
        private bool _truncated;

        /// <summary>Set by the host so Output.Json can write Revit types too.</summary>
        public IValueConverter Converter { get; set; }

        public bool Truncated { get { return _truncated; } }
        public int Length { get { return _text.Length; } }

        public string Text { get { return _text.ToString(); } }

        public void Write(object value)
        {
            Append(value == null ? "" : System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
        }

        public void Write(string text) { Append(text ?? ""); }

        public void WriteLine() { Append("\n"); }

        public void WriteLine(object value)
        {
            Write(value);
            Append("\n");
        }

        public void WriteLine(string text)
        {
            Append(text ?? "");
            Append("\n");
        }

        public void WriteLine(string format, params object[] args)
        {
            string line;
            try { line = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args); }
            catch (FormatException) { line = format; }
            Append(line);
            Append("\n");
        }

        /// <summary>Writes the value as one line of JSON (numbers, strings, lists, dictionaries; other objects as text).</summary>
        public void Json(object value)
        {
            ShapedValue shaped = ResultShaper.Shape(value, Converter, null);
            Append(BIMRadar.Mcp.Shared.Json.Serialize(shaped.Value));
            Append("\n");
        }

        private void Append(string s)
        {
            if (_truncated) { return; }
            int room = MaxChars - _text.Length;
            if (s.Length <= room) { _text.Append(s); return; }
            if (room > 0) { _text.Append(s, 0, room); }
            _truncated = true;
        }
    }
}
