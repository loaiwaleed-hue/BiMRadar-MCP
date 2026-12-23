using System;
using System.Collections.Generic;
using System.Reflection;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Remembers what was already reported, so that a missing member is logged once, not once per clash.</summary>
    public sealed class OnceOnly
    {
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>True the first time a key is given.</summary>
        public bool First(string key)
        {
            lock (_seen) { return _seen.Add(key ?? ""); }
        }
    }

    /// <summary>The comments of a result cannot be read in this version. Never shown as "no comments".</summary>
    public sealed class CommentsUnavailableException : Exception
    {
        public CommentsUnavailableException(string message) : base(message) { }
    }

    /// <summary>
    /// Reads a property by name, for members whose exact type in the installed API is not certain (a compiled
    /// call to "DateTime? CreationDate" fails when the real property is a plain DateTime).
    /// </summary>
    public static class LooseMember
    {
        /// <summary>False when the object has no such readable property or reading it failed.</summary>
        public static bool TryRead(object target, string name, out object value, out string problem)
        {
            value = null;
            problem = null;
            if (target == null) { problem = "no object"; return false; }
            try
            {
                // Looked up one by one: GetProperty(name) throws when a derived class hides a base property.
                for (Type type = target.GetType(); type != null; type = type.BaseType)
                {
                    PropertyInfo property = null;
                    foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (p.Name == name && p.CanRead && p.GetIndexParameters().Length == 0) { property = p; break; }
                    }
                    if (property == null) { continue; }
                    value = property.GetValue(target, null);
                    return true;
                }
                problem = target.GetType().Name + " has no property " + name;
                return false;
            }
            catch (Exception ex)
            {
                var invocation = ex as TargetInvocationException;
                Exception cause = invocation != null && invocation.InnerException != null ? invocation.InnerException : ex;
                problem = name + ": " + cause.GetType().Name + ": " + cause.Message;
                return false;
            }
        }

        /// <summary>A DateTime or DateTime? property (both box to DateTime or null); null when it is something else.</summary>
        public static DateTime? AsDate(object value)
        {
            return value is DateTime ? (DateTime?)(DateTime)value : null;
        }
    }
}
