using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The Report button: which tests and clashes, then the HTML file is written in small pieces on a timer so that
    /// Navisworks does not look dead, and offered to open.
    /// </summary>
    internal sealed class ReportWindow : Form
    {
        private const int SliceMs = 100;

        private readonly Document _doc;
        private readonly ClashTestEntry _selected;
        private readonly Func<bool> _sameDocument;
        private readonly RadioButton _one = new RadioButton { AutoEllipsis = true };
        private readonly RadioButton _every = new RadioButton { Text = "All tests" };
        private readonly RadioButton _open = new RadioButton { Text = "Open clashes only", Checked = true };
        private readonly RadioButton _any = new RadioButton { Text = "All clashes" };
        private readonly CheckBox _pictures = new CheckBox { Text = "Pictures", Checked = true };
        private readonly CheckBox _model = new CheckBox { Text = "3D model of the clashes (new: takes longer, larger file)" };
        private readonly Label _hint = new Label { Text = "The 3D view moves while the pictures are taken, then goes back." };
        private readonly Panel _tests = new Panel();
        private readonly Panel _clashes = new Panel();
        private readonly Label _status = new Label();
        private readonly Button _compare = new Button { Text = "Compare with\u2026" };
        private readonly Label _compareNote = new Label { Text = "the last report", AutoEllipsis = true };
        private HistoryState _compareWith;
        private readonly Button _write = new Button { Text = "Write report" };
        private readonly Button _openFile = new Button { Text = "Open", Visible = false };
        private readonly Button _folder = new Button { Text = "Show in folder", Visible = false };
        private readonly Button _close = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        private readonly Timer _timer = new Timer { Interval = 15 };

        private ClashReportBuilder<ModelItem> _builder;
        private ReportPictureRun<ModelItem> _run;
        private ReportModelRun<ModelItem> _shapes;

        /// <summary>True once the 3D view was used: the colours of a card are then gone.</summary>
        internal bool TookPictures { get; private set; }
        private string _path;

        internal ReportWindow(Document doc, ClashTestEntry selected, Func<bool> sameDocument)
        {
            _doc = doc;
            _selected = selected;
            _sameDocument = sameDocument;
            float scale;
            using (Graphics g = CreateGraphics()) { scale = g.DpiX / 96f; }
            Func<int, int> px = v => (int)Math.Round(v * scale);

            Text = "Clash report";
            Font = PanelTheme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(px(440), px(366));

            _one.Text = selected == null ? "This test" : "This test: " + selected.Name;
            _one.Enabled = selected != null;
            _one.Checked = selected != null;
            _every.Checked = selected == null;
            _tests.SetBounds(px(12), px(10), px(416), px(52));
            _one.SetBounds(0, 0, px(416), px(24));
            _every.SetBounds(0, px(26), px(416), px(24));
            _tests.Controls.AddRange(new Control[] { _one, _every });
            _clashes.SetBounds(px(12), px(72), px(416), px(52));
            _open.SetBounds(0, 0, px(416), px(24));
            _any.SetBounds(0, px(26), px(416), px(24));
            _clashes.Controls.AddRange(new Control[] { _open, _any });
            _pictures.SetBounds(px(12), px(132), px(416), px(24));
            _hint.SetBounds(px(30), px(156), px(398), px(20));
            _hint.ForeColor = SystemColors.GrayText;
            _model.SetBounds(px(12), px(180), px(416), px(24));
            _compare.SetBounds(px(12), px(210), px(110), px(28));
            _compareNote.SetBounds(px(130), px(216), px(298), px(20));
            _compareNote.ForeColor = SystemColors.GrayText;
            _status.SetBounds(px(12), px(246), px(416), px(78));
            _write.SetBounds(px(12), px(330), px(110), px(28));
            _openFile.SetBounds(px(12), px(330), px(80), px(28));
            _folder.SetBounds(px(100), px(330), px(120), px(28));
            _close.SetBounds(px(348), px(330), px(80), px(28));
            _compare.Click += (s, e) => PickOlder();
            Controls.AddRange(new Control[] { _tests, _clashes, _pictures, _hint, _model, _compare, _compareNote, _status, _write, _openFile, _folder, _close });
            AcceptButton = _write;
            CancelButton = _close;

            _write.Click += (s, e) => Safe(Begin);
            _timer.Tick += (s, e) => Safe(Some);
            _openFile.Click += (s, e) => Safe(() => Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true }));
            _folder.Click += (s, e) => Safe(() => Process.Start("explorer.exe", "/select,\"" + _path + "\""));
        }

        private static string Folder()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "BIMRadar", "Exports");
        }

        /// <summary>An older report to compare with; a file that cannot serve says why and changes nothing.</summary>
        private void PickOlder()
        {
            try
            {
                using (var pick = new OpenFileDialog { Filter = "Clash reports (*.html)|*.html", Title = "Compare with an older report" })
                {
                    if (Directory.Exists(Folder())) { pick.InitialDirectory = Folder(); }
                    if (pick.ShowDialog(this) != DialogResult.OK) { return; }
                    if (new FileInfo(pick.FileName).Length > 300L * 1024 * 1024) { throw new InvalidDataException("The file is too large."); }
                    _compareWith = ClashHistory.FromReport(File.ReadAllText(pick.FileName));
                    _compareNote.Text = "the report of " + _compareWith.Time.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    _status.Text = "";
                }
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clash report compare: " + ex.Message);
                _status.Text = ex.Message;
            }
        }

        /// <summary>No exception may reach the host from a window event.</summary>
        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clash report: " + ex);
                _timer.Stop();
                Abandon();
                _status.Text = (_path == null ? "The report was not written: " : "That did not work: ") + ex.Message;
                _write.Enabled = _path == null;
                _tests.Enabled = _clashes.Enabled = _pictures.Enabled = _model.Enabled = _compare.Enabled = _path == null;
            }
        }

        /// <summary>After Cancel or an error: the user's view comes back.</summary>
        private void Abandon()
        {
            ReportPictureRun<ModelItem> run = _run;
            _run = null;
            _shapes = null;
            _builder = null;
            if (run != null) { run.Dispose(); }
        }

        private void Begin()
        {
            _write.Enabled = false;
            _tests.Enabled = _clashes.Enabled = _pictures.Enabled = _model.Enabled = _compare.Enabled = false;
            _status.Text = "Writing the report\u2026";
            _status.Refresh();
            IClashStore<ModelItem> store = _sameDocument() ? ClashLoader.Store(_doc) : null;
            if (store == null) { throw new InvalidOperationException("The model is no longer open."); }
            IList<ClashTestEntry> tests = store.Tests();
            if (_one.Checked) { tests = new[] { ClashArgs.FindTest(tests, _selected.Id) }; }
            // No time limit: the work is in pieces and can be cancelled.
            _builder = new ClashReportBuilder<ModelItem>(store, new NavisModel(_doc), new PathCache(), tests,
                ClashFilter.Parse(ReportChoice.Arguments(_open.Checked)), NavisRules.ReportSourcesFor(_doc), _doc.Title, DateTime.Now,
                new ScanBudget(int.MaxValue, long.MaxValue, () => 0), ClashExport<ModelItem>.MaxRows);
            _timer.Start();
        }

        private void Some()
        {
            if (_builder == null) { _timer.Stop(); return; }
            if (!_sameDocument()) { throw new InvalidOperationException("Another model was opened."); }
            var watch = Stopwatch.StartNew();
            if (!_builder.Finished)
            {
                _builder.Read(() => watch.ElapsedMilliseconds < SliceMs);
                _status.Text = "Writing the report\u2026 " + _builder.Done + " of " + Math.Min(_builder.Total, ClashExport<ModelItem>.MaxRows);
                return;
            }
            if (_pictures.Checked)
            {
                if (_run == null)
                {
                    TookPictures = true;
                    _run = new ReportPictureRun<ModelItem>(_builder, new NavisCamera(_doc, _sameDocument));
                }
                if (!_run.Finished)
                {
                    // One picture per tick, so that Cancel is taken in between.
                    if (_run.Done < _run.Total) { _status.Text = "Picture " + (_run.Done + 1) + " of " + _run.Total; }
                    _status.Refresh();
                    _run.Step(() => false);
                    return;
                }
            }
            if (_model.Checked)
            {
                if (_shapes == null)
                {
                    _shapes = new ReportModelRun<ModelItem>(_builder, new NavisModel(_doc), new NavisShapes(), LengthUnits.RequireMillimetres(ClashLoader.Store(_doc).Units));
                }
                if (!_shapes.Finished)
                {
                    _status.Text = _shapes.Progress;
                    _status.Refresh();
                    _shapes.Step(() => watch.ElapsedMilliseconds < SliceMs);
                    return;
                }
            }
            _timer.Stop();
            Report report = _builder.Report;
            int total = _builder.Total;
            Abandon();
            ReportHistory.Apply(report, NavisHistory.Create(), FeedSaver.Name(_doc), _every.Checked, new TreeElementLook<ModelItem>(new NavisModel(_doc)), _compareWith);
            string limit = ReportChoice.Limit(report, total);
            if (limit != null) { report.Truncation = limit; }
            string folder = Folder();
            _path = ReportFile.WriteNew(folder, DateTime.Now, ClashReport.Html(report));
            string problem = new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()).Write(ReportChoice.Audit(_doc.Title, Environment.UserName,
                _one.Checked ? _selected.Name : null, _open.Checked, report.Rows.Count, _path));
            if (problem != null) { Logger.Error("nw", "Clash report: " + problem); }
            _status.Text = (limit ?? report.Rows.Count + (report.Rows.Count == 1 ? " clash" : " clashes") + " written.")
                + (report.Pictures.Count == 0 && report.PictureNote != null && report.Rows.Count > 0 ? "\n" + report.PictureNote : "") + (report.ModelNote == null ? "" : "\n" + report.ModelNote) + "\n" + _path;
            if (report.ModelNote != null) { Logger.Info("nw", "Clash report: " + report.ModelNote); }
            if (report.Pictures.Count == 0 && report.PictureNote != null) { Logger.Error("nw", "Clash report: " + report.PictureNote); }
            _write.Visible = false;
            _openFile.Visible = _folder.Visible = true;
            _close.Text = "Close";
            AcceptButton = _openFile;
        }

        /// <summary>Cancel, Esc or the cross while it works.</summary>
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            try { Abandon(); }
            catch (Exception ex) { Logger.Error("nw", "Clash report: " + ex); }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
