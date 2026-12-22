using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;
using TaskDialogIcon = Autodesk.Revit.UI.TaskDialogIcon;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using UIApplication = Autodesk.Revit.UI.UIApplication;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>Small dialog to type or pick the team routines folder. Shows nothing but the path; the caller writes it to settings.json.</summary>
    internal sealed class TeamFolderDialog : Window
    {
        private readonly TextBox _path;

        /// <summary>The folder as typed (empty = no team folder). Valid after the dialog returned true.</summary>
        internal string FolderText { get; private set; }

        private sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            private readonly IntPtr _handle;
            internal Win32Owner(IntPtr handle) { _handle = handle; }
            public IntPtr Handle { get { return _handle; } }
        }

        internal TeamFolderDialog(IntPtr owner, string current)
        {
            UiTheme.StyleWindow(this, owner, "Team routines folder");
            Width = 560;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock
            {
                Text = "Routines in this folder are listed next to your own, labelled \"team\". Everyone who sets the same folder sees the same routines. "
                     + "The folder must already exist (it is never created for you). If you cannot write there, the routines can still be run and copied to your own list.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiTheme.Muted
            });
            root.Children.Add(new TextBlock { Text = "Folder", Margin = new Thickness(0, 12, 0, 2), FontWeight = FontWeights.SemiBold });

            var row = new DockPanel();
            var browse = UiTheme.MakeButton("Browse…", false, 80);
            browse.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(browse, Dock.Right);
            _path = UiTheme.MakeBox(false, false);
            _path.Text = current ?? "";
            row.Children.Add(browse);
            row.Children.Add(_path);
            root.Children.Add(row);
            root.Children.Add(new TextBlock
            {
                Text = "A network path such as \\\\server\\share\\routines works. Environment variables like %USERPROFILE% are allowed. Leave empty for no team folder.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiTheme.Muted,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var clear = UiTheme.MakeButton("No team folder", false, 100);
            clear.Click += (s, e) => _path.Text = "";
            var ok = UiTheme.MakeButton("Save", true, 84);
            ok.IsDefault = true;
            var cancel = UiTheme.MakeButton("Cancel", false, 84);
            cancel.IsCancel = true;
            buttons.Children.Add(clear);
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);
            Content = root;

            browse.Click += (s, e) => Browse(this, _path);

            ok.Click += (s, e) =>
            {
                string text = _path.Text.Trim();
                if (!ConfirmFolder(text)) { return; }
                FolderText = text;
                DialogResult = true;
            };
        }

        /// <summary>The folder picker (also used by the Settings window): puts the chosen folder into <paramref name="path"/>.</summary>
        internal static void Browse(Window owner, TextBox path)
        {
            using (var picker = new System.Windows.Forms.FolderBrowserDialog())
            {
                picker.Description = "Choose the team routines folder";
                picker.ShowNewFolderButton = false;
                string start = Environment.ExpandEnvironmentVariables(path.Text.Trim());
                try { if (start.Length > 0 && Directory.Exists(start)) { picker.SelectedPath = start; } } catch (Exception) { }
                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(owner).Handle;
                if (picker.ShowDialog(new Win32Owner(handle)) == System.Windows.Forms.DialogResult.OK) { path.Text = picker.SelectedPath; }
            }
        }

        /// <summary>True when the folder may be saved: empty, existing, or missing and the person says to save it anyway.</summary>
        internal static bool ConfirmFolder(string text)
        {
            if (text.Length == 0) { return true; }
            bool exists;
            try { exists = Directory.Exists(Environment.ExpandEnvironmentVariables(text)); } catch (Exception) { exists = false; }
            if (exists) { return true; }
            var td = new TaskDialog("BIMRadar Routines");
            td.MainInstruction = "That folder was not found.";
            td.MainContent = "Save it anyway? (A network share that is offline right now still works later. The folder is never created for you.)";
            td.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            td.DefaultButton = TaskDialogResult.No;
            return td.Show() == TaskDialogResult.Yes;
        }
    }
}
