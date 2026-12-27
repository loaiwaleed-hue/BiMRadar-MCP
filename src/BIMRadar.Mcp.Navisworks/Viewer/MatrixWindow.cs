using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The clash matrix of the project: pick the Excel, see for every element how its items are found and how many
    /// there are, then create the search sets and clash tests. Main thread only.
    /// </summary>
    internal sealed class MatrixWindow : Form
    {
        private const string Caption = "BIMRadar clash matrix";
        private static readonly string[] ParameterTabs = { "Element", "Element Properties", "Revit Type", "Element Type", "Type", "Identity Data", "Data", "Other", "Custom" };

        private readonly Document _doc;
        private readonly ClashRulesPlaces _places;
        private readonly MatrixMemory _memory;
        private readonly NavisSetStore _sets;
        private readonly NavisModel _model;
        private readonly IClashTestStore<ModelItem> _store;
        private readonly float _scale;

        private readonly Label _path = new Label { AutoEllipsis = true };
        private readonly ComboBox _tables = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _notes = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false };
        private readonly TextBox _folder = new TextBox(), _hard = new TextBox(), _clearance = new TextBox();
        private readonly CheckBox _filled = new CheckBox { Text = "Only tests where both sides find something", Checked = true };
        private readonly CheckBox _update = new CheckBox { Text = "Change tests that exist already" };
        private readonly CheckBox _prefix = new CheckBox { Text = "Names like A_Walls_VS_Doors" };
        private readonly Label _summary = new Label { AutoEllipsis = true };
        private readonly Button _create = new Button { Text = "Create" };
        private readonly Timer _count = new Timer { Interval = 15 };

        private List<ClashMatrix> _found = new List<ClashMatrix>();
        private ClashMatrix _matrix;
        private List<MatrixFind> _finds = new List<MatrixFind>();
        private int?[] _counts = new int?[0];
        private bool _filling;

        /// <summary>True after sets and tests were created.</summary>
        internal bool Made { get; private set; }

        internal MatrixWindow(Document doc)
        {
            _doc = doc;
            _places = NavisRules.Places(doc);
            _memory = MatrixMemory.Load(_places);
            _sets = new NavisSetStore(doc);
            _model = new NavisModel(doc);
            _store = (IClashTestStore<ModelItem>)ClashLoader.Store(doc);
            using (Graphics g = CreateGraphics()) { _scale = g.DpiX / 96f; }

            Text = Caption;
            Font = PanelTheme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(Px(880), Px(664));

            Button choose = Put(new Button { Text = "Choose Excel\u2026" }, 10, 10, 120, 28);
            choose.Click += (s, e) => Guard(Choose);
            Put(_path, 140, 15, 730, 20);
            Put(new Label { Text = "Table" }, 10, 50, 50, 20);
            Put(_tables, 60, 46, 810, 26);
            _tables.SelectedIndexChanged += (s, e) => { if (!_filling) { Guard(() => Use(_tables.SelectedIndex, false)); } };
            Put(_notes, 10, 80, 860, 58);

            Put(_list, 10, 146, 860, 330);
            _list.Columns.Add("Matrix element", Px(260));
            _list.Columns.Add("How it is found in this model", Px(430));
            _list.Columns.Add("Items", Px(70), HorizontalAlignment.Right);
            _list.Columns.Add("Tests", Px(70), HorizontalAlignment.Right);
            _list.DoubleClick += (s, e) => Guard(Edit);

            int x = 10;
            Action<string, int, Action> button = (text, width, click) =>
            {
                Put(new Button { Text = text }, x, 484, width, 28).Click += (s, e) => Guard(click);
                x += width + 8;
            };
            button("Edit\u2026", 80, Edit);
            button("Use a parameter\u2026", 140, UseParameter);
            button("Only in files\u2026", 120, OnlyInFiles);
            button("Suggest again", 120, () => { if (_matrix != null) { Suggest(false); } });
            button("Count again", 110, () => { if (_matrix != null) { StartCounting(); } });

            Put(new Label { Text = "Folder for the sets" }, 10, 526, 120, 20);
            Put(_folder, 130, 522, 180, 24);
            Put(new Label { Text = "Hard tolerance (mm)" }, 330, 526, 125, 20);
            Put(_hard, 456, 522, 70, 24);
            Put(new Label { Text = "Clearance (mm)" }, 550, 526, 95, 20);
            Put(_clearance, 646, 522, 70, 24);
            Put(_filled, 10, 554, 300, 24);
            Put(_update, 330, 554, 230, 24);
            Put(_prefix, 580, 554, 280, 24);
            foreach (CheckBox box in new[] { _filled, _update, _prefix }) { box.CheckedChanged += (s, e) => Guard(Summarize); }

            Put(_summary, 10, 594, 640, 54);
            Put(_create, 670, 622, 95, 30).Click += (s, e) => Guard(Create);
            var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
            Put(close, 775, 622, 95, 30);
            CancelButton = close;

            // Stopped when a tick fails, or every tick would show the same message again.
            _count.Tick += (s, e) => Guard(() =>
            {
                try { CountOne(); }
                catch (Exception) { _count.Stop(); throw; }
            });
            _folder.Text = _memory.Folder;
            _hard.Text = _memory.HardMm.HasValue ? LengthUnits.Text(_memory.HardMm.Value) : "";
            _clearance.Text = _memory.ClearanceMm.HasValue ? LengthUnits.Text(_memory.ClearanceMm.Value) : "";
            _prefix.Checked = _memory.PriorityInName;
            _path.Text = "Choose the clash matrix of the project (.xlsx).";
            Shown += (s, e) => Guard(() =>
            {
                Summarize();
                if (_memory.File != null && File.Exists(_memory.File)) { OpenFile(_memory.File); }
            });
        }

        private TControl Put<TControl>(TControl control, int left, int top, int width, int height) where TControl : Control
        {
            control.SetBounds(Px(left), Px(top), Px(width), Px(height));
            Controls.Add(control);
            return control;
        }

        private int Px(int at96) { return (int)Math.Round(at96 * _scale); }

        /// <summary>No exception may reach the host from a window event.</summary>
        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                Logger.Error("nw", "Matrix window: " + ex);
                Tell(ex.Message);
            }
        }

        private static void Tell(string message) { MessageBox.Show(message, Caption); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _count.Dispose(); }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ the file

        private void Choose()
        {
            using (var dialog = new OpenFileDialog { Title = "Clash matrix", Filter = "Excel (*.xlsx;*.xlsm)|*.xlsx;*.xlsm" })
            {
                if (_memory.File != null && Directory.Exists(Path.GetDirectoryName(_memory.File))) { dialog.InitialDirectory = Path.GetDirectoryName(_memory.File); }
                if (dialog.ShowDialog() == DialogResult.OK) { OpenFile(dialog.FileName); }
            }
        }

        private void OpenFile(string file)
        {
            Cursor = Cursors.WaitCursor;
            try { _found = MatrixReader.Find(XlsxReader.Read(file)); }
            finally { Cursor = Cursors.Default; }
            if (_found.Count == 0)
            {
                Tell("No clash matrix was found in this file.\n\nBIMRadar looks for a grid with the same elements along the top and the side, or a list with a clash test name and a priority or type.");
                return;
            }
            bool same = string.Equals(file, _memory.File, StringComparison.OrdinalIgnoreCase);
            _path.Text = file;
            _filling = true;
            try
            {
                _tables.Items.Clear();
                foreach (ClashMatrix m in _found) { _tables.Items.Add(m.Title); }
                int index = same ? _found.FindIndex(m => m.Sheet == _memory.Sheet && m.IsGrid == _memory.IsGrid) : 0;
                _tables.SelectedIndex = Math.Max(0, index);
            }
            finally { _filling = false; }
            _memory.File = file;
            Use(_tables.SelectedIndex, true);
        }

        private void Use(int index, bool remembered)
        {
            _matrix = _found[index];
            _memory.Sheet = _matrix.Sheet;
            _memory.IsGrid = _matrix.IsGrid;
            _notes.Text = _matrix.Notes.Count == 0 ? "Nothing unusual was found in this table." : string.Join(Environment.NewLine, _matrix.Notes.ToArray());
            _prefix.Enabled = _matrix.IsGrid && _matrix.Priorities.Count > 0;
            // Empty rows of this table first: if the suggesting fails, the lines of the last table must not stay.
            _count.Stop();
            _finds = _matrix.Elements.Select(e => new MatrixFind()).ToList();
            FillList();
            _counts = _finds.Select(f => (int?)0).ToArray();
            Summarize();
            Suggest(true);
        }

        // ------------------------------------------------------------------ how elements are found

        /// <param name="keep">Keep what the user chose earlier for an element of this name.</param>
        private void Suggest(bool keep)
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                string parameter = null, tab = null;
                foreach (string name in _matrix.Parameters.Concat(new[] { MatrixParameter.DefaultName }))
                {
                    tab = TabOf(name);
                    if (tab != null) { parameter = name; break; }
                }
                DisciplineMap disciplines = NavisRules.DisciplinesFor(_doc).Load().Map;
                List<KeyValuePair<string, string>> files = Files().Select(f => new KeyValuePair<string, string>(f, disciplines.Of(f))).ToList();
                _finds = MatrixSuggestions.For(_matrix, tab, parameter, files);
            }
            finally { Cursor = Cursors.Default; }
            if (keep)
            {
                for (int i = 0; i < _finds.Count; i++)
                {
                    MatrixFind known;
                    if (_memory.Finds.TryGetValue(MatrixMemory.Key(_matrix, i), out known) && known.Usable) { _finds[i] = known; }
                }
            }
            FillList();
            StartCounting();
        }

        private IList<string> Files() { return new ModelLookup<ModelItem>(_model).Files; }

        /// <summary>The tab that shows a property of this name in the open model, or null.</summary>
        private string TabOf(string property)
        {
            foreach (string tab in ParameterTabs)
            {
                IEnumerable<ModelItem> hits = _model.FindHavingProperty(tab, property);
                if (hits != null && hits.Any()) { return tab; }
            }
            // Another tab name: look at the selection and at some elements.
            IEnumerable<ModelItem> some = _model.Selection.Take(20);
            IEnumerable<ModelItem> elements = _model.FindHavingProperty(MatrixSuggestions.ElementTab, MatrixSuggestions.CategoryProperty);
            if (elements != null) { some = some.Concat(elements.Take(300)); }
            foreach (ModelItem item in some)
            {
                PropertyRow row = _model.Properties(item).FirstOrDefault(r => string.Equals(r.Name, property, StringComparison.OrdinalIgnoreCase));
                if (row != null) { return row.Category; }
            }
            return null;
        }

        private void FillList()
        {
            _counts = new int?[_finds.Count];
            _list.BeginUpdate();
            _list.Items.Clear();
            for (int i = 0; i < _finds.Count; i++)
            {
                int tests = _matrix.Tests.Count(t => t.A == i || t.B == i);
                _list.Items.Add(new ListViewItem(new[] { _matrix.Elements[i].Label, "", "", tests.ToString(CultureInfo.InvariantCulture) }) { UseItemStyleForSubItems = true });
                ShowRow(i);
            }
            _list.EndUpdate();
        }

        private void ShowRow(int i)
        {
            ListViewItem row = _list.Items[i];
            row.SubItems[1].Text = _finds[i].Usable ? _finds[i].Text : "not set - double-click to choose";
            row.SubItems[2].Text = !_finds[i].Usable ? "" : _counts[i].HasValue ? _counts[i].Value.ToString("N0", CultureInfo.CurrentCulture) : "\u2026";
            row.ForeColor = !_finds[i].Usable || _counts[i] == 0 ? Color.FromArgb(0xC0, 0x40, 0x00) : SystemColors.WindowText;
        }

        private void StartCounting()
        {
            for (int i = 0; i < _counts.Length; i++) { _counts[i] = _finds[i].Usable ? (int?)null : 0; ShowRow(i); }
            _count.Start();
            Summarize();
        }

        /// <summary>One search per tick, so that the window stays usable.</summary>
        private void CountOne()
        {
            int i = Array.FindIndex(_counts, c => !c.HasValue);
            if (i < 0) { _count.Stop(); Summarize(); return; }
            try { _counts[i] = _sets.CountMatches(_finds[i].Search()); }
            catch (Exception ex)
            {
                _counts[i] = 0; // one bad search must not stop the others
                Logger.Error("nw", "Matrix: counting '" + _matrix.Elements[i].Label + "': " + ex.Message);
            }
            ShowRow(i);
            Summarize();
        }

        private void Changed(IEnumerable<int> rows)
        {
            foreach (int i in rows)
            {
                _memory.Finds[MatrixMemory.Key(_matrix, i)] = _finds[i];
                _counts[i] = _finds[i].Usable ? (int?)null : 0;
                ShowRow(i);
            }
            _count.Start();
        }

        private List<int> Selected()
        {
            var rows = new List<int>();
            foreach (int i in _list.SelectedIndices) { rows.Add(i); }
            return rows;
        }

        private void Edit()
        {
            List<int> rows = Selected();
            if (_matrix == null || rows.Count != 1) { Tell("Select one element of the table first."); return; }
            int i = rows[0];
            using (var dialog = new FindDialog(_scale, _matrix.Elements[i], _finds[i], SelectedProperties()))
            {
                if (dialog.ShowDialog() != DialogResult.OK) { return; }
                _finds[i] = dialog.Result;
            }
            Changed(rows);
        }

        /// <summary>The properties of what is selected in Navisworks, up to the element, for picking instead of typing.</summary>
        private List<PropertyRow> SelectedProperties()
        {
            var rows = new List<PropertyRow>();
            ModelItem item = _model.Selection.FirstOrDefault();
            for (int level = 0; item != null && level < 6; level++)
            {
                IList<PropertyRow> here = _model.Properties(item);
                rows.AddRange(here);
                if (here.Any(r => r.Category == MatrixSuggestions.ElementTab)) { break; }
                item = _model.Parent(item);
            }
            return rows;
        }

        private void UseParameter()
        {
            if (_matrix == null) { return; }
            List<int> rows = Selected();
            if (rows.Count < 2) { rows = Enumerable.Range(0, _finds.Count).ToList(); }
            // Said here, because one selected line means all of them.
            string name = TextPrompt.Pick("Use a parameter", "Parameter with the matrix code, for " + (rows.Count == _finds.Count ? "all " : "the selected ")
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " elements:",
                _matrix.Parameters.FirstOrDefault() ?? MatrixParameter.DefaultName, _matrix.Parameters, 100);
            if (string.IsNullOrWhiteSpace(name)) { return; }
            name = name.Trim();
            Cursor = Cursors.WaitCursor;
            string tab;
            try { tab = TabOf(name); }
            finally { Cursor = Cursors.Default; }
            if (tab == null)
            {
                Tell("No item in this model has a property '" + name + "'.\n\nFill it in Revit (BIMRadar > Clashes > Clash matrix), export the NWC again and press Refresh in Navisworks.");
                return;
            }
            foreach (int i in rows) { _finds[i] = MatrixSuggestions.ByParameter(tab, name, _matrix.Elements[i]); }
            Changed(rows);
        }

        private void OnlyInFiles()
        {
            List<int> rows = Selected();
            if (_matrix == null || rows.Count == 0) { Tell("Select the elements first; hold Ctrl or Shift to select several."); return; }
            List<string> files = Files().Select(DisciplineMap.ModelName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string text = TextPrompt.Pick("Only in files", "Only in model files whose name contains (several with ; between, empty for all files):",
                string.Join("; ", _finds[rows[0]].Files.ToArray()), files, 1000);
            if (text == null) { return; }
            foreach (int i in rows)
            {
                MatrixFind copy = MatrixFind.Read(_finds[i].ToDictionary());
                copy.Files = FindDialog.Parts(text);
                _finds[i] = copy;
            }
            Changed(rows);
        }

        // ------------------------------------------------------------------ create

        private MatrixRequest Request(out string problem)
        {
            double? hard, clearance;
            problem = !RulesDraft.TryMm(_hard.Text, out hard) ? "Hard tolerance must be a number of millimetres."
                : null;
            if (!RulesDraft.TryMm(_clearance.Text, out clearance)) { problem = "Clearance must be a number of millimetres."; }
            return new MatrixRequest
            {
                Matrix = _matrix, Finds = _finds, Counts = _counts, Folder = _folder.Text, HardMm = hard, ClearanceMm = clearance, OnlyFilled = _filled.Checked,
                UpdateExisting = _update.Checked, PriorityInName = _prefix.Checked && _prefix.Enabled, File = _memory.File
            };
        }

        private void Summarize()
        {
            _create.Enabled = _matrix != null && _store != null && !_count.Enabled;
            if (_matrix == null) { _summary.Text = _store == null ? "Clash tests need Navisworks Manage." : ""; return; }
            if (_count.Enabled) { _summary.Text = "Counting items\u2026 " + _counts.Count(c => c.HasValue) + " of " + _counts.Length; return; }
            string ignored;
            List<MatrixTest> tests = MatrixTestsOp<ModelItem>.Wanted(Request(out ignored));
            int sets = tests.SelectMany(t => new[] { t.A, t.B }).Distinct().Count(), none = Enumerable.Range(0, _finds.Count).Count(i => _counts[i] == 0);
            _summary.Text = tests.Count.ToString("N0", CultureInfo.CurrentCulture) + " of " + _matrix.Tests.Count.ToString("N0", CultureInfo.CurrentCulture) + " tests, " + sets + " search sets."
                + (none == 0 ? "" : "  " + none + " element(s) find nothing in this model.");
        }

        private void Create()
        {
            string problem;
            MatrixRequest request = Request(out problem);
            problem = problem ?? MatrixTestsOp<ModelItem>.Missing(request);
            if (problem != null) { Tell(problem); return; }
            int count = MatrixTestsOp<ModelItem>.Wanted(request).Count;
            var op = new MatrixTestsOp<ModelItem>(request, _sets, NavisRules.For(_doc));
            var arguments = new Dictionary<string, object> { { "matrix", _memory.File }, { "table", _matrix.Sheet }, { "dry_run", false } };
            string effect = MatrixTestsOp<ModelItem>.Effect(op.BuildPlan(_store, arguments));
            if (effect == null) { Tell("Nothing to create: these clash tests exist already. Tick 'Change tests that exist already' to update them."); return; }
            if (MessageBox.Show(effect + "\n\nGo on? The tests are not run yet."
                + (count > 200 ? " With this many tests it can take a few minutes." : ""), Caption, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) { return; }

            _memory.Folder = request.Folder;
            _memory.HardMm = request.HardMm;
            _memory.ClearanceMm = request.ClearanceMm;
            _memory.PriorityInName = _prefix.Checked;
            for (int i = 0; i < _finds.Count; i++) { if (_finds[i].Usable) { _memory.Finds[MatrixMemory.Key(_matrix, i)] = _finds[i]; } }

            Dictionary<string, object> result;
            Cursor = Cursors.WaitCursor;
            _create.Enabled = false;
            _summary.Text = "Creating\u2026";
            _summary.Refresh();
            try
            {
                result = NavisWrites.Run<IClashTestStore<ModelItem>>(_doc, _store, op, arguments);
            }
            catch (RpcException ex)
            {
                Tell(ex.Message);
                return;
            }
            finally
            {
                Cursor = Cursors.Default;
                Summarize();
            }
            string notKept = _memory.Save(_places);
            if (notKept != null) { Logger.Error("nw", "Matrix choices not saved: " + notKept); }

            object value;
            var made = result.TryGetValue("result", out value) ? value as Dictionary<string, object> : null;
            if (made == null) { Tell("Nothing to create: these clash tests exist already. Tick 'Change tests that exist already' to update them."); return; }
            Made = true;
            Tell(made["testsCreated"] + " clash tests created, " + made["testsChanged"] + " changed, with " + made["sets"] + " search sets in '" + request.Folder + "'."
                + (made.ContainsKey("prioritiesProblem") ? "\n\nThe priorities were not saved: " + made["prioritiesProblem"] : "")
                + "\n\nNext: press Update All in Clash Detective to run them. Save the file as NWF to keep them.");
        }

        // ------------------------------------------------------------------ one element

        /// <summary>Tab, property, condition, values and files of one element. The lists hold what the selected item has.</summary>
        private sealed class FindDialog : Form
        {
            private readonly ComboBox _tab = new ComboBox(), _property = new ComboBox(), _condition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            private readonly TextBox _values = new TextBox { MaxLength = 2000 }, _files = new TextBox { MaxLength = 1000 };
            private readonly List<PropertyRow> _rows;

            internal MatrixFind Result { get; private set; }

            internal FindDialog(float scale, MatrixElement element, MatrixFind find, List<PropertyRow> rows)
            {
                _rows = rows;
                Func<int, int> px = v => (int)Math.Round(v * scale);
                Text = element.Label;
                Font = PanelTheme.Body;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MinimizeBox = false;
                MaximizeBox = false;
                ClientSize = new Size(px(460), px(272));
                var hint = new Label
                {
                    Text = rows.Count > 0 ? "The lists show the properties of the item selected in Navisworks."
                        : "Tip: select an example in Navisworks before you open this window; the lists then show its properties."
                };
                hint.SetBounds(px(12), px(10), px(436), px(34));
                Controls.Add(hint);
                int y = 50;
                foreach (var line in new[]
                {
                    new KeyValuePair<string, Control>("Tab", _tab), new KeyValuePair<string, Control>("Property", _property), new KeyValuePair<string, Control>("Condition", _condition),
                    new KeyValuePair<string, Control>("Value (several with ;)", _values), new KeyValuePair<string, Control>("Only in files with", _files)
                })
                {
                    var label = new Label { Text = line.Key };
                    label.SetBounds(px(12), px(y + 4), px(140), px(20));
                    line.Value.SetBounds(px(156), px(y), px(292), px(26));
                    Controls.Add(label);
                    Controls.Add(line.Value);
                    y += 34;
                }
                _condition.Items.AddRange(new object[] { "equals", "contains" });
                _condition.SelectedIndex = find.Contains ? 1 : 0;
                foreach (string tab in rows.Select(r => r.Category).Distinct()) { _tab.Items.Add(tab); }
                if (_tab.Items.Count == 0) { _tab.Items.AddRange(new object[] { "Element", "Item" }); }
                _tab.TextChanged += (s, e) => FillProperties();
                _property.SelectedIndexChanged += (s, e) =>
                {
                    PropertyRow row = _rows.FirstOrDefault(r => r.Category == _tab.Text && r.Name == _property.Text);
                    if (row != null) { _values.Text = row.Value; }
                };
                _tab.Text = find.Tab ?? "Element";
                FillProperties();
                _property.Text = find.Property ?? "Category";
                _values.Text = string.Join("; ", find.Values.ToArray());
                _files.Text = string.Join("; ", find.Files.ToArray());

                var ok = new Button { Text = "OK" };
                ok.SetBounds(px(278), px(232), px(80), px(28));
                ok.Click += (s, e) =>
                {
                    var next = new MatrixFind { Tab = _tab.Text.Trim(), Property = _property.Text.Trim(), Contains = _condition.SelectedIndex == 1, Values = Parts(_values.Text), Files = Parts(_files.Text) };
                    if (!next.Usable) { Tell("Fill in the tab, the property and at least one value."); return; }
                    Result = next;
                    DialogResult = DialogResult.OK;
                };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
                cancel.SetBounds(px(368), px(232), px(80), px(28));
                Controls.Add(ok);
                Controls.Add(cancel);
                AcceptButton = ok;
                CancelButton = cancel;
            }

            private void FillProperties()
            {
                string text = _property.Text;
                _property.Items.Clear();
                foreach (string name in _rows.Where(r => r.Category == _tab.Text).Select(r => r.Name).Distinct()) { _property.Items.Add(name); }
                _property.Text = text;
            }

            internal static List<string> Parts(string text)
            {
                return (text ?? "").Split(';').Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
    }
}
