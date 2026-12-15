using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Thrown when text is not valid JSON.</summary>
    public sealed class JsonParseException : Exception
    {
        public JsonParseException(string message) : base(message) { }
    }

    /// <summary>
    /// Small dependency-free JSON reader/writer, identical on net48, net8 and net10.
    /// Values are plain CLR objects: null, bool, string, long, double,
    /// Dictionary&lt;string, object&gt; (object) and List&lt;object&gt; (array).
    /// Written compactly on one line, so a value is safe as one newline-delimited message.
    /// </summary>
    public static class Json
    {
        private const int MaxDepth = 64;

        public static object Parse(string text)
        {
            if (text == null) { throw new JsonParseException("Input is null."); }
            var p = new Parser(text);
            p.SkipWhitespace();
            object value = p.ParseValue(0);
            p.SkipWhitespace();
            if (!p.AtEnd) { throw p.Fail("Unexpected trailing characters"); }
            return value;
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value, 0);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ writer

        private static void Write(StringBuilder sb, object v, int depth)
        {
            if (depth > MaxDepth) { throw new InvalidOperationException("JSON nesting too deep."); }
            if (v == null) { sb.Append("null"); return; }

            string s = v as string;
            if (s != null) { WriteString(sb, s); return; }

            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is long || v is int || v is short || v is byte || v is sbyte || v is ushort || v is uint || v is ulong)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            if (v is double || v is float || v is decimal)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (v is Enum) { WriteString(sb, v.ToString()); return; }
            if (v is DateTime) { WriteString(sb, ((DateTime)v).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)); return; }

            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) { sb.Append(','); }
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(':');
                    Write(sb, kv.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }

            var seq = v as IEnumerable;
            if (seq != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in seq)
                {
                    if (!first) { sb.Append(','); }
                    first = false;
                    Write(sb, item, depth + 1);
                }
                sb.Append(']');
                return;
            }

            WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        // ------------------------------------------------------------------ parser

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;

            internal Parser(string s) { _s = s; }

            internal bool AtEnd { get { return _i >= _s.Length; } }

            internal JsonParseException Fail(string what)
            {
                return new JsonParseException(what + " at position " + _i + ".");
            }

            internal void SkipWhitespace()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\r' || _s[_i] == '\n')) { _i++; }
            }

            internal object ParseValue(int depth)
            {
                if (depth > MaxDepth) { throw Fail("Nesting too deep"); }
                if (AtEnd) { throw Fail("Unexpected end of input"); }
                char c = _s[_i];
                switch (c)
                {
                    case '{': return ParseObject(depth);
                    case '[': return ParseArray(depth);
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) { return ParseNumber(); }
                        throw Fail("Unexpected character '" + c + "'");
                }
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) { throw Fail("Invalid literal"); }
                _i += word.Length;
            }

            private object ParseObject(int depth)
            {
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                _i++; // {
                SkipWhitespace();
                if (!AtEnd && _s[_i] == '}') { _i++; return result; }
                while (true)
                {
                    SkipWhitespace();
                    if (AtEnd || _s[_i] != '"') { throw Fail("Expected a property name"); }
                    string key = ParseString();
                    SkipWhitespace();
                    if (AtEnd || _s[_i] != ':') { throw Fail("Expected ':'"); }
                    _i++;
                    SkipWhitespace();
                    result[key] = ParseValue(depth + 1);
                    SkipWhitespace();
                    if (AtEnd) { throw Fail("Unterminated object"); }
                    if (_s[_i] == ',') { _i++; continue; }
                    if (_s[_i] == '}') { _i++; return result; }
                    throw Fail("Expected ',' or '}'");
                }
            }

            private object ParseArray(int depth)
            {
                var result = new List<object>();
                _i++; // [
                SkipWhitespace();
                if (!AtEnd && _s[_i] == ']') { _i++; return result; }
                while (true)
                {
                    SkipWhitespace();
                    result.Add(ParseValue(depth + 1));
                    SkipWhitespace();
                    if (AtEnd) { throw Fail("Unterminated array"); }
                    if (_s[_i] == ',') { _i++; continue; }
                    if (_s[_i] == ']') { _i++; return result; }
                    throw Fail("Expected ',' or ']'");
                }
            }

            private string ParseString()
            {
                var sb = new StringBuilder();
                _i++; // opening quote
                while (true)
                {
                    if (AtEnd) { throw Fail("Unterminated string"); }
                    char c = _s[_i++];
                    if (c == '"') { return sb.ToString(); }
                    if (c < 0x20) { throw Fail("Control character in string"); }
                    if (c != '\\') { sb.Append(c); continue; }

                    if (AtEnd) { throw Fail("Unterminated escape"); }
                    char e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) { throw Fail("Bad \\u escape"); }
                            int code;
                            if (!int.TryParse(_s.Substring(_i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                            {
                                throw Fail("Bad \\u escape");
                            }
                            sb.Append((char)code);
                            _i += 4;
                            break;
                        default: throw Fail("Bad escape '\\" + e + "'");
                    }
                }
            }

            private object ParseNumber()
            {
                int start = _i;
                if (_s[_i] == '-') { _i++; }
                bool isFloat = false;
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (c >= '0' && c <= '9') { _i++; }
                    else if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { isFloat = true; _i++; }
                    else { break; }
                }
                string text = _s.Substring(start, _i - start);
                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) { return l; }
                }
                double d;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { return d; }
                throw Fail("Invalid number '" + text + "'");
            }
        }
    }
}
