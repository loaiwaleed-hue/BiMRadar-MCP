using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>A store that can select a clash in the host's own clash window.</summary>
    public interface IClashSelect
    {
        /// <returns>What to tell the user, or null.</returns>
        string SelectInHost(string testId, string clashId);
        /// <summary>The clash selected in the host's own window, or null (none, a group, or not known in this version).</summary>
        string SelectedInHost();
        /// <summary>Whether the user works in the host's own window; it then shows its clash in its own style.</summary>
        bool HostInFront();
    }

    /// <summary>
    /// Members of the host's own windows by name: on the object's class, its base classes, its interfaces (also when the
    /// class implements them explicitly) and, for methods, extension methods next to the class. Throws when there is none.
    /// </summary>
    public static class HostMember
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private static IEnumerable<Type> Types(object target, string name)
        {
            if (target == null) { throw new InvalidOperationException(name + ": no object to ask."); }
            for (Type t = target.GetType(); t != null; t = t.BaseType) { yield return t; }
            foreach (Type i in target.GetType().GetInterfaces()) { yield return i; }
        }

        private static PropertyInfo Property(object target, string name, bool write)
        {
            foreach (Type t in Types(target, name))
            {
                PropertyInfo p = t.GetProperty(name, Any);
                if (p != null && p.GetIndexParameters().Length == 0 && (write ? p.CanWrite : p.CanRead)) { return p; }
            }
            throw new MissingMemberException(target.GetType().Name + " has no " + (write ? "settable " : "") + "property " + name + ".");
        }

        public static object Get(object target, string name) { return Property(target, name, false).GetValue(target, null); }

        public static void Set(object target, string name, object value) { Property(target, name, true).SetValue(target, value, null); }

        public static object Call(object target, string name, object argument)
        {
            foreach (Type t in Types(target, name))
            {
                foreach (MethodInfo m in t.GetMethods(Any))
                {
                    if (m.Name == name && Takes(m, argument)) { return m.Invoke(target, new[] { argument }); }
                }
            }
            foreach (Assembly a in Types(target, name).Select(t => t.Assembly).Distinct().ToList())
            {
                foreach (Type t in TypesOf(a).Where(t => t.IsAbstract && t.IsSealed))
                {
                    foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.Name == name && !m.IsGenericMethod))
                    {
                        ParameterInfo[] p = m.GetParameters();
                        if (p.Length == 2 && p[0].ParameterType.IsInstanceOfType(target) && p[1].ParameterType.IsInstanceOfType(argument))
                        {
                            return m.Invoke(null, new[] { target, argument });
                        }
                    }
                }
            }
            throw new MissingMethodException(target.GetType().Name + " has no method " + name + ".");
        }

        private static bool Takes(MethodInfo m, object argument)
        {
            ParameterInfo[] p = m.GetParameters();
            return !m.IsGenericMethod && p.Length == 1 && p[0].ParameterType.IsInstanceOfType(argument);
        }

        private static IEnumerable<Type> TypesOf(Assembly a)
        {
            try { return a.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null); }
        }

        /// <summary>A static property of a type of any loaded assembly; null when there is none.</summary>
        public static PropertyInfo Static(string type, string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(type, false)).Where(t => t != null)
                .Select(t => t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)).FirstOrDefault(p => p != null);
        }

        /// <summary>Sets a static property of a type of any loaded assembly.</summary>
        public static void SetStatic(string type, string name, object value)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType(type, false);
                PropertyInfo p = t == null ? null : t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (p == null || !p.CanWrite) { continue; }
                p.SetValue(null, value, null);
                return;
            }
            throw new MissingMemberException(type + "." + name + " was not found.");
        }
    }
}
