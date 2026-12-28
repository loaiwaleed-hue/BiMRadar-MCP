using System;
using System.Reflection;
using System.Reflection.Emit;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Makes, at run time, a class for an interface of the host's COM library, whose types this plugin is not compiled
    /// against. Only one method does something: it reads a property of its three arguments and hands the values on.
    /// Generated code because it is called once per triangle; calls by name would take minutes.
    /// </summary>
    public static class ShapeCallback
    {
        /// <param name="contract">A public interface.</param>
        /// <param name="method">Its method with three arguments of one interface type.</param>
        /// <param name="property">The property of the arguments that is read.</param>
        /// <param name="sink">A public static method of a public class that takes three objects.</param>
        public static object Create(Type contract, string method, string property, MethodInfo sink)
        {
            AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("BIMRadar.Shapes"), AssemblyBuilderAccess.Run);
            TypeBuilder type = assembly.DefineDynamicModule("BIMRadar.Shapes").DefineType("BIMRadar.ShapeCallback", TypeAttributes.Public | TypeAttributes.Class);
            Implement(type, contract, method, property, sink);
            foreach (Type also in contract.GetInterfaces()) { Implement(type, also, method, property, sink); }
            return Activator.CreateInstance(type.CreateType());
        }

        private static void Implement(TypeBuilder type, Type contract, string method, string property, MethodInfo sink)
        {
            type.AddInterfaceImplementation(contract);
            foreach (MethodInfo m in contract.GetMethods())
            {
                ParameterInfo[] parameters = m.GetParameters();
                Type[] types = Array.ConvertAll(parameters, p => p.ParameterType);
                MethodBuilder body = type.DefineMethod(contract.Name + "." + m.Name,
                    MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot, m.ReturnType, types);
                ILGenerator il = body.GetILGenerator();
                if (m.Name == method && parameters.Length == 3 && m.ReturnType == typeof(void))
                {
                    MethodInfo get = Getter(types[0], property);
                    for (int i = 1; i <= 3; i++)
                    {
                        il.Emit(OpCodes.Ldarg, (short)i);
                        il.Emit(OpCodes.Callvirt, get);
                        if (get.ReturnType.IsValueType) { il.Emit(OpCodes.Box, get.ReturnType); }
                    }
                    il.Emit(OpCodes.Call, sink);
                }
                else if (m.ReturnType != typeof(void))
                {
                    LocalBuilder nothing = il.DeclareLocal(m.ReturnType);
                    il.Emit(OpCodes.Ldloca_S, nothing);
                    il.Emit(OpCodes.Initobj, m.ReturnType);
                    il.Emit(OpCodes.Ldloc, nothing);
                }
                il.Emit(OpCodes.Ret);
                type.DefineMethodOverride(body, m);
            }
        }

        private static MethodInfo Getter(Type type, string property)
        {
            PropertyInfo p = type.GetProperty(property);
            if (p == null) { foreach (Type t in type.GetInterfaces()) { p = p ?? t.GetProperty(property); } }
            if (p == null || p.GetGetMethod() == null) { throw new MissingMemberException(type.Name + " has no property " + property + "."); }
            return p.GetGetMethod();
        }
    }
}
