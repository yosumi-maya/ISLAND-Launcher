using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BlockDock.App;
using Island.App;
using Island.Core;

internal static class RunningGameBrowsingUiTests
{
    public static async Task RunAsync(Window owner, string root, string java, string fixtureJar, Action<bool, string> check, Action<Window, string> capture)
    {
        var first = Path.Combine(root, "running-browse", "first"); var second = Path.Combine(root, "running-browse", "second");
        var empty = Path.Combine(root, "running-browse", "empty"); Directory.CreateDirectory(empty);
        var hold = Path.Combine(root, "running-browse", "hold.flag"); File.WriteAllText(hold, "hold");
        foreach (var directory in new[] { first, second })
        {
            var version = Path.Combine(directory, "versions", "Alpha"); Directory.CreateDirectory(version); File.Copy(fixtureJar, Path.Combine(version, "Alpha.jar"));
            var profile = new JsonObject { ["id"] = "Alpha", ["mainClass"] = "IslandUiFixture", ["arguments"] = new JsonObject { ["game"] = new JsonArray(), ["jvm"] = new JsonArray("-Disland.ui.hold=" + hold) } };
            File.WriteAllText(Path.Combine(version, "Alpha.json"), profile.ToJsonString());
            File.WriteAllText(Path.Combine(version, "blockdock-instance.json"), """{"minecraft":"1.20.1","loader":"Vanilla"}""");
        }
        var state = new LauncherState { GameDirectory = first, JavaPath = java, AutoMemory = false, MemoryMb = 512 }; state.EnsureGameFolders();
        state.ActiveGameFolder.Name = "运行目录"; state.ActiveGameFolder.Isolation = VersionIsolation.Enabled;
        state.AddGameFolder(second, "浏览目录").Isolation = VersionIsolation.Enabled; state.AddGameFolder(empty, "空目录");
        state.For(first, "Alpha").Favorite = state.For(second, "Alpha").Favorite = true;
        state.For(first, "Alpha").DisplayName = "正在运行的实例"; state.For(second, "Alpha").DisplayName = "正在浏览的实例";
        var player = PlayerAccount.Offline("BrowseTester"); state.Accounts.Add(player); state.SelectedAccountId = player.Id;
        var store = new LauncherStore(Path.Combine(root, "running-browse-state")); store.Save(state);
        var content = new ContentDownloadUiTests.Service();
        var window = new MainWindow(store, downloadService: new DownloadCenterUiTests.Service(), contentService: content)
        { Owner = owner, Left = -16000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Folder(string path) => Find<ItemsControl>("FolderTabs").Items.Cast<RadioButton>().Single(tab => GameFolder.SamePath((string)tab.ToolTip, path)).IsChecked = true;
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        async Task Wait(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(35);
            while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(40);
            if (!condition()) throw new Exception("Running-game browsing did not reach the expected state.");
        }
        try
        {
            window.Show(); window.UpdateLayout(); Click(Find<Button>("LaunchButton"));
            var center = Find<DownloadCenter>("DownloadCenterView");
            check(!center.CanImportArchive, "Download center waits while the launcher prepares the game");
            var log = Find<TextBox>("LogBox"); await Wait(() => log.Text.Contains("ISLAND_UI_PROCESS_OK"));
            check(Find<ItemsControl>("FolderTabs").IsEnabled && !Find<Button>("LaunchButton").IsEnabled, "A real running JVM leaves folder browsing enabled while preventing a second launch");
            Folder(second);
            check(Find<ListBox>("InstanceList").Items.Cast<InstanceCard>().Single().GameDirectory == second && Find<TextBlock>("OperationLabel").Text.Contains("运行中"), "Switching folders during play updates the browser and preserves the visible running-game status");
            Find<RadioButton>("FilterFavorites").IsChecked = true;
            check(Find<ListBox>("InstanceList").Items.Count == 2, "Favorites across folders remain browsable while the game runs");
            Find<TextBox>("SearchBox").Text = "正在浏览";
            check(Find<ListBox>("InstanceList").Items.Cast<InstanceCard>().Single().GameDirectory == second, "Search can filter a different instance without retargeting the running game");
            Folder(empty);
            check(Find<ListBox>("InstanceList").Items.Count == 0 && Find<StackPanel>("EmptyLibrary").IsVisible && Find<ItemsControl>("FolderTabs").IsEnabled, "An empty folder can be opened and left during play instead of trapping the user in an empty list");
            Folder(second); window.UpdateLayout(); capture(window, "Running-Game-FolderSwitch");
            check(!Find<Button>("ManageFoldersButton").IsEnabled && Find<TextBlock>("OperationLabel").Text.Contains("正在运行的实例"), "Folder editing remains guarded and the task panel still names the original running instance");
            Click(Find<Button>("LaunchButton"));
            check(Directory.GetFiles(Path.Combine(store.DirectoryPath, "logs"), "*.log").Length == 1 && !log.Text.Contains("游戏已退出"), "Attempting to launch the browsed instance does not create a second game process");

            Find<RadioButton>("NavDownloads").IsChecked = true;
            ((RadioButton)center.FindName("ShadersTab")).IsChecked = true;
            var targets = (ComboBox)center.FindName("ContentTargetBox");
            targets.SelectedItem = targets.Items.Cast<ContentTarget>().Single(target => GameFolder.SamePath(target.GameDirectory, first));
            await center.SearchAsync(0);
            ((ListBox)center.FindName("PackResults")).SelectedIndex = 0;
            var download = window.Dispatcher.InvokeAsync<Task>(async () =>
            {
                var release = Application.Current.Windows.OfType<ContentReleaseWindow>().Single();
                try
                {
                    var install = Descendants<Button>(release).Single(button => button.Content as string == "查看安装清单  →");
                    await Wait(() => install.IsEnabled);
                    var confirm = window.Dispatcher.InvokeAsync<Task>(async () =>
                    {
                        var dialog = Application.Current.Windows.OfType<ContentConfirmationWindow>().Single();
                        try
                        {
                            var enqueue = Descendants<Button>(dialog).Single(button => button.Content as string == "确认并加入队列");
                            await Wait(() => enqueue.IsEnabled);
                            Click(enqueue);
                        }
                        finally { if (dialog.IsVisible) dialog.Close(); }
                    });
                    Click(install);
                    if (confirm.Abort()) throw new Exception("Shader installation did not open its confirmation.");
                    await confirm.Task.Unwrap();
                }
                finally { if (release.IsVisible) release.Close(); }
            });
            Click((Button)center.FindName("ChoosePackButton"));
            check(!download.Abort(), "Shader details open with the game running");
            await download.Task.Unwrap();
            var task = center.Queue.Items.Single();
            await Wait(() => task.IsEnded);
            check(task.State == DownloadTaskState.Completed && content.Runs.Single().TargetFiles.All(File.Exists)
                && !log.Text.Contains("游戏已退出"), "The confirmed shader download installs into the running instance before the game exits");
            var testFile = Path.Combine(first, "versions", "Alpha", "mods", "waiting.jar");
            var held = center.Queue.EnqueueWork(state.DownloadSettings(), new("Mod", "deferred", [testFile], (_, _, _) => Task.FromResult("deferred")));
            check(held.State == DownloadTaskState.Queued && held.Stage.Contains("退出"), "Changes to running mod files are deferred");
            var other = center.Queue.EnqueueWork(state.DownloadSettings(), new("Other", "separate", [Path.Combine(second, "versions", "Alpha", "mods", "other.jar")], (_, _, _) => Task.FromResult("ready")));
            await Wait(() => other.IsEnded);
            check(held.State == DownloadTaskState.Queued && other.State == DownloadTaskState.Completed, "An independent download can pass a deferred change");
            Find<RadioButton>("NavLibrary").IsChecked = true;
            _ = window.Dispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<MessageWindow>().Single(); dialog.UpdateLayout();
                Click(Descendants<Button>(dialog).Single(button => button.Content as string == "结束游戏"));
            }));
            Click(Find<Button>("CancelButton"));
            await Wait(() => Find<Border>("OperationPanel").Visibility == Visibility.Collapsed);
            await Wait(() => held.IsEnded);
            check(held.State == DownloadTaskState.Completed, "A waiting mod download resumes on exit");
            var saved = store.Load();
            check(log.Text.Contains("WORKING_DIRECTORY=" + Path.Combine(first, "versions", "Alpha")) && saved.For(first, "Alpha").LastPlayed is not null && saved.For(second, "Alpha").LastPlayed is null,
                "Ending the game after browsing another folder stops and records the original instance only");
            check(GameFolder.SamePath(saved.GameDirectory, second) && Find<ListBox>("InstanceList").Items.Cast<InstanceCard>().Single().GameDirectory == second && Find<Button>("LaunchButton").IsEnabled,
                "Game exit keeps the user's current browsing directory and restores launch controls");

            Click(Find<Button>("LaunchButton"));
            await Wait(() => log.Text.Contains("WORKING_DIRECTORY=" + Path.Combine(second, "versions", "Alpha")));
            var latest = new DirectoryInfo(Path.Combine(store.DirectoryPath, "logs")).GetFiles("*.log")
                .OrderByDescending(file => file.CreationTimeUtc).First().FullName;
            string header;
            using (var reader = new StreamReader(File.Open(latest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                header = reader.ReadToEnd();
            using var jvm = System.Diagnostics.Process.GetProcessById(int.Parse(header.Split('\n')
                .Single(line => line.StartsWith("Island JVM ")).Split(' ')[2]));
            var closed = false;
            window.Closed += (_, _) => closed = true;
            window.Close();
            await Wait(() => closed || jvm.HasExited);
            check(closed && !jvm.HasExited && File.ReadAllText(latest).Contains("Island finished detached"),
                "Closing the launcher releases the log and leaves the real JVM running");
            File.Delete(hold);
            await Wait(() => jvm.HasExited);
            check(File.Exists(hold + ".done"), "Detached JVM continues executing and finishes after the launcher closes");
        }
        finally
        {
            if (File.Exists(hold)) File.Delete(hold);
            await Wait(() => Find<Border>("OperationPanel").Visibility == Visibility.Collapsed);
            if (window.IsVisible) window.Close();
        }
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); if (child is T value) yield return value;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
