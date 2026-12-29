using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>
    /// Answering a clash from Revit: status, assignee and comment on the open card, sent to Navisworks or kept until it
    /// is open; and the report. The logic is in src/Shared.
    /// </summary>
    internal sealed partial class ClashesPane
    {
        private readonly AnswerStore _answers = new AnswerStore(AnswerStore.DefaultRoot());
        private readonly SentAnswers _sent = new SentAnswers();
        private List<ClashAnswer> _waiting = new List<ClashAnswer>();
        private string _user;
        private bool _sending, _reporting;
        /// <summary>What the Undo button takes back.</summary>
        private ClashAnswer _lastAnswer;

        /// <summary>The controls of the open card, and what was typed there so far.</summary>
        private FrameworkElement _answerBox;
        private string _draftKey, _draftStatus, _draftName, _draftComment;

        private static AnswerSender Sender()
        {
            var client = new HostClient(new DiscoverySessionCatalog(DiscoverySessionCatalog.DefaultDir), new PipeLinkFactory(),
                new NavisworksUpdateWindow.RevitLog(), null, AppProfile.Navisworks);
            return new AnswerSender(client, NavisworksUpdateWindow.IsNavisworksOpen);
        }

        private UIElement AnswerBox(ModelCard card)
        {
            var box = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Cursor = System.Windows.Input.Cursors.Arrow };
            // A click in here is not a click on the card.
            box.MouseLeftButtonUp += (s, e) => e.Handled = true;
            FeedCard c = card.Card;
            if (c.Items.Count == 0)
            {
                box.Children.Add(Text("To answer here: press Refresh in the Navisworks Clashes panel once, then this works.", 12, Muted, false));
                return box;
            }
            ModelTest test = Current;
            if (_draftKey != test.Key + "|" + c.Key)
            {
                _draftKey = test.Key + "|" + c.Key;
                _draftStatus = _draftName = _draftComment = null;
            }

            var status = new ComboBox { Padding = new Thickness(4, 2, 4, 2) };
            foreach (string s in ClashAnswer.Statuses) { status.Items.Add(s); }
            status.SelectedItem = _draftStatus;
            status.SelectionChanged += (s, e) => Safe(() => _draftStatus = status.SelectedItem as string);
            box.Children.Add(Row("Status", status, "Set", () =>
            {
                if (_draftStatus == null) { _note.Text = "Choose a status first."; return; }
                Send(card, ClashAnswer.StatusKind, _draftStatus);
            }));

            List<string> assigned = c.Items.Select(i => i.Assigned ?? "").Distinct().ToList();
            var name = new ComboBox { IsEditable = true, Padding = new Thickness(4, 2, 4, 2) };
            foreach (string n in test.Names) { name.Items.Add(n); }
            name.Text = _draftName ?? (assigned.Count == 1 ? assigned[0] : "");
            name.ToolTip = "Pick or type a name; empty clears";
            name.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => Safe(() => _draftName = name.Text)));
            box.Children.Add(Row("Assign", name, "Assign", () =>
            {
                string value = (name.Text ?? "").Trim();
                if (value.Length > ClashAnswer.MaxName) { _note.Text = "The name is too long."; return; }
                Send(card, ClashAnswer.AssignKind, value);
            }));

            var comment = new TextBox { Text = _draftComment ?? "", MaxLength = ClashAnswer.MaxComment, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(4, 2, 4, 2) };
            comment.TextChanged += (s, e) => Safe(() => _draftComment = comment.Text);
            box.Children.Add(Row("Comment", comment, "Add", () =>
            {
                if (comment.Text.Trim().Length == 0) { _note.Text = "Type a comment first."; return; }
                Send(card, ClashAnswer.CommentKind, comment.Text);
            }));

            box.Children.Add(Text((c.Items.Count == 1 ? "For the clash of this card." : "For all " + c.Items.Count + " clashes of this card.")
                + " Saved in Navisworks, not in the Revit model.", 11, Muted, false));
            box.IsEnabled = !_sending;
            _answerBox = box;
            return box;
        }

        private UIElement Row(string label, FrameworkElement input, string action, Action click)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            TextBlock name = Text(label, 12, Muted, false);
            name.Width = 62;
            name.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(name, Dock.Left);
            Button button = MakeButton(action, click);
            button.Width = 56;
            button.Padding = new Thickness(2, 2, 2, 2);
            button.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(name);
            row.Children.Add(button);
            row.Children.Add(input);
            return row;
        }

        /// <summary>'Waiting for Navisworks: …' on a card, with Remove on the open one.</summary>
        private void AddWaiting(StackPanel body, ModelCard card, bool open)
        {
            ModelTest test = Current;
            if (_waiting.Count == 0 || test == null) { return; }
            var ids = new HashSet<string>(card.Card.Items.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);
            foreach (ClashAnswer answer in _waiting.Where(a => string.Equals(a.Document, test.Document, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.TestId, test.TestId, StringComparison.OrdinalIgnoreCase) && a.Clashes.Any(c => ids.Contains(c.Id))))
            {
                TextBlock text = Text("Waiting for Navisworks: " + answer.Change
                    + (answer.Clashes.Count == ids.Count ? "" : " (" + Count(answer.Clashes.Count, "clash", "clashes") + ")"), 12, Accent, true);
                if (!open) { body.Children.Add(text); continue; }
                ClashAnswer one = answer;
                Button remove = MakeButton("Remove", () =>
                {
                    if (!_answers.Remove(one)) { _note.Text = "Navisworks is applying it now."; return; }
                    _waiting.Remove(one);
                    _note.Text = "Removed. Navisworks will not get it.";
                    Rebuild();
                });
                remove.Padding = new Thickness(6, 1, 6, 1);
                remove.Margin = new Thickness(4, 0, 0, 0);
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                row.MouseLeftButtonUp += (s, e) => e.Handled = true;
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(text);
                body.Children.Add(row);
            }
        }

        private void Send(ModelCard card, string kind, string value)
        {
            ModelTest test = Current;
            if (_sending || test == null) { return; }
            int count = card.Card.Items.Count;
            if (count > ClashAnswer.ConfirmAbove && MessageBox.Show("This changes " + count + " clashes. Continue?", "BIMRadar Clashes",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            Send(ClashAnswer.Create(test.Document, test.TestId, test.Name, card.Card, kind, value, _user, DateTime.UtcNow), null);
        }

        /// <summary>The last status or assignee, taken back in Navisworks (or in the waiting answers).</summary>
        private void UndoAnswer()
        {
            if (_sending || _lastAnswer == null) { return; }
            List<ClashAnswer> back = _lastAnswer.Undo(_user, DateTime.UtcNow);
            _lastAnswer = null;
            _undo.Visibility = Visibility.Collapsed;
            if (back.Count == 0) { _note.Text = "Nothing to take back."; return; }
            Send(back[0], new Queue<ClashAnswer>(back.Skip(1)));
        }

        /// <param name="undo">Null for a new answer; else what is still to be sent of an undo.</param>
        private void Send(ClashAnswer answer, Queue<ClashAnswer> undo)
        {
            _sending = true;
            _lastAnswer = null;
            _undo.Visibility = Visibility.Collapsed;
            _note.Text = "Sending\u2026";
            Rebuild();
            Task.Run(() =>
            {
                SendOutcome outcome = null;
                string message;
                try
                {
                    outcome = Sender().Run(answer, Environment.UserName);
                    message = outcome.Message;
                }
                catch (Exception ex)
                {
                    Logger.Error(Host.LastRoute, "Answer not sent: " + ex);
                    message = "Something went wrong: " + ex.Message + " Look at Navisworks before you answer again.";
                }
                try
                {
                    if (outcome != null && outcome.Keep.Count > 0)
                    {
                        ClashAnswer kept = answer.With(outcome.Keep);
                        kept.Id = null;
                        _answers.Save(kept);
                        _answers.Supersede(kept);
                    }
                    if (outcome != null && outcome.Sent.Count > 0) { _answers.Supersede(answer.With(outcome.Sent)); }
                }
                catch (Exception ex)
                {
                    Logger.Error(Host.LastRoute, "Answer not saved: " + ex);
                    message += " It could not be saved to wait: " + ex.Message;
                }
                Logger.Info(Host.LastRoute, "Answer " + answer.Kind + ": " + message);
                Dispatcher.BeginInvoke((Action)(() => Safe(() =>
                {
                    _sending = false;
                    if (outcome != null && outcome.Sent.Count > 0) { _sent.Add(answer.With(outcome.Sent), DateTime.UtcNow); }
                    if (outcome != null && outcome.Sent.Count + outcome.Keep.Count > 0 && answer.Kind == ClashAnswer.CommentKind) { _draftComment = null; }
                    _note.Text = message;
                    _answerBox = null;
                    _stamp = null; // the waiting files are read again
                    if (undo != null && undo.Count > 0) { Send(undo.Dequeue(), undo); return; }
                    if (undo == null && outcome != null && outcome.Sent.Count + outcome.Keep.Count > 0 && answer.Kind != ClashAnswer.CommentKind)
                    {
                        _lastAnswer = answer;
                        _undo.Visibility = Visibility.Visible;
                    }
                    Match();
                    Check();
                })));
            });
        }

        private void Report()
        {
            ModelTest test = Current;
            if (test != null) { Report(test.Document, test.TestId, DocumentNames.FileName(test.Document)); }
        }

        /// <param name="document">Null for the file that is open in Navisworks, with all its tests.</param>
        private void Report(string document, string testId, string name)
        {
            if (_reporting) { return; }
            _reporting = true;
            _report.IsEnabled = false;
            _note.Text = "Making the report\u2026";
            Task.Run(() =>
            {
                string message, other = null;
                bool made = false;
                try
                {
                    string why;
                    string path = Sender().Report(document, testId, out why, out other);
                    if (path == null) { message = why; }
                    else if (!File.Exists(path)) { message = "Navisworks wrote no file at " + path; }
                    else
                    {
                        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                        made = true;
                        message = "Report: " + path + (why == null ? "" : "\n" + why);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(Host.LastRoute, "Report: " + ex);
                    message = "No report: " + ex.Message;
                }
                Dispatcher.BeginInvoke((Action)(() => Safe(() =>
                {
                    _reporting = false;
                    _report.IsEnabled = Current != null;
                    _note.Text = message;
                    // The line below the cards is easily missed, and a button that seems to do nothing is worse.
                    if (other != null)
                    {
                        // Not the same clashes, so not done without asking.
                        string question = "This test comes from '" + name + "', which is not open in Navisworks. Open there now: '" + other + "'.\n\nMake a report of all tests of '" + other
                            + "' instead?\n\nFor the report of this test, open '" + name + "' in Navisworks first.";
                        if (MessageBox.Show(question, "Clash report", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) { Report(null, null, other); }
                    }
                    else if (!made) { MessageBox.Show(message, "Clash report", MessageBoxButton.OK, MessageBoxImage.Information); }
                })));
            });
        }
    }
}
