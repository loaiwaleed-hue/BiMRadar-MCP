using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static readonly List<KeyValuePair<string, Action>> Tests = new List<KeyValuePair<string, Action>>();

        private static void Add(string name, Action body) { Tests.Add(new KeyValuePair<string, Action>(name, body)); }

        internal static void True(bool cond, string what) { if (!cond) { throw new Exception("Assertion failed: " + what); } }

        internal static void Equal(object expected, object actual, string what)
        {
            if (!Equals(expected, actual))
            {
                throw new Exception("Assertion failed: " + what + " (expected <" + expected + ">, got <" + actual + ">)");
            }
        }

        private static int Main()
        {
            RegisterProtocol();
            RegisterSessions();
            RegisterForwarding();
            RegisterReconnect();
            RegisterMetaTools();
            RegisterMultiApp();
            RegisterClashToRevit();
            RegisterShowInRevit();
            RegisterNavisworksUpdate();
            RegisterClashRunner();
            RegisterRecipeTools();
            RegisterRetarget();
            RegisterNavisworksBundle();
            RegisterStdio();
            RegisterClaudeConfig();
            RegisterClaudeHeal();

            int failed = 0;
            foreach (var t in Tests)
            {
                try
                {
                    t.Value();
                    Console.WriteLine("PASS  " + t.Key);
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine("FAIL  " + t.Key + "\n      " + ex.Message);
                }
            }
            Console.WriteLine();
            Console.WriteLine((Tests.Count - failed) + " passed, " + failed + " failed, " + Tests.Count + " total");
            return failed == 0 ? 0 : 1;
        }
    }
}
