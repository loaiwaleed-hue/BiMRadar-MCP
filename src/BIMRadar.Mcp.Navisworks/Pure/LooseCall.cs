using System;
using System.Reflection;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Calls a method or sets a property by name. Used for the few host members the Clashes panel needs whose exact
    /// signatures are not verified: a wrong guess then gives one readable message, not a MissingMethodException in a
    /// half-loaded class.
    /// </summary>
    public static class LooseCall
    {
        /// <summary>The first public method of this name whose parameters accept the arguments. Throws when there is none.</summary>
        public static object Invoke(object target, string name, params object[] args)
        {
            if (target == null) { throw new InvalidOperationException(name + ": no object to call it on."); }
            foreach (MethodInfo method in target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.Name != name || !Accepts(method.GetParameters(), args)) { continue; }
                try { return method.Invoke(target, args); }
                catch (TargetInvocationException ex)
                {
                    throw new InvalidOperationException(name + " failed: " + (ex.InnerException ?? ex).Message, ex.InnerException);
                }
            }
            throw new MissingMethodException(target.GetType().Name + " has no method " + name + " taking these arguments.");
        }

        private static bool Accepts(ParameterInfo[] parameters, object[] args)
        {
            if (parameters.Length != args.Length) { return false; }
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == null ? parameters[i].ParameterType.IsValueType : !parameters[i].ParameterType.IsInstanceOfType(args[i])) { return false; }
            }
            return true;
        }

        public static void Set(object target, string name, object value)
        {
            if (target == null) { throw new InvalidOperationException(name + ": no object to set it on."); }
            PropertyInfo property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || !property.CanWrite) { throw new MissingMethodException(target.GetType().Name + " has no settable property " + name + "."); }
            property.SetValue(target, value, null);
        }

        public static object Get(object target, string name)
        {
            object value;
            string problem;
            if (!LooseMember.TryRead(target, name, out value, out problem)) { throw new MissingMethodException(problem); }
            return value;
        }
    }
}
