using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>Real files, with one step made to fail.</summary>
        private sealed class FailingFiles : NwcFiles
        {
            public string Fail;
            public bool Half;       // the failed write over the target leaves half a file
            public bool NoRestore;  // and the old file cannot be written back
            private int _writes;

            internal override void Copy(string from, string to) { if (Fail == "backup") { throw new IOException("disk full"); } base.Copy(from, to); }
            internal override void Move(string from, string to) { if (Fail == "move") { throw new IOException("no"); } base.Move(from, to); }
            internal override void Delete(string path) { if (Fail == "delete") { throw new IOException("no"); } base.Delete(path); }
            internal override void DeleteFolder(string path) { if (Fail == "folder") { throw new IOException("no"); } base.DeleteFolder(path); }
            internal override void WriteOver(string from, string to)
            {
                _writes++;
                if (Fail == "write" && _writes == 1)
                {
                    if (Half) { File.WriteAllText(to, "ha"); }
                    throw new IOException("network gone");
                }
                if (NoRestore && _writes == 2) { throw new IOException("still gone"); }
                base.WriteOver(from, to);
            }
        }

        private static void RegisterNwcUpdate()
        {
            Add("NWC settings: kept per model, a new one is what the button always used, damaged values are ignored", () =>
            {
                string folder = Path.Combine(Path.GetTempPath(), "bimradar-nwcset-" + Guid.NewGuid().ToString("N"));
                string path = Path.Combine(folder, "m.json");
                try
                {
                    MatrixRecent r = MatrixRecent.Load(path, "a.rvt");
                    Dictionary<string, object> args = NwcRules.ExportArguments("T", "x.nwc", null, false, r.Nwc);
                    Equal("shared all True False", args["coordinates"] + " " + args["parameters"] + " " + args["convert_properties"] + " " + args["parts"], "defaults");
                    r.Nwc = new NwcSettings { SharedCoordinates = false, Parts = true, Parameters = "elements", Faceting = 2.5 };
                    r.SaveNwc(path, "a.rvt");
                    NwcSettings back = MatrixRecent.Load(path, "a.rvt").Nwc;
                    True(!back.SharedCoordinates && back.Parts && back.Urls, "flags");
                    Equal("elements 2.5", back.Parameters + " " + back.Faceting.ToString(System.Globalization.CultureInfo.InvariantCulture), "values");
                    True(MatrixRecent.Load(path, "b.rvt").Nwc.SharedCoordinates, "another model keeps its own");
                    var bad = NwcSettings.FromJson(new Dictionary<string, object> { { "parameters", "some" }, { "faceting_factor", "x" }, { "parts", "yes" } });
                    True(bad.Parameters == "all" && bad.Faceting == 1 && !bad.Parts, "damaged");
                    Equal(10.0, NwcSettings.Clamp(500), "clamped");
                }
                finally { if (Directory.Exists(folder)) { Directory.Delete(folder, true); } }
            });

            Add("nwc replace: each step that fails keeps the old file, or says where it is", () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "bimradar-nwc-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, "a.nwc"), backup = target + ".1.bak";
                Func<string, string> export = folder =>
                {
                    Directory.CreateDirectory(folder);
                    string f = Path.Combine(folder, "a.nwc");
                    File.WriteAllText(f, "new content");
                    return f;
                };
                Func<FailingFiles, Func<string, string>, NwcResult> run = (files, how) =>
                {
                    File.WriteAllText(target, "old");
                    File.Delete(backup);
                    return NwcReplace.Run(files, target, how, "1");
                };
                Action<string> only = what => Equal(what, string.Join(",", Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).OrderBy(n => n)), "left in the folder");

                NwcResult r = run(new FailingFiles(), export);
                True(r.Done && File.ReadAllText(target) == "new content", r.Message);
                only("a.nwc");

                r = run(new FailingFiles(), folder => { export(folder); throw new InvalidOperationException("exporter broke"); });
                True(!r.Done && r.Message.Contains("old file is unchanged") && r.Message.Contains("exporter broke"), r.Message);
                Equal("old", File.ReadAllText(target), "export failed");
                only("a.nwc");

                r = run(new FailingFiles(), folder => Path.Combine(folder, "a.nwc"));
                True(!r.Done && r.Message.Contains("wrote no file"), r.Message);

                foreach (var files in new[] { new FailingFiles { Fail = "backup" }, new FailingFiles { Fail = "write" }, new FailingFiles { Fail = "write", Half = true } })
                {
                    r = run(files, export);
                    True(!r.Done, r.Message);
                    Equal("old", File.ReadAllText(target), files.Fail + " " + files.Half);
                    only("a.nwc");
                }

                r = run(new FailingFiles { Fail = "write", Half = true, NoRestore = true }, export);
                True(!r.Done && r.Message.Contains(backup), r.Message);
                Equal("old", File.ReadAllText(backup), "the backup is kept");

                foreach (string fail in new[] { "delete", "folder" })
                {
                    r = run(new FailingFiles { Fail = fail }, export);
                    True(r.Done && File.ReadAllText(target) == "new content", fail + ": " + r.Message);
                    foreach (string d in Directory.GetDirectories(dir)) { Directory.Delete(d, true); }
                }

                File.Delete(backup);
                File.Delete(target);
                r = NwcReplace.Run(new FailingFiles { Fail = "move" }, target, export, "1");
                True(!r.Done && !File.Exists(target), r.Message);
                r = NwcReplace.Run(new NwcFiles(), target, export, "1");
                True(r.Done && File.ReadAllText(target) == "new content", "a new file: " + r.Message);
                only("a.nwc");
                Directory.Delete(dir, true);
            });

            Add("nwc replace: a file that is held is not exported over", () =>
            {
                string target = Path.GetTempFileName();
                int exports = 0;
                using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    NwcResult r = NwcReplace.Run(new NwcFiles(), target, f => { exports++; return null; }, "1");
                    True(!r.Done && r.Message.Contains("Close NWC/NWD files on load") && r.Message.Contains("restart Navisworks once"), r.Message);
                }
                Equal(0, exports, "not started");
                File.Delete(target);
            });

            Add("nwc rules: when to choose, when to ask, what is not filled, what is exported", () =>
            {
                var r = new MatrixRecent();
                Func<string, bool> yes = s => true, no = s => false;
                Equal(NwcAsk.FirstTime, NwcRules.WhetherToChoose(r, yes, yes), "first");
                r.NwcFile = Path.Combine(Path.GetTempPath(), "a.nwc");
                Equal(NwcAsk.No, NwcRules.WhetherToChoose(r, no, yes), "whole model needs no view");
                Equal(NwcAsk.FolderGone, NwcRules.WhetherToChoose(r, yes, no), "folder");
                r.NwcView = "uid";
                r.NwcViewName = "Export";
                Equal(NwcAsk.ViewGone, NwcRules.WhetherToChoose(r, no, yes), "view");
                True(NwcRules.WhyText(NwcAsk.ViewGone, r).Contains("'Export'"), "names it");

                True(NwcRules.MustConfirm(r, r.NwcFile, true), "first replace");
                True(!NwcRules.MustConfirm(r, r.NwcFile, false), "a new file");
                r.NwcConfirmed = r.NwcFile.ToUpperInvariant();
                True(!NwcRules.MustConfirm(r, r.NwcFile, true), "only once");
                True(NwcRules.MustConfirm(r, r.NwcFile + "2", true), "another file is asked about again");
                True(NwcRules.ConfirmText("X.nwc", new DateTime(2026, 1, 2, 13, 4, 0)).Contains("X.nwc\nLast changed: 2026-01-02 13:04"), "path and date");

                Equal(2, NwcRules.NotFilled(new[] { new KeyValuePair<string, string>("A", "A"), new KeyValuePair<string, string>(null, "B"), new KeyValuePair<string, string>("C", "D") }), "not filled");

                Dictionary<string, object> args = NwcRules.ExportArguments("T", r.NwcFile, null);
                Equal("dry_run,file_name,folder,scope", string.Join(",", args.Keys.OrderBy(k => k)), "no setting of its own");
                Equal("model", args["scope"], "model");
                args = NwcRules.ExportArguments("T", r.NwcFile, 12);
                Equal("view 12 a.nwc False", args["scope"] + " " + args["view_id"] + " " + args["file_name"] + " " + args["dry_run"], "view");
            });

            Add("nwc choices: kept per model beside the matrix choices; an old file still loads", () =>
            {
                string path = Path.Combine(Path.GetTempPath(), "bimradar-recent-" + Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(path, "{\"a.rvt\":{\"file\":\"m.xlsx\",\"sheet\":\"S\",\"grid\":true,\"parameter\":\"P\",\"types\":false,\"disciplines\":null}}");
                MatrixRecent old = MatrixRecent.Load(path, "a.rvt");
                True(old.File == "m.xlsx" && old.NwcFile == null && old.NwcView == null, "old file");
                MatrixRecent stale = MatrixRecent.Load(path, "a.rvt");
                new MatrixRecent { NwcFile = "n.nwc", NwcView = "u", NwcViewName = "V", NwcConfirmed = "n.nwc" }.SaveNwc(path, "a.rvt");
                stale.Parameter = "Q";
                stale.Save(path, "a.rvt"); // a window that was opened before the choice
                MatrixRecent r = MatrixRecent.Load(path, "a.rvt");
                Equal("m.xlsx Q False n.nwc u V n.nwc", r.File + " " + r.Parameter + " " + r.OnTypes + " " + r.NwcFile + " " + r.NwcView + " " + r.NwcViewName + " " + r.NwcConfirmed, "both");
                File.Delete(path);
            });
        }
    }
}
