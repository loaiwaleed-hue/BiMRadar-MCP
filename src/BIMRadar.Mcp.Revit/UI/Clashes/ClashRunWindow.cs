using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using UIApplication = Autodesk.Revit.UI.UIApplication;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>
    /// 'Run clashes': the right Navisworks is looked up first, then the NWC is exported over the same file, loaded there
    /// and the tests are run. The export runs on Revit's thread; everything about Navisworks in the background behind a
    /// window that does not block Revit. The logic is in src/Shared/Client.
    /// </summary>
    internal static class ClashRunWindow
    {
        private const string Caption = "BIMRadar Run clashes";

        /// <param name="test">The test in the list, or null.</param>
        /// <param name="post">Runs an action in an API context, later.</param>
        internal static void Start(UIApplication app, ModelTest test, Action<Action<UIApplication>> post)
        {
            try
            {
                if (NavisworksUpdateWindow.Waiting)
                {
                    TaskDialog.Show(Caption, "The last update or run is not finished yet. Look at Navisworks first.");
                    return;
                }
                IntPtr owner = RoutineRunFlow.OwnerHandle(app);
                bool export;
                Autodesk.Revit.DB.Document doc = app.ActiveUIDocument == null ? null : app.ActiveUIDocument.Document;
                CheckBox links = doc == null || doc.IsFamilyDocument ? null : NavisworksUpdateWindow.LinksBox(doc);
                ClashRunChoice choice = Ask(owner, test, links, out export);
                if (choice == null) { return; }
                NavisworksUpdateWindow.Job job = null;
                if (export)
                {
                    if (links != null) { NavisworksUpdateWindow.SaveLinks(doc, links.IsChecked == true); }
                    job = NavisworksUpdateWindow.Prepare(app, owner);
                    if (job == null) { return; }
                }
                new Progress(owner, post).Go(test == null ? null : test.Document, choice, job);
            }
            catch (Exception ex)
            {
                Logger.Error(Host.LastRoute, "Run clashes: " + ex);
                TaskDialog.Show(Caption, "Something went wrong: " + ex.Message);
            }
        }

        private static ClashRunChoice Ask(IntPtr owner, ModelTest test, CheckBox links, out bool export)
        {
            var one = new RadioButton { Margin = new Thickness(0, 0, 0, 6), Content = new TextBlock { Text = test == null ? "" : "This test: " + test.Name, TextWrapping = TextWrapping.Wrap } };
            var changed = new RadioButton { Margin = new Thickness(0, 0, 0, 6), Content = "New and changed tests" };
            var all = new RadioButton { Margin = new Thickness(0, 0, 0, 12), Content = "All tests" };
            if (test == null)
            {
                one.Visibility = Visibility.Collapsed;
                changed.IsChecked = true;
            }
            else { one.IsChecked = true; }
            var first = new CheckBox { Content = "Export this model again first", IsChecked = true, Margin = new Thickness(0, 0, 0, 2) };

            var window = new Window { Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize };
            UiTheme.StyleWindow(window, owner, Caption);
            Button ok = UiTheme.MakeButton("Run", true, 90);
            ok.IsDefault = true;
            ok.Click += (s, e) => window.DialogResult = true;
            Button cancel = UiTheme.MakeButton("Cancel", false, 90);
            cancel.IsCancel = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var body = new StackPanel { Margin = new Thickness(14) };
            foreach (UIElement e in new UIElement[] { one, changed, all, first, UiTheme.Label("Without it, Navisworks checks the model as it was last exported.") }) { body.Children.Add(e); }
            if (links != null)
            {
                links.Margin = new Thickness(0, 8, 0, 0);
                first.Click += (s, e) => links.IsEnabled = first.IsChecked == true;
                body.Children.Add(links);
                body.Children.Add(UiTheme.Label("Only when the linked models are not in Navisworks as files of their own."));
            }
            body.Children.Add(buttons);
            window.Content = body;
            bool run = window.ShowDialog() == true;
            export = first.IsChecked == true;
            if (!run) { return null; }
            return new ClashRunChoice { TestId = one.IsChecked == true ? test.TestId : null, OnlyChanged = changed.IsChecked == true };
        }

        private sealed class Progress
        {
            private readonly Action<Action<UIApplication>> _post;
            private readonly Window _window = new Window { Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize };
            private readonly TextBlock _text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            private readonly ProgressBar _bar = new ProgressBar { IsIndeterminate = true, Height = 8, Margin = new Thickness(0, 10, 0, 0) };
            private readonly Button _button = UiTheme.MakeButton("Stop", false, 90);
            private volatile bool _stop;
            private bool _done;

            internal Progress(IntPtr owner, Action<Action<UIApplication>> post)
            {
                _post = post;
                UiTheme.StyleWindow(_window, owner, Caption);
                _button.HorizontalAlignment = HorizontalAlignment.Right;
                _button.Margin = new Thickness(0, 12, 0, 0);
                _button.Click += (s, e) =>
                {
                    if (_done) { _window.Close(); return; }
                    _stop = true;
                    _button.IsEnabled = false;
                    _button.Content = "Stopping\u2026";
                };
                _window.Closed += (s, e) => _stop = true; // no further test is started
                var body = new StackPanel { Margin = new Thickness(14) };
                foreach (UIElement e in new UIElement[] { _text, _bar, _button }) { body.Children.Add(e); }
                _window.Content = body;
            }

            private static AnswerSender Finder()
            {
                return new AnswerSender(Client(), NavisworksUpdateWindow.IsNavisworksOpen);
            }

            private static HostClient Client()
            {
                return new HostClient(new DiscoverySessionCatalog(DiscoverySessionCatalog.DefaultDir), new PipeLinkFactory(),
                    new NavisworksUpdateWindow.RevitLog(), null, AppProfile.Navisworks);
            }

            /// <summary>Navisworks is checked before anything is exported.</summary>
            internal void Go(string document, ClashRunChoice choice, NavisworksUpdateWindow.Job job)
            {
                NavisworksUpdateWindow.Waiting = true;
                Tell("Looking for Navisworks\u2026", 0, 0);
                _window.Show();
                Background(() =>
                {
                    string why;
                    HostClient found = Finder().Find(document, out why, job != null);
                    if (found == null) { return why + " Nothing was exported or run."; }
                    int pid = found.Attached.Pid;
                    found.Close();
                    if (job == null) { return RunTests(document, choice); }
                    if (_stop) { return "Stopped. Nothing was exported or run."; }
                    Tell("Exporting the NWC\u2026", 0, 0);
                    _post(app => Export(app, document, choice, job, pid));
                    return null; // goes on after the export
                });
            }

            /// <summary>In an API context.</summary>
            private void Export(UIApplication app, string document, ClashRunChoice choice, NavisworksUpdateWindow.Job job, int pid)
            {
                try
                {
                    if (_stop) { End("Stopped. Nothing was exported or run."); return; }
                    NwcResult result = NavisworksUpdateWindow.Export(app, job);
                    if (!result.Done) { End(result.Message + " No test was run."); return; }
                    if (_stop) { End("Stopped. The NWC is exported; Navisworks was not refreshed and no test was run."); return; }
                    Background(() =>
                    {
                        NavisworksOutcome outcome = new NavisworksUpdate(Client(), NavisworksUpdateWindow.IsNavisworksOpen)
                            .Run(job.Target, pid, status => Tell(status, 0, 0), NavisworksUpdateWindow.BringToFront);
                        if (!outcome.Loaded) { return outcome.Message + " No test was run."; }
                        if (_stop) { return "Stopped. Navisworks has the new model; no test was run."; }
                        return outcome.Message + "\n" + RunTests(document, choice);
                    });
                }
                catch (Exception ex) { Fail(ex); }
            }

            private string RunTests(string document, ClashRunChoice choice)
            {
                string why;
                HostClient client = Finder().Find(document, out why);
                if (client == null) { return why + " No test was run."; }
                try { return new ClashRunner(client, Thread.Sleep).Run(choice, Tell, () => _stop) + "\nThe Clashes pane follows in a few seconds."; }
                finally { client.Close(); }
            }

            /// <param name="work">Returns the last sentence, or null when it goes on elsewhere.</param>
            private void Background(Func<string> work)
            {
                Task.Run(() =>
                {
                    try
                    {
                        string message = work();
                        if (message != null) { End(message); }
                    }
                    catch (Exception ex) { Fail(ex); }
                });
            }

            private void Fail(Exception ex)
            {
                Logger.Error(Host.LastRoute, "Run clashes: " + ex);
                End("Something went wrong: " + ex.Message + " Look at Navisworks.");
            }

            private void Tell(string text, int done, int total) { Ui(() =>
            {
                if (_done) { return; }
                _text.Text = text;
                _bar.IsIndeterminate = total <= 1;
                _bar.Maximum = Math.Max(1, total);
                _bar.Value = done;
            }); }

            private void End(string message)
            {
                Logger.Info(Host.LastRoute, "Run clashes: " + message);
                Ui(() =>
                {
                    _done = true;
                    NavisworksUpdateWindow.Waiting = false;
                    _text.Text = message;
                    _bar.Visibility = Visibility.Collapsed;
                    _button.IsEnabled = true;
                    _button.Content = "Close";
                });
            }

            private void Ui(Action action)
            {
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { action(); }
                    catch (Exception ex) { Logger.Error(Host.LastRoute, "Run clashes window: " + ex); }
                }));
            }
        }
    }
}
