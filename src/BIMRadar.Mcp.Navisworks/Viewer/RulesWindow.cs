using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The project's clash rules as plain tables: the matrix, the priorities, and what was set on single tests.
    /// Nothing is written until Save.
    /// </summary>
    internal sealed class RulesWindow : Form
    {
        private readonly ClashRulesStore _store;
        private readonly ClashRulesFile _file;
        private readonly RulesDraft _draft;
        private readonly float _scale;
        private ListView _rules, _priorities, _tests;

        /// <summary>True after Save wrote the file.</summary>
        internal bool Saved { get; private set; }
        internal ClashRulesFile File { get { return _file; } }

        internal RulesWindow(ClashRulesStore store)
        {
            _store = store;
            _file = store.Load();
            _draft = new RulesDraft(_file.Rules);
            using (Graphics g = CreateGraphics()) { _scale = g.DpiX / 96f; }

            Text = "BIMRadar clash rules";
            Font = PanelTheme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(Px(820), Px(470));

            string where = _file.Problem ?? (_file.Path + (_file.Exists ? "  (" + _file.Place + ")" : "  (" + _file.Place + ", created on Save)"));
            var path = new Label { Text = where, AutoSize = false, AutoEllipsis = true };
            path.SetBounds(Px(10), Px(8), Px(800), Px(36));
            var hint = new Label { Text = "Enter what the project's BEP says. The first rule that matches a clash wins.", AutoSize = false };
            hint.SetBounds(Px(10), Px(46), Px(800), Px(20));

            var tabs = new TabControl();
            tabs.SetBounds(Px(10), Px(70), Px(800), Px(350));
            _rules = Page(tabs, "Rules", new[] { "Test or Side A / Side B", "Min overlap", "Priority", "Tolerance", "Responsible", "Source" },
                new[] { 270, 85, 80, 80, 100, 130 }, () => EditRule(-1), EditRule, i => { _draft.RemoveRule(i); return null; }, false);
            _priorities = Page(tabs, "Priorities", new[] { "Priority (most important first)", "Colour", "Needs attention" },
                new[] { 300, 120, 130 }, () => EditPriority(-1), EditPriority, _draft.RemovePriority, true);
            _tests = Page(tabs, "Set on tests", new[] { "Clash test", "Priority", "Responsible" },
                new[] { 300, 160, 200 }, null, null, i => { _draft.RemoveTest(i); return null; }, null);

            var save = new Button { Text = "Save", Enabled = _file.Problem == null };
            save.SetBounds(Px(630), Px(430), Px(85), Px(30));
            save.Click += (s, e) => Guard(Save);
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(Px(725), Px(430), Px(85), Px(30));
            CancelButton = cancel;

            Controls.AddRange(new Control[] { path, hint, tabs, save, cancel });
            Fill();
        }

        private int Px(int at96) { return (int)Math.Round(at96 * _scale); }

        /// <summary>No exception may reach the host from a window event.</summary>
        private static void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clash rules window: " + ex);
                Tell(ex.Message);
            }
        }

        private static void Tell(string message) { MessageBox.Show(message, "BIMRadar clash rules"); }

        /// <param name="movePriorities">Which list Move up / down works on; null for no moving.</param>
        private ListView Page(TabControl tabs, string title, string[] columns, int[] widths, Action add, Action<int> edit,
            Func<int, string> remove, bool? movePriorities)
        {
            var page = new TabPage(title);
            var list = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
            list.SetBounds(Px(6), Px(6), Px(780), Px(272));
            for (int i = 0; i < columns.Length; i++) { list.Columns.Add(columns[i], Px(widths[i])); }
            page.Controls.Add(list);

            int x = 6;
            Action<string, Action> button = (text, click) =>
            {
                var b = new Button { Text = text };
                b.SetBounds(Px(x), Px(286), Px(90), Px(28));
                b.Click += (s, e) => Guard(click);
                page.Controls.Add(b);
                x += 96;
            };
            Action<Action<int>> selected = action => { if (list.SelectedIndices.Count > 0) { action(list.SelectedIndices[0]); } };

            if (add != null) { button("Add", add); }
            if (edit != null)
            {
                button("Edit", () => selected(edit));
                list.DoubleClick += (s, e) => Guard(() => selected(edit));
            }
            button("Remove", () => selected(i =>
            {
                string problem = remove(i);
                if (problem != null) { Tell(problem); }
                Fill();
            }));
            if (movePriorities.HasValue)
            {
                bool priorities = movePriorities.Value;
                button("Move up", () => selected(i => Select(list, _draft.Move(priorities, i, -1))));
                button("Move down", () => selected(i => Select(list, _draft.Move(priorities, i, 1))));
            }
            tabs.TabPages.Add(page);
            return list;
        }

        private void Select(ListView list, int index)
        {
            Fill();
            if (index >= 0 && index < list.Items.Count) { list.Items[index].Selected = true; }
        }

        private void Fill()
        {
            _rules.Items.Clear();
            foreach (ClashRule r in _draft.Rules.Rules) { _rules.Items.Add(new ListViewItem(RulesDraft.Columns(r))); }
            _priorities.Items.Clear();
            foreach (ClashPriority p in _draft.Rules.Priorities)
            {
                _priorities.Items.Add(new ListViewItem(new[] { p.Name, p.Color ?? "", p.NeedsAttention ? "Yes" : "No" }));
            }
            _tests.Items.Clear();
            foreach (ClashTestOverride t in _draft.Rules.Tests)
            {
                _tests.Items.Add(new ListViewItem(new[] { t.Test, t.Priority ?? "", t.Responsible ?? "" }));
            }
        }

        private void Save()
        {
            try { _store.Save(_file, _draft.Rules); }
            catch (ClashRulesException ex)
            {
                Tell(ex.Message);
                return;
            }
            Saved = true;
            DialogResult = DialogResult.OK;
            Close();
        }

        // ------------------------------------------------------------------ the two small dialogs

        private void EditRule(int index)
        {
            ClashRule rule = index < 0 ? new ClashRule() : _draft.Rules.Rules[index];
            using (var dialog = new FieldsDialog(index < 0 ? "Add rule" : "Edit rule", _scale,
                "Give a clash test name, or one or both sides. '*' stands for any text."))
            {
                TextBox test = dialog.Box("Clash test", rule.Test);
                TextBox categoriesA = dialog.Box("Side A categories", string.Join(", ", rule.SideA.Categories.ToArray()));
                TextBox setA = dialog.Box("Side A search set", rule.SideA.Set);
                TextBox categoriesB = dialog.Box("Side B categories", string.Join(", ", rule.SideB.Categories.ToArray()));
                TextBox setB = dialog.Box("Side B search set", rule.SideB.Set);
                TextBox overlap = dialog.Box("Min overlap (mm)", Number(rule.MinOverlapMm));
                TextBox level = dialog.Box("Level", rule.Level);
                var priority = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
                foreach (ClashPriority p in _draft.Rules.Priorities) { priority.Items.Add(p.Name); }
                priority.Text = rule.Priority ?? "";
                dialog.Row("Priority", priority);
                TextBox tolerance = dialog.Box("Tolerance (mm)", Number(rule.ToleranceMm));
                TextBox responsible = dialog.Box("Responsible", rule.Responsible);
                TextBox source = dialog.Box("Source", rule.Source);
                dialog.Run(() =>
                {
                    double? min, allowed;
                    if (!RulesDraft.TryMm(overlap.Text, out min)) { return "Min overlap must be a number of millimetres."; }
                    if (!RulesDraft.TryMm(tolerance.Text, out allowed)) { return "Tolerance must be a number of millimetres."; }
                    var next = new ClashRule
                    {
                        Test = Value(test),
                        MinOverlapMm = min,
                        Level = Value(level),
                        Priority = priority.Text.Trim().Length == 0 ? null : priority.Text.Trim(),
                        ToleranceMm = allowed,
                        Responsible = Value(responsible),
                        Source = Value(source)
                    };
                    next.SideA.Categories.AddRange(RulesDraft.Names(categoriesA.Text));
                    next.SideA.Set = Value(setA);
                    next.SideB.Categories.AddRange(RulesDraft.Names(categoriesB.Text));
                    next.SideB.Set = Value(setB);
                    return _draft.SaveRule(index, next);
                });
            }
            Fill();
        }

        private static string Value(TextBox box) { return box.Text.Trim().Length == 0 ? null : box.Text.Trim(); }

        private static string Number(double? mm) { return mm.HasValue ? LengthUnits.Text(mm.Value) : ""; }

        private void EditPriority(int index)
        {
            ClashPriority priority = index < 0 ? new ClashPriority() : _draft.Rules.Priorities[index];
            string color = priority.Color;
            using (var dialog = new FieldsDialog(index < 0 ? "Add priority" : "Edit priority", _scale,
                "Use the name the project's BEP uses."))
            {
                TextBox name = dialog.Box("Name", priority.Name);
                var pick = new Button { Text = "Choose\u2026", BackColor = PanelTheme.Of(color) };
                pick.ForeColor = PanelTheme.On(pick.BackColor);
                pick.Click += (s, e) => Guard(() =>
                {
                    using (var colors = new ColorDialog { Color = pick.BackColor })
                    {
                        if (colors.ShowDialog() != DialogResult.OK) { return; }
                        Color c = colors.Color;
                        color = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
                        pick.BackColor = c;
                        pick.ForeColor = PanelTheme.On(c);
                    }
                });
                dialog.Row("Colour", pick);
                var attention = new CheckBox { Text = "Count these in \"need attention\"", Checked = priority.NeedsAttention };
                dialog.Row("", attention);
                dialog.Run(() => _draft.SavePriority(index, name.Text, color, attention.Checked));
            }
            Fill();
        }

        /// <summary>Labelled rows, OK and Cancel. OK stays in the dialog while the check returns a problem.</summary>
        private sealed class FieldsDialog : Form
        {
            private readonly float _scale;
            private int _y = 40;

            internal FieldsDialog(string title, float scale, string hint)
            {
                _scale = scale;
                Text = title;
                Font = PanelTheme.Body;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MinimizeBox = false;
                MaximizeBox = false;
                var label = new Label { Text = hint, AutoSize = false };
                label.SetBounds(Px(12), Px(10), Px(420), Px(26));
                Controls.Add(label);
            }

            private int Px(int at96) { return (int)Math.Round(at96 * _scale); }

            internal TextBox Box(string label, string value)
            {
                var box = new TextBox { MaxLength = 1000, Text = value ?? "" };
                Row(label, box);
                return box;
            }

            internal void Row(string label, Control control)
            {
                var text = new Label { Text = label, AutoSize = false };
                text.SetBounds(Px(12), Px(_y + 3), Px(130), Px(22));
                control.SetBounds(Px(146), Px(_y), Px(286), Px(26));
                Controls.Add(text);
                Controls.Add(control);
                _y += 32;
            }

            internal void Run(Func<string> check)
            {
                var ok = new Button { Text = "OK" };
                ok.SetBounds(Px(262), Px(_y + 6), Px(80), Px(28));
                ok.Click += (s, e) => Guard(() =>
                {
                    string problem = check();
                    if (problem != null) { Tell(problem); return; }
                    DialogResult = DialogResult.OK;
                    Close();
                });
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
                cancel.SetBounds(Px(352), Px(_y + 6), Px(80), Px(28));
                Controls.Add(ok);
                Controls.Add(cancel);
                AcceptButton = ok;
                CancelButton = cancel;
                ClientSize = new Size(Px(444), Px(_y + 46));
                ShowDialog();
            }
        }
    }
}
