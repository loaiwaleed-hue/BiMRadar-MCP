using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>One table, Model file | Discipline, for the loaded models. Nothing is written until Save.</summary>
    internal sealed class DisciplinesWindow : Form
    {
        private readonly DisciplineStore _store;
        private readonly DisciplineFile _file;
        private readonly DisciplineMap _draft;
        private readonly List<string> _files = new List<string>();
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false };
        private readonly float _scale;

        /// <summary>True after Save wrote the file.</summary>
        internal bool Saved { get; private set; }
        internal string Path { get { return _file.Path; } }

        internal DisciplinesWindow(DisciplineStore store, IList<string> modelFiles)
        {
            _store = store;
            _file = store.Load();
            _draft = _file.Map.Copy();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in modelFiles) { if (seen.Add(DisciplineMap.ModelName(file))) { _files.Add(file); } }
            using (Graphics g = CreateGraphics()) { _scale = g.DpiX / 96f; }

            Text = "BIMRadar disciplines";
            Font = PanelTheme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(Px(560), Px(420));

            var hint = new Label
            {
                Text = _file.Problem ?? "Select one or more models, press Set discipline and type or pick a short name.",
                AutoSize = false
            };
            hint.SetBounds(Px(10), Px(8), Px(540), Px(36));
            _list.SetBounds(Px(10), Px(48), Px(540), Px(320));
            _list.Columns.Add("Model file", Px(370));
            _list.Columns.Add("Discipline", Px(145));
            _list.DoubleClick += (s, e) => Guard(SetSelected);

            var set = new Button { Text = "Set discipline\u2026", Enabled = _file.Problem == null };
            set.SetBounds(Px(10), Px(378), Px(130), Px(30));
            set.Click += (s, e) => Guard(SetSelected);
            var save = new Button { Text = "Save", Enabled = _file.Problem == null };
            save.SetBounds(Px(370), Px(378), Px(85), Px(30));
            save.Click += (s, e) => Guard(Save);
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(Px(465), Px(378), Px(85), Px(30));
            CancelButton = cancel;

            Controls.AddRange(new Control[] { hint, _list, set, save, cancel });
            Fill();
        }

        private int Px(int at96) { return (int)Math.Round(at96 * _scale); }

        /// <summary>No exception may reach the host from a window event.</summary>
        private static void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Disciplines window: " + ex);
                MessageBox.Show(ex.Message, "BIMRadar disciplines");
            }
        }

        private void Fill()
        {
            _list.Items.Clear();
            foreach (string file in _files)
            {
                _list.Items.Add(new ListViewItem(new[] { DocumentSummary.FileNameOf(file), _draft.Of(file) ?? "" }));
            }
        }

        private void SetSelected()
        {
            var selected = new List<int>();
            foreach (int i in _list.SelectedIndices) { selected.Add(i); }
            if (selected.Count == 0 || _file.Problem != null) { return; }
            string name = TextPrompt.Pick("Discipline",
                selected.Count == 1 ? "Discipline of this model (empty to clear):" : "Discipline of these " + selected.Count + " models (empty to clear):",
                _draft.Of(_files[selected[0]]) ?? "", _draft.Names(), DisciplineMap.MaxName);
            if (name == null) { return; }
            foreach (int i in selected) { _draft.Set(_files[i], name); }
            Fill();
            foreach (int i in selected) { _list.Items[i].Selected = true; }
        }

        private void Save()
        {
            try { _store.Save(_file, _draft); }
            catch (ClashRulesException ex)
            {
                MessageBox.Show(ex.Message, "BIMRadar disciplines");
                return;
            }
            Saved = true;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
