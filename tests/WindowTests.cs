using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using RPGMakerUtils.Views;
using RPGMakerUtils.ViewModels;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;

namespace RPGMakerUtils.Tests
{
    internal static partial class GameFileTests
    {
        private sealed class GateProbe : CommonViewModel
        {
            internal Task Run(Func<Task> work) => RunExclusiveAsync(work);
        }

        private static IEnumerable<T> VisualChildren<T>(DependencyObject parent) where T : FrameworkElement
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is T typed) yield return typed;
                foreach (var nested in VisualChildren<T>(child)) yield return nested;
            }
        }

        private static void CheckPageLayout(MainWindow window, TabControl tabs)
        {
            var surface = (FrameworkElement)window.Content;
            foreach (var size in new[] { new Size(584, 410), new Size(944, 600) })
            {
                foreach (TabItem tab in tabs.Items)
                {
                    tabs.SelectedItem = tab;
                    surface.Measure(size);
                    surface.Arrange(new Rect(size));
                    surface.UpdateLayout();
                    var host = (ContentPresenter)tabs.Template.FindName("PART_SelectedContentHost", tabs);
                    Check(host.Content == tab.Content && host.ActualWidth >= 300 && host.ActualHeight >= 160,
                        "Page did not fit the workspace: " + tab.Header);
                    var page = (FrameworkElement)tab.Content;
                    foreach (var button in VisualChildren<Button>(page).Where(b => b.Command != null))
                    {
                        if (button.ActualWidth == 0) continue;
                        var bounds = button.TransformToAncestor(surface).TransformBounds(new Rect(button.RenderSize));
                        Check(bounds.Left >= 0 && bounds.Right <= surface.ActualWidth + 1,
                            "Command clipped horizontally: " + button.Content);
                        var toolbar = button.Parent as WrapPanel;
                        if (toolbar != null && DockPanel.GetDock(toolbar) == Dock.Bottom)
                            Check(bounds.Top >= 0 && bounds.Bottom <= surface.ActualHeight + 1, "Command clipped vertically: " + button.Content);
                    }
                }
            }
            tabs.SelectedIndex = 0;
            surface.UpdateLayout();
        }

        private static void CheckPageControls(TabControl tabs, string root)
        {
            tabs.SelectedIndex = 1;
            tabs.UpdateLayout();
            var plugin = (TranslationPluginUserControl)((TabItem)tabs.SelectedItem).Content;
            var picker = (ComboBox)plugin.FindName("VersionPicker");
            var pluginModel = (TranslationPluginViewModel)plugin.DataContext;
            Check((string)picker.SelectedValue == PluginVersions.ComprehensiveTranslation, "Wrong default plugin in the selector");
            picker.SelectedIndex = 2;
            Check(pluginModel.SelectedPluginVersion == PluginVersions.FasterTranslation, "Plugin selection did not reach the installer");

            tabs.SelectedIndex = 6;
            tabs.UpdateLayout();
            var editor = (Utf8UserControl)((TabItem)tabs.SelectedItem).Content;
            var save = (Button)editor.FindName("SaveButton");
            var input = (TextBox)editor.FindName("InputTextBox");
            Check(!save.IsEnabled, "Empty editor can overwrite a file");
            string path = Path.Combine(root, "编码.txt");
            File.WriteAllText(path, "原始文本", Encoding.Unicode);
            editor.OpenTextFile(path);
            Check(input.Text == "原始文本" && save.IsEnabled, "Text or encoding was not loaded");
            input.Text = "已经修改";
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(File.ReadAllBytes(path).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("已经修改"))),
                "Editor did not overwrite the selected file as UTF-8");
            tabs.SelectedIndex = 0;
            tabs.UpdateLayout();
        }

        private static SearchPasswordViewModel CheckLoadedPages(MainWindow window, TabControl tabs, string root)
        {
            var dictionary = Write(root, "界面词典.json", "{\"Hero\":\"骑士\"}");
            window.ImportDroppedPath(dictionary, true);
            tabs.UpdateLayout();
            var import = (ImportUserControl)((TabItem)tabs.Items[0]).Content;
            Check(((TextBlock)import.FindName("SelectedDictionary")).Text == Path.GetFileName(dictionary), "Dictionary label stayed empty");
            var name = (TextBlock)tabs.Template.FindName("GameName", tabs);
            Check(name.Text == Path.GetFileName(Path.GetDirectoryName(root)), "Game name is missing from the header");
            var engine = (Border)tabs.Template.FindName("EngineBadge", tabs);
            Check(engine.Visibility == Visibility.Visible && ((TextBlock)engine.Child).Text == "MV", "Wrong engine in the workspace header");

            tabs.SelectedIndex = 2;
            tabs.UpdateLayout();
            var translation = (TranslateUserControl)((TabItem)tabs.SelectedItem).Content;
            var files = VisualChildren<DataGrid>(translation).Single();
            Check(files.Items.OfType<GameDataFile>().Any(file => file.FileName == "Actors.json")
                && ((TranslateViewModel)translation.DataContext).TranslateCommand.CanExecute(null), "Game data did not reach translation");

            tabs.SelectedIndex = 5;
            tabs.UpdateLayout();
            var page = (SearchPasswordUserControl)((TabItem)tabs.SelectedItem).Content;
            var passwords = (SearchPasswordViewModel)page.DataContext;
            var candidate = new PasswordDialog { Password = "1234", LastDialog = "宝箱提示" };
            passwords.PasswordDialogs.Add(candidate);
            VisualChildren<DataGrid>(page).Single().SelectedItem = candidate;
            Check(passwords.CopySelectedCommand.CanExecute(null), "Selecting a result did not enable copying");
            tabs.SelectedIndex = 0;
            tabs.UpdateLayout();
            return passwords;
        }

        private static void FinishUiTask(Task task)
        {
            while (!task.IsCompleted) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            task.GetAwaiter().GetResult();
        }

        private static Slider CheckMovementSpeedControls(MainWindow window, TabControl tabs, string root)
        {
            tabs.SelectedIndex = 4;
            tabs.UpdateLayout();
            var page = (AddCheatUserControl)((TabItem)tabs.SelectedItem).Content;
            var model = (AddCheatViewModel)page.DataContext;
            var slider = (Slider)page.FindName("MovementSpeedSlider");
            Check(slider.Minimum == 1 && slider.Maximum == 10 && slider.TickFrequency == 0.5 && slider.IsSnapToTickEnabled,
                "Desktop speed range differs from the in-game slider");
            var apply = VisualChildren<Button>(page).Single(b => b.Command == model.ApplyMovementSpeedCommand);
            var release = VisualChildren<Button>(page).Single(b => b.Command == model.ReleaseMovementSpeedCommand);
            Check(slider.Value == 5 && !slider.IsEnabled && !apply.IsEnabled && !release.IsEnabled, "Speed controls enabled without a menu");

            GameModifications.AddCheat(root, RPGMakerVersion.MV);
            window.ImportDroppedPath(Path.GetDirectoryName(root), true);
            Check(slider.IsEnabled && apply.IsEnabled && !release.IsEnabled, "Installed menu did not enable speed controls");
            slider.Value = 5.5;
            FinishUiTask(model.ApplyMovementSpeedCommand.ExecuteAsync(null));
            var saved = CheatMovementSpeed.Load(root, RPGMakerVersion.MV);
            Check(saved.IsFixed && saved.Speed == 5.5 && !apply.IsEnabled && release.IsEnabled, "Slider or apply binding failed");
            Check(VisualChildren<TextBlock>(page).Any(t => t.Text.Contains("已固定为")), "Fixed-speed status did not update");
            slider.Value = 6;
            Check(apply.IsEnabled, "A different speed could not be applied");
            FinishUiTask(model.ReleaseMovementSpeedCommand.ExecuteAsync(null));
            Check(!CheatMovementSpeed.Load(root, RPGMakerVersion.MV).IsFixed && slider.Value == 5.5
                && apply.IsEnabled && !release.IsEnabled, "Release did not update the bound page");
            return slider;
        }

        private static void WindowGate(string root)
        {
            var app = new App();
            app.InitializeComponent();
            var window = new MainWindow();
            var previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                var tabs = (TabControl)window.FindName("PageTabs");
                Check(tabs.Items.Count == 8, "Missing feature pages");
                CheckPageLayout(window, tabs);
                CheckPageControls(tabs, root);
                var import = (ImportViewModel)((FrameworkElement)((TabItem)tabs.Items[0]).Content).DataContext;
                var attached = import.ImportGameCommand;
                var main = (MainViewModel)window.DataContext;
                string first = Path.GetDirectoryName(root);
                string second = Path.Combine(first, "second-game");
                Write(second, "js/plugins.js", Plugins);
                window.ImportDroppedPath(first, true);
                Check(main.GamePath == first && attached.CanExecute(null), "Initial game not imported");
                var passwords = CheckLoadedPages(window, tabs, root);
                var speedSlider = CheckMovementSpeedControls(window, tabs, root);
                var done = new TaskCompletionSource<bool>();
                var gate = new GateProbe();
                var task = gate.Run(() => done.Task);
                Check(main.IsRunning && !attached.CanExecute(null) && ReferenceEquals(attached, import.ImportGameCommand), "Bound command did not disable");
                Check(!speedSlider.IsEnabled, "Speed controls stayed available during another operation");
                window.ImportDroppedPath(second, true);
                bool entered = false;
                gate.Run(() => { entered = true; return Task.CompletedTask; }).GetAwaiter().GetResult();
                Check(main.GamePath == first && !entered, "Operation changed game or allowed a duplicate");
                done.SetResult(true);
                FinishUiTask(task);
                Check(!main.IsRunning && attached.CanExecute(null), "Commands still disabled");
                window.ImportDroppedPath(second, true);
                Check(main.GamePath == second, "Import failed after release");
                Check(!speedSlider.IsEnabled && speedSlider.Value == 5, "Previous game speed carried over to another game");
                Check(passwords.PasswordDialogs.Count == 0 && !passwords.CopySelectedCommand.CanExecute(null), "Stale password results survived a game switch");
            }
            finally
            {
                window.Close();
                app.Shutdown();
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }
    }
}
