using System;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>A message line is longer than the allowed maximum.</summary>
    public sealed class LineTooLongException : Exception
    {
        public LineTooLongException(int maxChars)
            : base("Message exceeds " + maxChars + " characters without a line break.")
        {
        }
    }

    /// <summary>
    /// Reads '\n'-terminated lines from a TextReader but never holds more than maxChars characters of one line:
    /// a peer that never sends a newline cannot make memory grow (unlike TextReader.ReadLine).
    /// A trailing '\r' is removed. Pure logic, no Windows or Revit dependency.
    /// </summary>
    public sealed class BoundedLineReader
    {
        private readonly TextReader _reader;
        private readonly int _maxChars;

        public BoundedLineReader(TextReader reader, int maxChars)
        {
            if (reader == null) { throw new ArgumentNullException("reader"); }
            if (maxChars < 1) { throw new ArgumentOutOfRangeException("maxChars"); }
            _reader = reader;
            _maxChars = maxChars;
        }

        /// <summary>
        /// Returns the next line, or null at end of input. A final unterminated line is returned as a line.
        /// Throws <see cref="LineTooLongException"/> as soon as the line would exceed the maximum.
        /// </summary>
        public string ReadLine()
        {
            var sb = new StringBuilder();
            while (true)
            {
                int c = _reader.Read();
                if (c < 0)
                {
                    return sb.Length == 0 ? null : Finish(sb);
                }
                if (c == '\n')
                {
                    return Finish(sb);
                }
                if (sb.Length >= _maxChars)
                {
                    throw new LineTooLongException(_maxChars);
                }
                sb.Append((char)c);
            }
        }

        private static string Finish(StringBuilder sb)
        {
            if (sb.Length > 0 && sb[sb.Length - 1] == '\r') { sb.Length--; }
            return sb.ToString();
        }
    }
}
