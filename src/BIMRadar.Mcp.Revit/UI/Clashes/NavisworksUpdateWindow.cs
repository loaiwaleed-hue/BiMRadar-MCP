using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using Visibility = System.Windows.Visibility;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>
    /// 'Update Navisworks': exports the NWC over the same file with export_nwc and has the open Navisworks load it. The
    /// export runs on Revit's thread with no window of ours open; waiting for Navisworks runs in the background behind a
    /// window that does not block Revit. The logic is in src/Shared/Client.
    /// </summary>
    internal static class NavisworksUpdateWindow
    {
        private const string Caption = "BIMRadar Update Navisworks";

        internal sealed class Job
        {
            internal Document Document;
            internal string Target;
            internal long? ViewId;
            internal bool Links;
            internal NwcSettings Settings;
        }

        internal sealed class RevitLog : ILog
        {
            public void Info(string message) { Logger.Info(Host.LastRoute, message); }
            public void Error(string message) { Logger.Error(Host.LastRoute, message); }
        }

        private static Window _window;
        internal static bool Waiting; // Navisworks has not answered yet

        /// <summary>The panel button: everything, in one go. API context only. Never throws.</summary>
        internal static void Start(UIApplication app)
        {
            Job job = Prepare(app, RoutineRunFlow.OwnerHandle(app));
            if (job != null) { Run(app, job); }
        }

        /// <summary>Chooses another NWC file or view; exports nothing. API context only. Never throws.</summary>
        internal static void Change(UIApplication app, IntPtr owner)
        {
            try
            {
                Document doc = OpenProject(app);
                if (doc == null) { return; }
                MatrixRecent recent = MatrixRecent.Load(MatrixRecent.DefaultPath(), KeyOf(doc));
                Choose(doc, owner, recent);
            }
            catch (Exception ex) { Report(ex); }
        }

        /// <summary>All questions, asked before anything is written. Null to do nothing. API context only. Never throws.</summary>
        internal static Job Prepare(UIApplication app, IntPtr owner)
        {
            try
            {
                Document doc = OpenProject(app);
                if (doc == null) { return null; }
                if (Waiting)
                {
                    TaskDialog.Show(Caption, "The last update is still waiting for Navisworks. Look at Navisworks first.");
                    return null;
                }
                string key = KeyOf(doc);
                MatrixRecent recent = MatrixRecent.Load(MatrixRecent.DefaultPath(), key);
                NwcAsk why = NwcRules.WhetherToChoose(recent, id => View(doc, id) != null, Directory.Exists);
                if (why != NwcAsk.No)
                {
                    if (NwcRules.WhyText(why, recent) != null) { TaskDialog.Show(Caption, NwcRules.WhyText(why, recent)); }
                    if (!Choose(doc, owner, recent)) { return null; }
                }
                string target = recent.NwcFile;
                string blocked = NwcReplace.Blocked(new NwcFiles(), target);
                if (blocked != null) { TaskDialog.Show(Caption, blocked); return null; }
                if (NwcRules.MustConfirm(recent, target, File.Exists(target)))
                {
                    var ask = new TaskDialog(Caption)
                    {
                        MainInstruction = "Replace this file?", MainContent = NwcRules.ConfirmText(target, File.GetLastWriteTime(target)),
                        CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No
                    };
                    if (ask.Show() != TaskDialogResult.Yes) { return null; }
                    recent.NwcConfirmed = target;
                    Save(recent, key);
                }
                var job = new Job { Document = doc, Target = target, Links = recent.NwcLinks && LinkCount(doc) > 0, Settings = recent.Nwc };
                if (recent.NwcView != null) { job.ViewId = ElementResolver.ValueOf(View(doc, recent.NwcView).Id); }
                return job;
            }
            catch (Exception ex) { Report(ex); return null; }
        }

        /// <summary>The export, then Navisworks. API context only, with no modal window of ours open. Never throws.</summary>
        internal static void Run(UIApplication app, Job job)
        {
            try
            {
                NwcResult result = Export(app, job);
                if (!result.Done) { TaskDialog.Show(Caption, result.Message); return; }
                ShowProgress(RoutineRunFlow.OwnerHandle(app), job.Target, result.Message);
            }
            catch (Exception ex) { Report(ex); }
        }

        /// <summary>The export over the same file. API context only, with no modal window of ours open.</summary>
        internal static NwcResult Export(UIApplication app, Job job)
        {
            if (app.ActiveUIDocument == null || !app.ActiveUIDocument.Document.Equals(job.Document))
            {
                return new NwcResult { Message = "Another model is in front now. Nothing was exported." };
            }
            NwcResult result;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                result = NwcReplace.Run(new NwcFiles(), job.Target, folder =>
                {
                    var reply = (Dictionary<string, object>)ToolRegistry.Find("export_nwc").Run(app, NwcRules.ExportArguments(folder, job.Target, job.ViewId, job.Links, job.Settings));
                    return (string)reply["path"];
                }, Guid.NewGuid().ToString("N").Substring(0, 8));
            }
            finally { Mouse.OverrideCursor = null; }
            SafetyService.Audit(job.Document.Title, "update_navisworks", new Dictionary<string, object> { { "path", job.Target } }, false,
                result.Done ? "applied" : "failed", result.Message, null);
            return result;
        }

        // ------------------------------------------------------------------ choosing

        /// <summary>Linked Revit models that are loaded and placed.</summary>
        internal static int LinkCount(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().Count(l => l.GetLinkDocument() != null);
        }

        /// <summary>Null when the model has no loaded links.</summary>
        internal static CheckBox LinksBox(Document doc)
        {
            int links = LinkCount(doc);
            if (links == 0) { return null; }
            return new CheckBox
            {
                Content = "Include linked models (" + links + ")", IsChecked = MatrixRecent.Load(MatrixRecent.DefaultPath(), KeyOf(doc)).NwcLinks,
                ToolTip = "Leave it off when the linked models are in Navisworks as files of their own: every clash would count twice", Margin = new Thickness(0, 0, 0, 8)
            };
        }

        internal static void SaveLinks(Document doc, bool links)
        {
            MatrixRecent recent = MatrixRecent.Load(MatrixRecent.DefaultPath(), KeyOf(doc));
            if (recent.NwcLinks == links) { return; }
            recent.NwcLinks = links;
            Save(recent, KeyOf(doc));
        }

        private static Document OpenProject(UIApplication app)
        {
            if (app.ActiveUIDocument != null && !app.ActiveUIDocument.Document.IsFamilyDocument) { return app.ActiveUIDocument.Document; }
            TaskDialog.Show(Caption, "Open a project first.");
            return null;
        }

        private static string KeyOf(Document doc) { return string.IsNullOrEmpty(doc.PathName) ? doc.Title : doc.PathName; }

        private static View3D View(Document doc, string uniqueId)
        {
            var view = doc.GetElement(uniqueId) as View3D;
            return view == null || view.IsTemplate ? null : view;
        }

        private static void Save(MatrixRecent recent, string key)
        {
            try { recent.SaveNwc(MatrixRecent.DefaultPath(), key); }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "NWC choice not saved: " + ex.Message); }
        }

        private sealed class ViewItem
        {
            internal View3D View;
            public override string ToString() { return View == null ? "Whole model" : "3D view: " + View.Name; }
        }

        /// <summary>The NWC file, what to export and how: one window. False when cancelled. Changes <paramref name="recent"/> and saves it.</summary>
        private static bool Choose(Document doc, IntPtr owner, MatrixRecent recent)
        {
            string target = recent.NwcFile != null && Directory.Exists(Path.GetDirectoryName(recent.NwcFile)) ? recent.NwcFile : null;
            // Nothing chosen before: the file first, there is nothing to set without it.
            if (target == null && (target = PickFile(doc, recent.NwcFile)) == null) { return false; }

            var list = new ComboBox { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 4, 0, 8), MaxDropDownHeight = 420 };
            list.Items.Add(new ViewItem());
            foreach (View3D v in new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().Where(v => !v.IsTemplate).OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                list.Items.Add(new ViewItem { View = v });
            }
            List<ViewItem> items = list.Items.Cast<ViewItem>().ToList();
            int start = items.FindIndex(i => i.View != null && i.View.UniqueId == recent.NwcView);
            // Nothing chosen before: the view made for this, when the model has one.
            if (start < 0 && recent.NwcFile == null) { start = items.FindIndex(i => i.View != null && i.View.Name.IndexOf("navis", StringComparison.OrdinalIgnoreCase) >= 0); }
            list.SelectedIndex = Math.Max(0, start);

            var window = new Window { Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize };
            UiTheme.StyleWindow(window, owner, "NWC settings");

            var path = new TextBlock { Text = target, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Button other = UiTheme.MakeButton("Change\u2026", false, 80);
            other.Click += (s, e) =>
            {
                try
                {
                    string picked = PickFile(doc, target);
                    if (picked != null) { path.Text = target = picked; }
                }
                catch (Exception ex) { Report(ex); }
            };
            var file = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
            DockPanel.SetDock(other, Dock.Right);
            file.Children.Add(other);
            file.Children.Add(path);

            NwcSettings saved = recent.Nwc;
            CheckBox shared = Box("Shared coordinates (off: internal)", saved.SharedCoordinates);
            CheckBox properties = Box("Convert element properties", saved.ConvertProperties);
            CheckBox levels = Box("Divide the file into levels", saved.DivideByLevel);
            CheckBox roomGeometry = Box("Export room geometry", saved.RoomGeometry);
            CheckBox roomAttribute = Box("Room as an attribute of its elements", saved.RoomAsAttribute);
            CheckBox parts = Box("Export construction parts", saved.Parts);
            CheckBox urls = Box("Export URLs", saved.Urls);
            CheckBox materials = Box("Find missing materials", saved.MissingMaterials);
            CheckBox lights = Box("Convert lights", saved.Lights);
            CheckBox cad = Box("Convert linked CAD formats", saved.CadFormats);
            CheckBox links = LinksBox(doc);

            var parameters = new ComboBox { Width = 200, Padding = new Thickness(6, 3, 6, 3) };
            foreach (string name in new[] { "All", "Elements", "None" }) { parameters.Items.Add(name); }
            parameters.SelectedIndex = saved.Parameters == "none" ? 2 : saved.Parameters == "elements" ? 1 : 0;
            var faceting = UiTheme.MakeBox(false, false);
            faceting.Width = 80;
            faceting.Text = saved.Faceting.ToString(CultureInfo.CurrentCulture);
            faceting.ToolTip = "0.1 to 10. Higher: curved surfaces are smoother and the file is larger.";

            var all = new StackPanel { Margin = new Thickness(14) };
            all.Children.Add(UiTheme.Label("NWC file"));
            all.Children.Add(file);
            all.Children.Add(UiTheme.Label("What to export"));
            all.Children.Add(list);
            var boxes = new[] { shared, properties, levels, roomGeometry, roomAttribute, parts, urls, materials, lights, cad };
            foreach (CheckBox box in boxes) { all.Children.Add(box); }
            if (links != null) { all.Children.Add(links); }
            all.Children.Add(Row("Parameters", parameters));
            all.Children.Add(Row("Faceting factor", faceting));
            all.Children.Add(new TextBlock { Text = "Saved for this model and used by every 'Update Navisworks'. Element ids are always written.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 6, 0, 10) });

            Button ok = UiTheme.MakeButton("Save", true, 90);
            ok.IsDefault = true;
            ok.Click += (s, e) => window.DialogResult = true;
            Button cancel = UiTheme.MakeButton("Cancel", false, 90);
            cancel.IsCancel = true;
            var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            all.Children.Add(buttons);
            window.Content = all;
            if (window.ShowDialog() != true) { return false; }

            View3D view = ((ViewItem)list.SelectedItem).View;
            if (links != null) { recent.NwcLinks = links.IsChecked == true; }
            double factor;
            if (!double.TryParse(faceting.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out factor)) { factor = saved.Faceting; }
            recent.Nwc = new NwcSettings
            {
                SharedCoordinates = shared.IsChecked == true, ConvertProperties = properties.IsChecked == true, DivideByLevel = levels.IsChecked == true,
                RoomGeometry = roomGeometry.IsChecked == true, RoomAsAttribute = roomAttribute.IsChecked == true, Parts = parts.IsChecked == true,
                Urls = urls.IsChecked == true, MissingMaterials = materials.IsChecked == true, Lights = lights.IsChecked == true, CadFormats = cad.IsChecked == true,
                Parameters = new[] { "all", "elements", "none" }[Math.Max(0, parameters.SelectedIndex)], Faceting = NwcSettings.Clamp(factor)
            };
            recent.NwcFile = target;
            recent.NwcView = view == null ? null : view.UniqueId;
            recent.NwcViewName = view == null ? null : view.Name;
            Save(recent, KeyOf(doc));
            return true;
        }

        /// <summary>Null when cancelled.</summary>
        private static string PickFile(Document doc, string before)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "NWC file to export over (an existing one, or a new name)", Filter = "Navisworks cache (*.nwc)|*.nwc", DefaultExt = ".nwc",
                OverwritePrompt = false, // asked by us, once, with the date
                FileName = ExportPlanner.SanitizeFileName(doc.Title, "model") + ".nwc"
            };
            if (before != null && Directory.Exists(Path.GetDirectoryName(before)))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(before);
                dialog.FileName = Path.GetFileName(before);
            }
            return dialog.ShowDialog() == true ? Path.GetFullPath(dialog.FileName) : null;
        }

        private static CheckBox Box(string text, bool on) { return new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 0, 0, 5) }; }

        private static DockPanel Row(string label, FrameworkElement control)
        {
            var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 4, 0, 0) };
            row.Children.Add(new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(control);
            return row;
        }

        // ------------------------------------------------------------------ Navisworks

        private static void ShowProgress(IntPtr owner, string path, string exported)
        {
            if (_window != null) { _window.Close(); }
            var window = new Window { Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize };
            UiTheme.StyleWindow(window, owner, Caption);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
            var bar = new ProgressBar { IsIndeterminate = true, Height = 8, Margin = new Thickness(0, 10, 0, 0) };
            var choices = new ListBox { Margin = new Thickness(0, 10, 0, 0), MaxHeight = 180, Visibility = Visibility.Collapsed, BorderBrush = UiTheme.Line };
            Button update = UiTheme.MakeButton("Update this one", true, 130);
            update.Visibility = Visibility.Collapsed;
            Button close = UiTheme.MakeButton("Close", false, 90);
            close.IsCancel = true;
            close.Click += (s, e) => window.Close();
            var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(update);
            buttons.Children.Add(close);
            var all = new StackPanel { Margin = new Thickness(14) };
            all.Children.Add(new TextBlock { Text = exported, TextWrapping = TextWrapping.Wrap });
            foreach (UIElement e in new UIElement[] { text, bar, choices, buttons }) { all.Children.Add(e); }
            window.Content = all;

            Action<int?> send = chosen =>
            {
                if (Waiting) { return; }
                Waiting = true;
                bar.Visibility = Visibility.Visible;
                choices.Visibility = update.Visibility = Visibility.Collapsed;
                text.Text = "Looking for Navisworks\u2026";
                Task.Run(() =>
                {
                    NavisworksOutcome outcome;
                    try
                    {
                        var client = new HostClient(new DiscoverySessionCatalog(DiscoverySessionCatalog.DefaultDir), new PipeLinkFactory(), new RevitLog(), null, AppProfile.Navisworks);
                        outcome = new NavisworksUpdate(client, IsNavisworksOpen).Run(path, chosen,
                            status => window.Dispatcher.BeginInvoke(new Action(() => text.Text = status)), BringToFront);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(Host.LastRoute, "Update Navisworks: " + ex);
                        outcome = new NavisworksOutcome { Message = "Navisworks may not be updated; look at it. " + ex.Message };
                    }
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Waiting = false;
                        try
                        {
                            Logger.Info(Host.LastRoute, "Update Navisworks: " + outcome.Message);
                            bar.Visibility = Visibility.Collapsed;
                            text.Text = outcome.Message;
                            if (outcome.Choices == null) { return; }
                            choices.ItemsSource = outcome.Choices;
                            choices.SelectedIndex = -1;
                            choices.Visibility = update.Visibility = Visibility.Visible;
                        }
                        catch (Exception ex) { Logger.Error(Host.LastRoute, "Update Navisworks window: " + ex); }
                    }));
                });
            };
            update.Click += (s, e) =>
            {
                try
                {
                    var choice = choices.SelectedItem as NavisworksChoice;
                    if (choice != null) { send(choice.Pid); }
                }
                catch (Exception ex) { Report(ex); }
            };
            window.Closed += (s, e) => { if (_window == window) { _window = null; } };
            _window = window;
            window.Show();
            send(null);
        }

        internal static bool IsNavisworksOpen()
        {
            Process[] processes = Process.GetProcessesByName("Roamer");
            foreach (Process p in processes) { p.Dispose(); }
            return processes.Length > 0;
        }

        internal static bool BringToFront(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    IntPtr window = p.MainWindowHandle;
                    if (window == IntPtr.Zero) { return false; }
                    if (IsIconic(window)) { ShowWindowAsync(window, 9); } // restore
                    return SetForegroundWindow(window);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(Host.LastRoute, "Bringing Navisworks to the front failed: " + ex.Message);
                return false;
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        private static void Report(Exception ex)
        {
            Mouse.OverrideCursor = null;
            Logger.Error(Host.LastRoute, "Update Navisworks: " + ex);
            TaskDialog.Show(Caption, "Something went wrong: " + ex.Message);
        }
    }
}
