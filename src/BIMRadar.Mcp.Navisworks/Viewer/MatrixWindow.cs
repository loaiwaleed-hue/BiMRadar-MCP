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
        private readonly CheckBox _filled = new CheckBox { Text = "Only tests where both sides find something" };
        private readonly CheckBox _update = new CheckBox { Text = "Change tests that exist already" };
        private readonly CheckBox _prefix = new CheckBox { Text = "Names like A_Walls_VS_Doors" };
        private readonly Label _summary = new Label { AutoEllipsis = true };
        private readonly Button _create = new Button { Text = "Create" };
        private readonly Button _notFound = new Button { Text = "Not found\u2026" };
        private readonly Button _old = new Button { Text = "Tests not in the matrix\u2026", Enabled = false };
        private readonly Timer _count = new Timer { Interval = 15 };

        private List<ClashMatrix> _found = new List<ClashMatrix>();
        private ClashMatrix _matrix;
        private List<MatrixFind> _finds = new List<MatrixFind>();
        private int?[] _counts = new int?[0];
        /// <summary>Per element the models its items are in; null while not counted.</summary>
        private List<int>[] _in = new List<int>[0];
        /// <summary>Per element why its search failed, or null.</summary>
        private string[] _errors = new string[0];
        /// <summary>Looking at the models failed: nothing is created from a half result.</summary>
        private bool _broken;
        private ModelLookup<ModelItem> _lookup;
        private List<MatrixModel> _models = new List<MatrixModel>();
        /// <summary>Set while the models are searched for the code parameter; nothing is counted until it is done.</summary>
        private MatrixProbe<ModelItem> _probe;
        private Action _probed;
        private int _probing;
        private bool _filling;
        /// <summary>The categories of the models, read when first asked for; null again after they are looked at.</summary>
        private MatrixCategories _categories;

        /// <summary>True after sets and tests were created, or tests deleted.</summary>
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
            ClientSize = new Size(Px(880), Px(700));

            Button choose = Put(new Button { Text = "Choose Excel\u2026" }, 10, 10, 120, 28);
            choose.Click += (s, e) => Guard(Choose);
            Put(_path, 140, 15, 730, 20);
            Put(new Label { Text = "Table" }, 10, 50, 50, 20);
            Put(_tables, 60, 46, 810, 26);
            _tables.SelectedIndexChanged += (s, e) => { if (!_filling) { Guard(() => Use(_tables.SelectedIndex, false)); } };
            Put(_notes, 10, 80, 860, 58);

            Put(_list, 10, 146, 860, 330);
            _list.Columns.Add("Matrix element", Px(260));
            _list.Columns.Add("How it is found", Px(430));
            _list.ShowItemToolTips = true;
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
            button("Suggest again", 120, () => { if (Ready()) { Suggest(false); } });
            button("Count again", 110, () => { if (Ready()) { CountAgain(); } });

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
            foreach (TextBox box in new[] { _folder, _hard, _clearance }) { box.Leave += (s, e) => Guard(Summarize); }

            Put(_summary, 10, 590, 540, 100);
            Put(_old, 560, 620, 205, 30).Click += (s, e) => Guard(ShowOld);
            Put(_notFound, 560, 658, 100, 30).Click += (s, e) => Guard(ShowNotFound);
            Put(_create, 670, 658, 95, 30).Click += (s, e) => Guard(Create);
            var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
            Put(close, 775, 658, 95, 30);
            CancelButton = close;

            // Stopped when a tick fails, or every tick would show the same message again.
            _count.Tick += (s, e) => Guard(() =>
            {
                try { if (_probe != null) { ProbeOne(); } else { CountOne(); } }
                catch (Exception)
                {
                    // Nothing half looked at may be created from.
                    _count.Stop();
                    _probe = null;
                    _broken = true;
                    for (int i = 0; i < _counts.Length; i++) { _counts[i] = _counts[i] ?? 0; }
                    Summarize();
                    throw;
                }
            });
            _folder.Text = _memory.Folder;
            _hard.Text = _memory.HardMm.HasValue ? LengthUnits.Text(_memory.HardMm.Value) : "";
            _clearance.Text = _memory.ClearanceMm.HasValue ? LengthUnits.Text(_memory.ClearanceMm.Value) : "";
            _prefix.Checked = _memory.PriorityInName;
            _filled.Checked = _memory.OnlyFilled;
            _update.Checked = _memory.UpdateExisting;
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
            _probe = null;
            Suggest(true);
        }

        // ------------------------------------------------------------------ how elements are found

        /// <param name="keep">Keep what the user chose earlier for an element of this name.</param>
        private void Suggest(bool keep)
        {
            // Empty rows first: if the suggesting fails, the lines of the last table must not stay.
            _finds = _matrix.Elements.Select(e => new MatrixFind()).ToList();
            FillList();
            if (!keep) { for (int i = 0; i < _finds.Count; i++) { _memory.Finds.Remove(MatrixMemory.Key(_matrix, i)); } }
            var known = new List<MatrixFind>();
            for (int i = 0; i < _finds.Count; i++)
            {
                MatrixFind find;
                known.Add(_memory.Finds.TryGetValue(MatrixMemory.Key(_matrix, i), out find) ? find : null);
            }
            List<string> names = known.Select((f, i) => f == null ? null : f.Parameter ?? (MatrixSuggestions.IsOldCode(f, _matrix.Elements[i]) ? f.Property : null))
                .Concat(MatrixSuggestions.Names(_matrix)).ToList();
            Probe(names, known.Where(f => f != null).Select(f => f.Tab), () =>
            {
                // The property that really holds the codes comes before the names the matrix gives.
                if (_detected != null && !string.Equals(_detected, _matrix.Parameters.FirstOrDefault(), StringComparison.OrdinalIgnoreCase))
                {
                    _matrix.Parameters.RemoveAll(p => string.Equals(p, _detected, StringComparison.OrdinalIgnoreCase));
                    _matrix.Parameters.Insert(0, _detected);
                    _notes.Text = "The models hold codes of this matrix in '" + _detected + "': it is used to find the elements." + Environment.NewLine + _notes.Text;
                    Suggest(keep);
                    return;
                }
                List<MatrixFind> suggested = MatrixSuggestions.For(_matrix, _models);
                _finds = suggested.Select((f, i) => MatrixSuggestions.Remembered(known[i], f, _matrix.Elements[i])).ToList();
                FillList();
                StartCounting();
            });
        }

        /// <summary>The models may have changed since they were looked at: the same choices, looked at again.</summary>
        private void CountAgain()
        {
            Probe(_finds.Select(f => f.Parameter).Concat(MatrixSuggestions.Names(_matrix)), _finds.Select(f => f.Tab), () =>
            {
                foreach (MatrixFind f in _finds) { f.Models = _models; }
                StartCounting();
            });
        }

        /// <summary>Looks which models have these parameters, a search per timer tick, then goes on.</summary>
        private void Probe(IEnumerable<string> names, IEnumerable<string> moreTabs, Action then)
        {
            _count.Stop();
            var lookup = new ModelLookup<ModelItem>(_model);
            DisciplineMap disciplines = NavisRules.DisciplinesFor(_doc).Load().Map;
            List<MatrixModel> models = lookup.Files.Select(f => new MatrixModel { File = f, Discipline = disciplines.Of(f) }).ToList();
            List<string> wanted = names.Where(n => !string.IsNullOrEmpty(n)).ToList();
            // Another tab name than the usual ones shows on the selected item.
            IEnumerable<string> selected = SelectedProperties().Where(r => wanted.Contains(r.Name, StringComparer.OrdinalIgnoreCase)).Select(r => r.Category);
            IList<ModelItem> roots = lookup.FileRoots;
            IEnumerable<string> tabs = MatrixSuggestions.ParameterTabs.Concat(moreTabs).Concat(selected).Concat(_models.SelectMany(m => m.Tabs.Values));
            _probe = new MatrixProbe<ModelItem>(models, wanted, tabs.Where(t => t != "Item").ToList(),
                (model, tab, property) => roots[model] == null ? Enumerable.Empty<ModelItem>() : _model.FindHavingPropertyIn(roots[model], tab, property),
                _model.Properties, _matrix.Elements.Select(e => e.Code));
            _detected = null;
            _probing = models.Count;
            // Taken over only when all of them were looked at.
            _probed = () =>
            {
                _lookup = lookup;
                _models = models;
                _categories = null;
                then();
            };
            _broken = false;
            for (int i = 0; i < _counts.Length; i++) { _counts[i] = null; _in[i] = null; _errors[i] = null; ShowRow(i); }
            _count.Start();
            Summarize();
        }

        /// <summary>The property in which the last look found codes of the matrix, or null.</summary>
        private string _detected;

        private void ProbeOne()
        {
            if (_probe.Step()) { Summarize(); return; }
            _count.Stop();
            _detected = _probe.Detected;
            _probe = null;
            _probed();
        }

        /// <summary>A table is open and its models have been looked at.</summary>
        private bool Ready()
        {
            if (_matrix == null) { return false; }
            if (_probe == null) { return true; }
            Tell("Still looking at the models; try again in a moment.");
            return false;
        }

        private void FillList()
        {
            _counts = new int?[_finds.Count];
            _in = new List<int>[_finds.Count];
            _errors = new string[_finds.Count];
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
            MatrixFind find = _finds[i];
            bool looking = _probe != null;
            bool failed = !looking && _errors[i] != null;
            row.SubItems[1].Text = looking ? "\u2026" : failed ? "search failed: " + _errors[i] : find.How(_in[i]);
            row.SubItems[2].Text = failed || !looking && !find.HasSearch ? "" : _counts[i].HasValue ? _counts[i].Value.ToString("N0", CultureInfo.CurrentCulture) : "\u2026";
            // The whole rule and the model names, for who wants them.
            row.ToolTipText = looking ? "" : find.Text + (_in[i] == null || _in[i].Count == 0 ? "" : "\nFound in: " + string.Join(", ", _in[i].Select(m => _models[m].Name).ToArray()));
            row.ForeColor = !looking && (!find.Usable || _counts[i] == 0) ? Color.FromArgb(0xC0, 0x40, 0x00) : SystemColors.WindowText;
        }

        private void StartCounting()
        {
            MatrixSuggestions.Wait(_matrix, _finds, _models, _memory.Parameter);
            for (int i = 0; i < _counts.Length; i++)
            {
                _counts[i] = _finds[i].Usable ? (int?)null : 0;
                _in[i] = null;
                _errors[i] = null;
                ShowRow(i);
            }
            _count.Start();
            Summarize();
        }

        /// <summary>One search per tick, so that the window stays usable.</summary>
        private void CountOne()
        {
            int i = Array.FindIndex(_counts, c => !c.HasValue);
            if (i < 0) { _count.Stop(); Summarize(); return; }
            try
            {
                int count = 0;
                var models = new SortedSet<int>();
                foreach (ModelItem item in _sets.Find(_finds[i].Search()))
                {
                    count++;
                    int model = _lookup.ModelOf(item);
                    if (model >= 0) { models.Add(model); }
                }
                _counts[i] = count;
                _in[i] = models.ToList();
            }
            catch (Exception ex)
            {
                _counts[i] = 0; // one bad search must not stop the others
                _errors[i] = ex.Message;
                Logger.Error("nw", "Matrix: counting '" + _matrix.Elements[i].Label + "': " + ex.Message);
            }
            ShowRow(i);
            Summarize();
        }

        private void Changed(IEnumerable<int> rows)
        {
            MatrixSuggestions.Wait(_matrix, _finds, _models, _memory.Parameter);
            foreach (int i in rows)
            {
                _memory.Finds[MatrixMemory.Key(_matrix, i)] = _finds[i];
                _counts[i] = _finds[i].Usable ? (int?)null : 0;
                _in[i] = null;
                _errors[i] = null;
                ShowRow(i);
            }
            _count.Start();
            Summarize();
        }

        private List<int> Selected()
        {
            var rows = new List<int>();
            foreach (int i in _list.SelectedIndices) { rows.Add(i); }
            return rows;
        }

        /// <summary>The 'Choose category' window, for one line or the same choice for several.</summary>
        private void Edit()
        {
            if (!Ready()) { return; }
            List<int> rows = Selected();
            if (rows.Count == 0) { Tell("Select an element of the table first."); return; }
            MatrixFind first = _finds[rows[0]];
            // Offered only when a model has it or the user chose it.
            string parameter = first.Parameter ?? MatrixSuggestions.ParameterOf(_matrix, _models) ?? _memory.Parameter;
            string title = rows.Count == 1 ? _matrix.Elements[rows[0]].Label : rows.Count.ToString(CultureInfo.InvariantCulture) + " elements";
            DialogResult answer;
            var next = new MatrixFind[rows.Count];
            using (var dialog = new CategoryDialog(_scale, title, first, parameter, Categories(), _models, rows.Count == 1))
            {
                answer = dialog.ShowDialog();
                if (answer == DialogResult.OK)
                {
                    for (int n = 0; n < rows.Count; n++)
                    {
                        MatrixFind before = _finds[rows[n]];
                        next[n] = MatrixFind.Chosen(before, dialog.Categories, dialog.Files, parameter == null ? null : before.Parameter ?? parameter, dialog.UseCode);
                        if (next[n] == null) { Tell("Tick at least one category."); return; }
                    }
                }
            }
            if (answer == DialogResult.Retry)
            {
                using (var dialog = new FindDialog(_scale, _matrix.Elements[rows[0]], first, parameter, SelectedProperties()))
                {
                    if (dialog.ShowDialog() != DialogResult.OK) { return; }
                    next[0] = dialog.Result;
                }
            }
            else if (answer != DialogResult.OK) { return; }
            for (int n = 0; n < rows.Count; n++)
            {
                next[n].Code = _matrix.Elements[rows[n]].Value;
                next[n].Models = _models;
                _finds[rows[n]] = next[n];
            }
            Changed(rows);
        }

        private MatrixCategories Categories()
        {
            if (_categories != null) { return _categories; }
            Cursor = Cursors.WaitCursor;
            try { _categories = MatrixCategories.Read<ModelItem>(_model, _lookup.FileRoots); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Matrix: reading the categories: " + ex);
                return MatrixCategories.Fallback();
            }
            finally { Cursor = Cursors.Default; }
            return _categories;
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
            if (!Ready()) { return; }
            List<int> rows = Selected();
            if (rows.Count < 2) { rows = Enumerable.Range(0, _finds.Count).ToList(); }
            // Said here, because one selected line means all of them.
            string name = TextPrompt.Pick("Use a parameter", "Parameter with the matrix code, for " + (rows.Count == _finds.Count ? "all " : "the selected ")
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " elements:",
                _matrix.Parameters.FirstOrDefault() ?? MatrixParameter.DefaultName, _matrix.Parameters, 100);
            if (string.IsNullOrWhiteSpace(name)) { return; }
            name = name.Trim();
            Probe(MatrixSuggestions.Names(_matrix).Concat(_finds.Select(f => f.Parameter)).Concat(new[] { name }), _finds.Select(f => f.Tab), () =>
            {
                bool found = _models.Any(m => m.Tabs.ContainsKey(name));
                foreach (MatrixFind f in _finds) { f.Models = _models; }
                if (rows.Count == _finds.Count) { _memory.Parameter = name; }
                if (!found)
                {
                    // The lines that find nothing wait under this name from now on.
                    MatrixSuggestions.Wait(_matrix, _finds, _models, _memory.Parameter);
                    foreach (int i in rows.Where(i => _finds[i].Waits))
                    {
                        MatrixFind next = _finds[i].Copy();
                        next.Parameter = name;
                        _finds[i] = next;
                        _memory.Finds[MatrixMemory.Key(_matrix, i)] = next;
                    }
                }
                else
                {
                    List<MatrixFind> suggested = MatrixSuggestions.For(_matrix, _models);
                    foreach (int i in rows)
                    {
                        // The category, or the rule of the user, stays for the models without the parameter.
                        MatrixFind next = (_finds[i].RuleUsable && !MatrixSuggestions.IsOldCode(_finds[i], _matrix.Elements[i]) ? _finds[i] : suggested[i]).Copy();
                        next.Parameter = name;
                        next.RuleOnly = false;
                        next.Code = _matrix.Elements[i].Value;
                        next.Models = _models;
                        _finds[i] = next;
                        _memory.Finds[MatrixMemory.Key(_matrix, i)] = next;
                    }
                }
                StartCounting();
                if (!found)
                {
                    Tell("No model here has a property '" + name + "'."
                        + (rows.Any(i => _finds[i].Waits) ? " Lines without a category are now searched by the code in it; double-click a line to choose a category instead." : "") + "\n\nTo use it, fill it in Revit (BIMRadar > Clashes > Clash matrix), export the NWC again and press Refresh in Navisworks."
                        + "\nIf it is on a tab of its own, select an item that has it and try again.");
                }
            });
        }

        private void OnlyInFiles()
        {
            if (!Ready()) { return; }
            List<int> rows = Selected();
            if (rows.Count == 0) { Tell("Select the elements first; hold Ctrl or Shift to select several."); return; }
            List<string> files = _models.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string text = TextPrompt.Pick("Only in files", "Only in model files whose name contains (several with ; between, empty for all files):",
                string.Join("; ", _finds[rows[0]].Files.ToArray()), files, 1000);
            if (text == null) { return; }
            foreach (int i in rows)
            {
                MatrixFind copy = _finds[i].Copy();
                copy.Files = FindDialog.Parts(text);
                copy.CodeFiles = FindDialog.Parts(text);
                copy.WholeNames = false; // typed: parts of names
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
                Matrix = _matrix, Finds = _finds, Counts = _counts, In = _in, Errors = _errors, Folder = _folder.Text, HardMm = hard, ClearanceMm = clearance, OnlyFilled = _filled.Checked,
                UpdateExisting = _update.Checked, PriorityInName = _prefix.Checked && _prefix.Enabled, File = _memory.File, Made = _memory.Made
            };
        }

        private void Summarize()
        {
            _create.Enabled = _matrix != null && _store != null && !_count.Enabled && !_broken;
            _notFound.Enabled = _matrix != null && !_count.Enabled && !_broken && _counts.All(c => c.HasValue);
            _old.Enabled = false;
            if (_matrix == null) { _summary.Text = _store == null ? "Clash tests need Navisworks Manage." : ""; return; }
            if (_probe != null) { _summary.Text = "Looking at the models\u2026 " + _probe.Done + " of " + _probing; return; }
            if (_count.Enabled) { _summary.Text = "Counting items\u2026 " + _counts.Count(c => c.HasValue) + " of " + _counts.Length; return; }
            if (_broken) { _summary.Text = "Looking at the models failed. Press 'Count again'."; return; }
            string ignored;
            List<MatrixTest> tests = MatrixTestsOp<ModelItem>.Wanted(Request(out ignored));
            int sets = tests.SelectMany(t => new[] { t.A, t.B }).Distinct().Count(), none = Enumerable.Range(0, _finds.Count).Count(i => _counts[i] == 0);
            int waiting = _finds.Count(f => f.Waits);
            _summary.Text = tests.Count.ToString("N0", CultureInfo.CurrentCulture) + " of " + _matrix.Tests.Count.ToString("N0", CultureInfo.CurrentCulture) + " tests, " + sets + " search sets."
                + (none == 0 ? "" : "  " + none + " element(s) find nothing.") + (waiting == 0 ? "" : "  " + waiting + " need a category (double-click).");
            List<string> unset = MatrixSuggestions.WithoutModel(_matrix, _models);
            if (unset.Count > 0) { _summary.Text += "\nNo model yet for " + string.Join(", ", unset.ToArray()) + ": set it in Disciplines."; }
            if (_store == null) { return; }
            // What Create would do to the tests that are there. A failure here must not stop the window.
            try
            {
                var op = new MatrixTestsOp<ModelItem>(Request(out ignored), _sets, NavisRules.For(_doc));
                MatrixChanges changes = op.Compare(_store);
                _summary.Text += "\n" + changes.Summary;
                _old.Enabled = op.Old(changes).Count > 0;
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Matrix: comparing with the tests: " + ex);
                _summary.Text += "\nThe tests that are there cannot be compared: " + ex.Message;
            }
        }

        /// <summary>One category for one element, picked in the Not found window.</summary>
        private void ChooseCategory(int element, string category)
        {
            MatrixFind before = _finds[element];
            string parameter = before.Parameter ?? MatrixSuggestions.ParameterOf(_matrix, _models);
            MatrixFind next = MatrixFind.Chosen(before, new[] { category }, null, parameter, parameter != null && !before.RuleOnly);
            next.Code = _matrix.Elements[element].Value;
            next.Models = _models;
            _finds[element] = next;
            Changed(new[] { element });
        }

        /// <summary>What an element finds now; null while it is counted.</summary>
        private string Outcome(int element)
        {
            if (_errors[element] != null) { return "The search failed: " + _errors[element]; }
            if (!_counts[element].HasValue) { return null; }
            int n = _counts[element].Value;
            return n == 0 ? _finds[element].How(_in[element]) + ": finds nothing in the loaded models."
                : _finds[element].How(_in[element]) + ": " + n.ToString("N0", CultureInfo.CurrentCulture) + " found. Press Create in the matrix window to update the set.";
        }

        private void ShowNotFound()
        {
            if (!Ready()) { return; }
            string ignored;
            using (var window = new MatrixNotFoundWindow(_scale, MatrixNotFound.Of(Request(out ignored)), _memory.File, Categories().Names, ChooseCategory, Outcome)) { window.ShowDialog(this); }
        }

        private void Create()
        {
            string problem;
            MatrixRequest request = Request(out problem);
            var op = new MatrixTestsOp<ModelItem>(request, _sets, NavisRules.For(_doc));
            problem = problem ?? op.MissingIn(_store);
            if (problem != null) { Tell(problem); return; }
            int count = MatrixTestsOp<ModelItem>.Wanted(request).Count;
            var arguments = new Dictionary<string, object> { { "matrix", _memory.File }, { "table", _matrix.Sheet }, { "dry_run", false } };
            Cursor = Cursors.WaitCursor;
            Plan plan;
            try { plan = op.BuildPlan(_store, arguments); }
            finally { Cursor = Cursors.Default; }
            string effect = MatrixTestsOp<ModelItem>.Effect(plan);
            if (effect == null)
            {
                Keep(request, op.Made);
                MatrixChanges changes = MatrixTestsOp<ModelItem>.Changes(plan);
                string notes = MatrixTestsOp<ModelItem>.Notes(changes);
                Tell("Nothing to change.\n\n" + changes.Summary + (notes.Length == 0 ? "" : "\n" + notes)
                    + (!changes.Update && changes.Matched.Any(x => x.Differs) ? "\n\nTick 'Change tests that exist already' to update them." : ""));
                return;
            }
            string after = "\n\nThe tests are not run." + (count > 200 ? " With this many tests it can take a few minutes." : "");
            if (MessageBox.Show(effect + after + "\n\nGo on?", Caption, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) { return; }
            // For the audit log.
            arguments["counts"] = MatrixTestsOp<ModelItem>.Counts(plan);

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
            Keep(request, op.Made);

            object value;
            var made = result.TryGetValue("result", out value) ? value as Dictionary<string, object> : null;
            if (made == null) { Tell("Nothing to change."); return; }
            Made = true;
            string left = MatrixTestsOp<ModelItem>.Notes(MatrixTestsOp<ModelItem>.Changes(plan));
            string done = made["testsCreated"] + " clash tests created, " + made["testsChanged"] + " changed, " + made["sets"] + " search sets written in '" + request.Folder + "'."
                + (left.Length == 0 ? "" : "\n" + left)
                + (made.ContainsKey("prioritiesProblem") ? "\n\nThe priorities were not saved: " + made["prioritiesProblem"] : "")
                + "\n\nNext: press Update All in Clash Detective to run them. Save the file as NWF to keep them.";
            int missed = MatrixNotFound.Of(request).Lines.Count;
            if (missed == 0) { Tell(done); return; }
            if (MessageBox.Show(done + "\n\n" + missed + " element(s) find nothing. Show the list?", Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            {
                ShowNotFound();
            }
        }

        // ------------------------------------------------------------------ tests the matrix no longer has

        /// <summary>What is recorded now: the file can have changed since the window opened.</summary>
        private List<MatrixMade> Recorded()
        {
            MatrixMemory saved = MatrixMemory.Load(_places);
            // Nothing readable on disk: what this window has.
            return saved.File == null && saved.Made.Count == 0 ? _memory.Made : saved.Made;
        }

        private void ShowOld()
        {
            if (!Ready()) { return; }
            string ignored;
            MatrixRequest request = Request(out ignored);
            request.Made = Recorded();
            var compare = new MatrixTestsOp<ModelItem>(request, _sets, NavisRules.For(_doc));
            List<MatrixOldTest> old;
            Cursor = Cursors.WaitCursor;
            try
            {
                old = compare.Old(compare.Compare(_store));
                MatrixTestsOp<ModelItem>.ReadReviews(_store, old);
            }
            finally { Cursor = Cursors.Default; }
            if (old.Count == 0)
            {
                Summarize();
                Tell("No test that BIMRadar made is missing from the matrix.");
                return;
            }
            List<MatrixOldTest> picked;
            using (var window = new OldTestsWindow(_scale, old, "'" + _matrix.Title + "' of " + Path.GetFileName(_memory.File)))
            {
                if (window.ShowDialog(this) != DialogResult.OK) { return; }
                picked = window.Picked;
            }
            Delete(request, picked);
        }

        private void Delete(MatrixRequest request, List<MatrixOldTest> picked)
        {
            request.Made = Recorded();
            var op = new DeleteOldTestsOp<ModelItem>(request, picked, _sets, NavisRules.For(_doc));
            var arguments = new Dictionary<string, object>
            {
                { "matrix", _memory.File }, { "table", _matrix.Sheet }, { "tests", picked.Select(t => (object)t.Name).ToList() }, { "dry_run", false }
            };
            Dictionary<string, object> result;
            Cursor = Cursors.WaitCursor;
            try { result = NavisWrites.Run<IClashTestStore<ModelItem>>(_doc, _store, op, arguments); } // asks before anything is deleted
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
            object value;
            var made = result.TryGetValue("result", out value) ? value as Dictionary<string, object> : null;
            if (made == null) { Tell("Nothing was deleted."); return; }
            Made = true;
            _memory.Made = op.Made;
            string notKept = _memory.Save(_places);
            if (notKept != null) { Logger.Error("nw", "Matrix: list of tests not saved after deleting: " + notKept); }
            Summarize();
            Tell(DeleteOldTestsOp<ModelItem>.Done(made)
                + (notKept == null ? "" : "\n\nThe list of tests BIMRadar made could not be saved (" + notKept + ")."));
        }

        /// <summary>Saves the choices and the tests BIMRadar made.</summary>
        private void Keep(MatrixRequest request, List<MatrixMade> made)
        {
            _memory.Folder = request.Folder;
            _memory.HardMm = request.HardMm;
            _memory.ClearanceMm = request.ClearanceMm;
            _memory.PriorityInName = _prefix.Checked;
            _memory.OnlyFilled = _filled.Checked;
            _memory.UpdateExisting = _update.Checked;
            _memory.Made = made;
            _memory.Disciplines = request.Matrix.Elements.Select(e => e.Discipline).Where(d => !string.IsNullOrEmpty(d))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string notKept = _memory.Save(_places);
            if (notKept != null)
            {
                Logger.Error("nw", "Matrix choices not saved: " + notKept);
                Tell("The list of tests BIMRadar made could not be saved (" + notKept + "). A later revision may not recognise them all.");
            }
            Summarize();
        }

        // ------------------------------------------------------------------ old tests

        /// <summary>One line per old test, none ticked. It only picks; the matrix window deletes.</summary>
        private sealed class OldTestsWindow : Form
        {
            private readonly ListView _list = new ListView { View = View.Details, CheckBoxes = true, FullRowSelect = true };
            private readonly Button _delete = new Button { Text = "Delete", Enabled = false };

            internal List<MatrixOldTest> Picked { get; private set; }

            internal OldTestsWindow(float scale, List<MatrixOldTest> tests, string matrix)
            {
                Func<int, int> px = v => (int)Math.Round(v * scale);
                Text = "Tests not in the matrix";
                Font = PanelTheme.Body;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MinimizeBox = false;
                MaximizeBox = false;
                ClientSize = new Size(px(700), px(420));
                var hint = new Label
                {
                    Text = "BIMRadar made these tests, but they are not in " + matrix + ". Tick the ones to delete. The search sets stay."
                        + (tests.Any(t => t.Review.Unsure) ? "\n+ means: not all could be read, there can be more." : "")
                };
                hint.SetBounds(px(10), px(8), px(680), px(40));
                _list.SetBounds(px(10), px(52), px(680), px(316));
                _list.Columns.Add("Clash test", px(340));
                _list.Columns.Add("Clashes", px(70), HorizontalAlignment.Right);
                _list.Columns.Add("Not New", px(70), HorizontalAlignment.Right);
                _list.Columns.Add("Comments or assigned", px(170), HorizontalAlignment.Right);
                _list.ShowItemToolTips = true;
                foreach (MatrixOldTest t in tests)
                {
                    string more = t.Review.Unsure ? "+" : "";
                    _list.Items.Add(new ListViewItem(new[]
                    {
                        t.Name, t.Review.Results.ToString("N0", CultureInfo.CurrentCulture), t.Review.NotNew.ToString("N0", CultureInfo.CurrentCulture),
                        t.Review.Noted.ToString("N0", CultureInfo.CurrentCulture) + more
                    }) { Tag = t, ToolTipText = t.Name });
                }
                _list.ItemChecked += (s, e) => _delete.Enabled = _list.CheckedItems.Count > 0;

                var all = new Button { Text = "Select all" };
                all.SetBounds(px(10), px(378), px(100), px(30));
                all.Click += (s, e) => { foreach (ListViewItem row in _list.Items) { row.Checked = true; } };
                _delete.SetBounds(px(495), px(378), px(95), px(30));
                _delete.Click += (s, e) =>
                {
                    Picked = _list.CheckedItems.Cast<ListViewItem>().Select(row => (MatrixOldTest)row.Tag).ToList();
                    if (Picked.Count > 0) { DialogResult = DialogResult.OK; }
                };
                var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
                close.SetBounds(px(595), px(378), px(95), px(30));
                CancelButton = close;
                Controls.AddRange(new Control[] { hint, _list, all, _delete, close });
            }
        }

        // ------------------------------------------------------------------ one element

        /// <summary>
        /// A tick list of the categories and one of the model files. Closes with Retry for 'Other rule'. What is made of
        /// the ticks is <see cref="MatrixFind.Chosen"/>.
        /// </summary>
        private sealed class CategoryDialog : Form
        {
            private readonly TextBox _filter = new TextBox { MaxLength = 200 };
            private readonly CheckedListBox _list = new CheckedListBox { CheckOnClick = true, IntegralHeight = false };
            private readonly CheckedListBox _files = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, HorizontalScrollbar = true };
            private readonly CheckBox _code = new CheckBox();
            private readonly List<string> _names = new List<string>();
            private readonly HashSet<string> _ticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<string> _before;
            private bool _filling;

            internal List<string> Categories { get { return _names.Where(_ticked.Contains).ToList(); } }
            internal bool UseCode { get { return _code.Checked; } }

            /// <summary>The ticked files; null when the ticks are as the window opened.</summary>
            internal List<string> Files
            {
                get
                {
                    List<string> now = _files.CheckedItems.Cast<string>().ToList();
                    return now.Count == _before.Count && now.All(n => _before.Contains(n, StringComparer.OrdinalIgnoreCase)) ? null : now;
                }
            }

            internal CategoryDialog(float scale, string title, MatrixFind find, string parameter, MatrixCategories categories, IList<MatrixModel> models, bool one)
            {
                Func<int, int> px = v => (int)Math.Round(v * scale);
                Text = "Choose category - " + title;
                Font = PanelTheme.Body;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MinimizeBox = false;
                MaximizeBox = false;
                ClientSize = new Size(px(460), px(560));

                string hint = categories.Known ? "No categories could be read from the models: these are the usual Revit names."
                    : categories.Partial ? "The models are very big: the usual Revit names are listed too." : "Tick one or more categories.";
                if (find.RuleUsable && !find.ByCategory) { hint += " This element has another rule; a ticked category replaces it."; }
                var label = new Label { Text = hint };
                label.SetBounds(px(12), px(8), px(436), px(36));
                var find1 = new Label { Text = "Find" };
                find1.SetBounds(px(12), px(50), px(40), px(20));
                _filter.SetBounds(px(56), px(46), px(392), px(26));
                _list.SetBounds(px(12), px(78), px(436), px(264));
                var only = new Label { Text = "Only in model files (none ticked = all)" };
                only.SetBounds(px(12), px(350), px(436), px(20));
                _files.SetBounds(px(12), px(372), px(436), px(110));
                Controls.AddRange(new Control[] { label, find1, _filter, _list, only, _files });

                if (find.ByCategory)
                {
                    foreach (string value in find.Values) { _ticked.Add(value); }
                }
                _names.AddRange(categories.Names);
                // What is chosen stays listed, also when no model has it now.
                _names.AddRange(_ticked.Where(t => !_names.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList());
                _names.Sort(StringComparer.OrdinalIgnoreCase);
                Fill();
                _filter.TextChanged += (s, e) => Fill();
                _list.ItemCheck += (s, e) =>
                {
                    if (_filling) { return; }
                    string name = (string)_list.Items[e.Index];
                    if (e.NewValue == CheckState.Checked) { _ticked.Add(name); } else { _ticked.Remove(name); }
                };

                _before = find.FilesAmong(models);
                foreach (string name in models.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    _files.Items.Add(name, _before.Contains(name, StringComparer.OrdinalIgnoreCase));
                }

                if (parameter != null)
                {
                    _code.Text = "Use the code (" + parameter + ") where a model has it";
                    _code.Checked = !find.RuleOnly && find.Parameter != null;
                    _code.SetBounds(px(12), px(488), px(436), px(24));
                    Controls.Add(_code);
                }

                var other = new Button { Text = "Other rule\u2026", DialogResult = DialogResult.Retry, Visible = one };
                other.SetBounds(px(12), px(520), px(110), px(28));
                var ok = new Button { Text = "OK" };
                ok.SetBounds(px(278), px(520), px(80), px(28));
                // Checked here, so that the ticks and the filter stay when something is missing.
                ok.Click += (s, e) =>
                {
                    if (MatrixFind.Chosen(find, Categories, Files, parameter, UseCode) == null) { Tell("Tick at least one category."); return; }
                    DialogResult = DialogResult.OK;
                };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
                cancel.SetBounds(px(368), px(520), px(80), px(28));
                Controls.AddRange(new Control[] { other, ok, cancel });
                AcceptButton = ok;
                CancelButton = cancel;
            }

            /// <summary>The names that fit the filter, with their ticks.</summary>
            private void Fill()
            {
                string text = _filter.Text.Trim();
                _filling = true;
                _list.BeginUpdate();
                try
                {
                    _list.Items.Clear();
                    foreach (string name in _names.Where(n => n.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0))
                    {
                        _list.Items.Add(name, _ticked.Contains(name));
                    }
                }
                finally
                {
                    _list.EndUpdate();
                    _filling = false;
                }
            }
        }

        /// <summary>
        /// Tab, property, condition, values and files of one element's rule, and whether the code goes first. The lists
        /// hold what the selected item has.
        /// </summary>
        private sealed class FindDialog : Form
        {
            private readonly ComboBox _tab = new ComboBox(), _property = new ComboBox(), _condition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            private readonly TextBox _values = new TextBox { MaxLength = 2000 }, _files = new TextBox { MaxLength = 1000 };
            private readonly List<PropertyRow> _rows;
            private readonly CheckBox _code = new CheckBox();

            internal MatrixFind Result { get; private set; }

            internal FindDialog(float scale, MatrixElement element, MatrixFind find, string parameter, List<PropertyRow> rows)
            {
                _rows = rows;
                Func<int, int> px = v => (int)Math.Round(v * scale);
                Text = element.Label;
                Font = PanelTheme.Body;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MinimizeBox = false;
                MaximizeBox = false;
                ClientSize = new Size(px(460), px(306));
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
                if (parameter != null)
                {
                    _code.Text = "Use the code where a model has " + parameter + "; the rule above is for the others";
                    _code.Checked = !find.RuleOnly && find.Parameter != null;
                    _code.SetBounds(px(12), px(y), px(436), px(24));
                    Controls.Add(_code);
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
                ok.SetBounds(px(278), px(266), px(80), px(28));
                ok.Click += (s, e) =>
                {
                    var next = new MatrixFind { Tab = _tab.Text.Trim(), Property = _property.Text.Trim(), Contains = _condition.SelectedIndex == 1, Values = Parts(_values.Text), Files = Parts(_files.Text) };
                    next.Parameter = _code.Checked ? parameter : null;
                    next.RuleOnly = parameter != null && !_code.Checked;
                    next.CodeFiles = find.CodeFiles.ToList();
                    next.WholeNames = find.WholeNames && next.Files.SequenceEqual(find.Files, StringComparer.OrdinalIgnoreCase);
                    bool codeAlone = _code.Checked && next.Values.Count == 0;
                    if (!codeAlone && !next.RuleUsable) { Tell("Fill in the tab, the property and at least one value."); return; }
                    Result = next;
                    DialogResult = DialogResult.OK;
                };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
                cancel.SetBounds(px(368), px(266), px(80), px(28));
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
