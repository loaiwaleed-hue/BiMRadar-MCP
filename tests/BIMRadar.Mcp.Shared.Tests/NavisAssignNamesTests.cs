using System.Collections.Generic;
using System.IO;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static ClashRulesPlaces NamePlaces(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "model"));
            return new ClashRulesPlaces
            {
                DocumentFile = Path.Combine(root, "model", "Tower.nwf"), PersonalFolder = Path.Combine(root, "personal"),
                TempFolder = Path.Combine(root, "temp")
            };
        }

        private static void RegisterAssignNames()
        {
            Add("assign names: trimmed, once each ignoring case, alphabetical, capped", () =>
            {
                var list = new AssignNameList();
                True(list.Add("  Zed ") && list.Add("amy") && list.Add("AMY") && list.Add("   ") && list.Add(null), "added");
                Equal("amy,Zed", string.Join(",", list.Names), "order");
                list.Add(new string('x', 500));
                Equal(AssignNameList.MaxName, list.Names[1].Length, "cut");
                for (int i = 0; list.Names.Count < AssignNameList.MaxNames; i++) { list.Add("n" + i); }
                True(!list.Add("one more") && list.Add("AMY"), "full, known names still fine");
                True(list.Remove(" zed ") && !list.Remove("zed"), "removed ignoring case");
            });

            Add("assign names: departments then saved names; remember and forget keep the file safe", () =>
            {
                string root = TempDir();
                try
                {
                    ClashRulesPlaces places = NamePlaces(root);
                    var disciplines = new DisciplineStore(places);
                    disciplines.Save(disciplines.Load(), Disc("a.nwc", "Structure", "b.nwc", "Arch"));
                    var memory = new MatrixMemory();
                    memory.Disciplines = new List<string> { "arch", "Plumbing" };
                    Equal(null, memory.Save(places), "memory");
                    Equal("Plumbing", MatrixMemory.Load(places).Disciplines[1], "kept");

                    Equal(null, AssignNames.Remember(places, " Sam "), "remembered");
                    Equal(null, AssignNames.Remember(places, "ARCH"), "a department is not saved");
                    Equal(null, AssignNames.Remember(places, "  "), "empty is ignored");
                    Equal("Arch,Structure,Plumbing,Sam", string.Join(",", AssignNames.Offered(places)), "offered");
                    Equal("Sam", string.Join(",", AssignNames.Removable(places)), "removable");

                    var store = new AssignNamesStore(places);
                    AssignNamesFile stale = store.Load();
                    Equal(null, AssignNames.Remember(places, "Kim"), "second");
                    True(File.Exists(stale.Path + ".bak"), "backup");
                    stale.List.Add("Lee");
                    Throws<ClashRulesException>(() => store.Save(stale));
                    Equal(null, AssignNames.Forget(places, "kim"), "forgotten");
                    Equal("Sam", string.Join(",", store.Load().List.Names), "one left");

                    File.WriteAllText(stale.Path, "{ broken");
                    True(AssignNames.Remember(places, "Lee") != null && AssignNames.Forget(places, "Sam") != null, "problem told");
                    Equal("{ broken", File.ReadAllText(stale.Path), "a damaged file is never replaced");
                    Equal("Arch,Structure,Plumbing", string.Join(",", AssignNames.Offered(places)), "departments still offered");

                    File.WriteAllText(stale.Path, new string(' ', 1100 * 1024));
                    True(AssignNames.Remember(places, "Lee").Contains("larger"), "size limit");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("assign names: a model that was never saved gives a problem text, no exception", () =>
            {
                var places = new ClashRulesPlaces();
                True(AssignNames.Remember(places, "Sam").Contains("save the Navisworks file"), "told");
                Equal(0, AssignNames.Offered(places).Count, "nothing");
            });
        }
    }
}
