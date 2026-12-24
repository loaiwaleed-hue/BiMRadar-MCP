using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Shared;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using UIApplication = Autodesk.Revit.UI.UIApplication;

namespace BIMRadar.Mcp.Revit.SettingsUi
{
    /// <summary>
    /// BIMRadar -> MCP Settings: the four permission switches and the team routines folder, as they are in settings.json right now. Save writes the file safely
    /// (<see cref="SettingsStore.Save"/>); it is read again at every tool call, so a change applies at once. Both delivery routes open it with <see cref="Open"/>.
    /// </summary>
    public sealed class SettingsWindow : Window
    {
        private const string SwitchTemplate =
              "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>"
            + "<StackPanel Orientation='Horizontal' Background='Transparent'>"
            + "<Border x:Name='Track' Width='38' Height='20' CornerRadius='10' Background='#90A0B0' BorderThickness='2' BorderBrush='Transparent' VerticalAlignment='Top'>"
            + "<Ellipse x:Name='Thumb' Width='12' Height='12' Fill='White' HorizontalAlignment='Left' Margin='2,0'/>"
            + "</Border>"
            + "<ContentPresenter Margin='10,0,0,0'/>"
            + "</StackPanel>"
            + "<ControlTemplate.Triggers>"
            + "<Trigger Property='IsChecked' Value='True'>"
            + "<Setter TargetName='Track' Property='Background' Value='#3080F0'/>"
            + "<Setter TargetName='Thumb' Property='HorizontalAlignment' Value='Right'/>"
            + "</Trigger>"
            + "<Trigger Property='IsKeyboardFocused' Value='True'>"
            + "<Setter TargetName='Track' Property='BorderBrush' Value='#203040'/>"
            + "</Trigger>"
            + "</ControlTemplate.Triggers>"
            + "</ControlTemplate>";

        private readonly UIApplication _uiapp;
        private readonly SettingsStore _store = new SettingsStore(SettingsStore.DefaultPath());
        private readonly CheckBox _writes;
        private readonly CheckBox _delete;
        private readonly CheckBox _runCode;
        private readonly CheckBox _overwrite;
        private readonly TextBox _team = UiTheme.MakeBox(false, false);
        private readonly TextBlock _problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Orange, FontWeight = FontWeights.SemiBold, Visibility = Visibility.Collapsed };
        private string _storedTeam = "";

        /// <summary>Opens the window and waits until it is closed. Call on Revit's API thread. Never throws.</summary>
        public static void Open(UIApplication uiapp)
        {
            try
            {
                new SettingsWindow(uiapp).ShowDialog();
            }
            catch (Exception ex)
            {
                Logger.Error("settings", "Settings window failed: " + ex);
                TaskDialog.Show("BIMRadar MCP Settings", "Settings could not be opened: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private SettingsWindow(UIApplication uiapp)
        {
            _uiapp = uiapp;
            UiTheme.StyleWindow(this, RoutineRunFlow.OwnerHandle(uiapp), "BIMRadar MCP Settings");
            Width = 560;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;

            McpSettings now = _store.Load();

            var root = new StackPanel { Margin = new Thickness(18) };
            root.Children.Add(new TextBlock { Text = "What Claude may do", FontSize = 16, FontWeight = FontWeights.SemiBold });
            root.Children.Add(new TextBlock
            {
                Text = "Previews, one Ctrl+Z per action and the audit log stay on whatever you choose here. Running a routine from the ribbon yourself does not need these switches.",
                TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Muted, Margin = new Thickness(0, 2, 0, 6)
            });
            _problem.Margin = new Thickness(0, 4, 0, 4);
            root.Children.Add(_problem);

            _writes = AddSwitch(root, Switches.Writes, "Create, edit, move and rename elements. Off also stops deleting and applying code.", now.AllowWrites);
            _delete = AddSwitch(root, Switches.Delete, "Delete elements and saved routines.", now.AllowDelete);
            _runCode = AddSwitch(root, Switches.RunCode, "Claude may write, save and run C# code inside Revit, with your full user rights.", now.AllowRunCode);
            _overwrite = AddSwitch(root, Switches.ExportOverwrite, "Replace a file that already exists (cannot be undone). New export files never need this.", now.AllowExportOverwrite);

            root.Children.Add(new TextBlock { Text = "Team routines folder", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 2) });
            var row = new DockPanel();
            var clear = UiTheme.MakeButton("Clear", false, 60);
            DockPanel.SetDock(clear, Dock.Right);
            var browse = UiTheme.MakeButton("Browse…", false, 80);
            browse.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(browse, Dock.Right);
            _storedTeam = (_store.StoredTeamRoutinesFolder() ?? "").Trim();
            _team.Text = _storedTeam;
            clear.Click += (s, e) => _team.Text = "";
            browse.Click += (s, e) => TeamFolderDialog.Browse(this, _team);
            row.Children.Add(clear);
            row.Children.Add(browse);
            row.Children.Add(_team);
            root.Children.Add(row);
            root.Children.Add(UiTheme.Label("Optional. Its routines are listed next to your own. Leave empty for no team folder."));

            var path = UiTheme.Label("Saved in " + _store.Path);
            path.Margin = new Thickness(0, 14, 0, 0);
            path.FontSize = 11;
            root.Children.Add(path);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var reset = UiTheme.MakeButton("Reset settings", false, 110);
            reset.ToolTip = "All switches on again; the team folder is kept";
            reset.Margin = new Thickness(0);
            reset.Click += (s, e) => Reset();
            var cancel = UiTheme.MakeButton("Cancel", false, 84);
            cancel.IsCancel = true;
            var save = UiTheme.MakeButton("Save", true, 84);
            save.IsDefault = true;
            save.Click += (s, e) => Save();
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
            DockPanel.SetDock(reset, Dock.Left);
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(reset);
            bottom.Children.Add(buttons);
            root.Children.Add(bottom);
            Content = root;

            ShowState(now);
        }

        private void ShowState(McpSettings now)
        {
            if (now.Problem != null)
            {
                ShowProblem("The settings could not be read, so switches that cannot be read are off: " + now.Problem + ". Press Reset settings to repair them.");
            }
            else if (now.TeamFolderProblem != null) { ShowProblem(now.TeamFolderProblem); }
        }

        private void Reset()
        {
            var td = new TaskDialog("BIMRadar MCP Settings");
            td.MainInstruction = "Reset the settings?";
            td.MainContent = "All four switches are turned on again. The team routines folder is kept.";
            td.CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Ok | Autodesk.Revit.UI.TaskDialogCommonButtons.Cancel;
            td.DefaultButton = Autodesk.Revit.UI.TaskDialogResult.Cancel;
            if (td.Show() != Autodesk.Revit.UI.TaskDialogResult.Ok) { return; }

            string note;
            string problem = _store.Reset(DateTime.Now, out note);
            if (problem != null) { ShowProblem("Not reset: " + problem); return; }

            McpSettings now = _store.Load();
            _writes.IsChecked = now.AllowWrites;
            _delete.IsChecked = now.AllowDelete;
            _runCode.IsChecked = now.AllowRunCode;
            _overwrite.IsChecked = now.AllowExportOverwrite;
            _storedTeam = (_store.StoredTeamRoutinesFolder() ?? "").Trim();
            _team.Text = _storedTeam;
            _problem.Visibility = Visibility.Collapsed;
            ShowState(now);
            if (note != null) { ShowProblem(note); }
            Audit(now.AllowWrites, now.AllowDelete, now.AllowRunCode, now.AllowExportOverwrite, false);
            RoutinesRibbon.RefreshNow();
        }

        private static CheckBox AddSwitch(StackPanel root, string name, string detail, bool on)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = detail, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 });
            var box = new CheckBox
            {
                Content = text,
                IsChecked = on,
                Foreground = UiTheme.Ink,
                Margin = new Thickness(0, 8, 0, 0),
                Template = (ControlTemplate)XamlReader.Parse(SwitchTemplate)
            };
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            root.Children.Add(box);
            return box;
        }

        private void ShowProblem(string text)
        {
            _problem.Text = text;
            _problem.Visibility = Visibility.Visible;
        }

        private void Save()
        {
            string team = _team.Text.Trim();
            bool teamChanged = team != _storedTeam;
            if (teamChanged && !TeamFolderDialog.ConfirmFolder(team)) { return; }

            bool writes = _writes.IsChecked == true, delete = _delete.IsChecked == true, runCode = _runCode.IsChecked == true, overwrite = _overwrite.IsChecked == true;
            string problem = _store.Save(writes, delete, runCode, overwrite, teamChanged ? team : null);
            if (problem != null)
            {
                ShowProblem("Not saved: " + problem);
                return;
            }
            Audit(writes, delete, runCode, overwrite, teamChanged);
            if (teamChanged) { RoutinesRibbon.RefreshNow(); }
            DialogResult = true;
        }

        private void Audit(bool writes, bool delete, bool runCode, bool overwrite, bool teamChanged)
        {
            try
            {
                var args = new Dictionary<string, object>
                {
                    { "source", "ribbon" }, { "allowWrites", writes }, { "allowDelete", delete }, { "allowRunCode", runCode },
                    { "allowExportOverwrite", overwrite }, { "teamFolderChanged", teamChanged }
                };
                string model = _uiapp.ActiveUIDocument != null ? _uiapp.ActiveUIDocument.Document.Title : "(no document)";
                SafetyService.Audit(model, "settings", args, false, "saved", "permission switches saved from the Settings window", null);
            }
            catch (Exception ex) { Logger.Error("settings", "Audit of a settings change failed: " + ex.Message); }
        }
    }
}
