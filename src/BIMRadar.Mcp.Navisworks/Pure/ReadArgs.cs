using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Argument reading for the Navisworks read tools.</summary>
    public static class ReadArgs
    {
        public static string Text(Dictionary<string, object> args, string name, bool required)
        {
            object v;
            if (args != null && args.TryGetValue(name, out v) && v != null)
            {
                var s = v as string;
                if (s == null) { throw Bad("'" + name + "' must be a string."); }
                if (s.Length > 0) { return s; }
            }
            if (required) { throw Bad("'" + name + "' is required."); }
            return null;
        }

        /// <summary>A string, number or boolean as the text it is compared with; booleans are "Yes"/"No" like in Navisworks.</summary>
        public static string Scalar(Dictionary<string, object> args, string name)
        {
            object v;
            if (args == null || !args.TryGetValue(name, out v) || v == null) { return null; }
            if (v is string) { return (string)v; }
            if (v is bool) { return (bool)v ? "Yes" : "No"; }
            if (v is long) { return ((long)v).ToString(CultureInfo.InvariantCulture); }
            if (v is double) { return ((double)v).ToString("R", CultureInfo.InvariantCulture); }
            throw Bad("'" + name + "' must be a string, number or boolean.");
        }

        public static int Whole(Dictionary<string, object> args, string name, int fallback, int min, int max)
        {
            object v;
            if (args == null || !args.TryGetValue(name, out v) || v == null) { return fallback; }
            double d = v is long ? (long)v : v is double ? (double)v : double.NaN;
            if (d != Math.Floor(d) || d < min || d > max)
            {
                throw Bad("'" + name + "' must be a whole number between " + min + " and " + max + ".");
            }
            return (int)d;
        }

        /// <summary>A required array of strings (may be empty).</summary>
        public static IList<string> Ids(Dictionary<string, object> args, string name, int max)
        {
            object v;
            var list = args != null && args.TryGetValue(name, out v) ? v as List<object> : null;
            if (list == null) { throw Bad("'" + name + "' is required and must be an array of item ids."); }
            if (list.Count > max) { throw Bad("'" + name + "' takes at most " + max + " ids (got " + list.Count + ")."); }
            var ids = new List<string>();
            foreach (object item in list)
            {
                var s = item as string;
                if (s == null) { throw Bad("'" + name + "' must contain strings only."); }
                ids.Add(s);
            }
            return ids;
        }

        private static RpcException Bad(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }
    }
}
