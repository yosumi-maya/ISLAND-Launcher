using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Island.App;
using Island.Core;

internal static class InstanceContextMenuUiTests
{
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T item) yield return item;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    public static async Task RunAsync(Window owner, string root, Action<bool, string> check, Action<Window, string> capture, string? captures)
    {
        var isolated = Path.Combine(root, "instance-menu", "isolated"); var shared = Path.Combine(root, "instance-menu", "shared");
        foreach (var (directory, id) in new[] { (isolated, "Alpha"), (isolated, "Beta"), (shared, "Beta") })
        {
            var version = Path.Combine(directory, "versions", id); Directory.CreateDirectory(version);
            File.WriteAllText(Path.Combine(version, id + ".json"), "{\"id\":\"" + id + "\",\"mainClass\":\"Main\",\"arguments\":{\"game\":[]}}");
        }
        var state = new LauncherState { GameDirectory = isolated, ShowFavorites = true }; state.EnsureGameFolders();
        state.ActiveGameFolder.Isolation = VersionIsolation.Enabled;
        state.AddGameFolder(shared, "共享目录").Isolation = VersionIsolation.Disabled;
        foreach (var (directory, id) in new[] { (isolated, "Alpha"), (isolated, "Beta"), (shared, "Beta") }) state.For(directory, id).Favorite = true;
        var store = new LauncherStore(Path.Combine(root, "instance-menu-state")); store.Save(state);
        Directory.CreateDirectory(Path.Combine(shared, "mods")); File.WriteAllText(Path.Combine(shared, "mods", "shared-beta.jar"), "fixture");
        var opened = new List<string>();
        var window = new MainWindow(store, instanceDirectoryOpener: opened.Add) { Owner = owner, Left = -16000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        try
        {
            window.Show(); window.UpdateLayout(); await Task.Delay(70);
            var list = (ListBox)window.FindName("InstanceList");
            ((RadioButton)window.FindName("FilterFavorites")).IsChecked = true; window.UpdateLayout();
            InstanceCard Card(string directory, string id) => list.Items.Cast<InstanceCard>().Single(card => card.Id == id && GameFolder.SamePath(card.GameDirectory, directory));
            ContextMenu Open(InstanceCard card)
            {
                card = list.Items.Cast<InstanceCard>().Single(current => current.Key == card.Key);
                list.ScrollIntoView(card); window.UpdateLayout();
                var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(card);
                var menu = container.ContextMenu; menu.PlacementTarget = container; menu.IsOpen = true; menu.UpdateLayout(); return menu;
            }
            static void Click(ContextMenu menu, string label) => menu.Items.OfType<MenuItem>().Single(item => item.Header as string == label).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            list.SelectedItem = Card(isolated, "Alpha"); var target = Card(shared, "Beta");
            var continueButton = (Button)window.FindName("ContinueButton");
            var worldName = (TextBlock)window.FindName("RecentWorldName");
            await Program.WaitUntil(() => continueButton.IsEnabled, "The selected instance did not finish looking for saves");
            check(((TextBlock)window.FindName("RecentInstanceName")).Text == "Alpha" && ((Button)window.FindName("ContinueButton")).IsEnabled,
                "Selecting a never-played instance updates the hero and permits ordinary continuation");
            var saved = FolderAndWorldTests.WriteWorld(shared, "Existing World", "共享世界", DateTimeOffset.Now);
            var menu = Open(target);
            await Program.WaitUntil(() => worldName.Text == "共享世界", "Shared world metadata did not finish loading");
            check(((TextBlock)window.FindName("RecentInstanceName")).Text == target.DisplayName
                && ((TextBlock)window.FindName("RecentWorldName")).Text == "共享世界",
                "Selecting another folder's card updates the hero and its own runtime save");
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
            check(!Application.Current.Windows.OfType<InstanceWindow>().Any(), "Double-clicking a card no longer opens instance management");
            check(menu.Items.OfType<MenuItem>().Select(item => item.Header as string).SequenceEqual(new[] { "实例管理", "Mod 管理", "游戏目录", "存档", "资源包", "光影" }),
                "The instance context menu retains management and folder shortcuts while deletion lives on the management page");
            menu.UpdateLayout();
            var separators = menu.Items.OfType<Separator>().ToArray();
            check(separators.Length == 1 && separators[0].ActualWidth >= menu.ActualWidth - 24, "The folder group separator spans the available content width");
            check(((InstanceCard)list.SelectedItem).Key == target.Key && ((InstanceCard)menu.Tag).Key == target.Key, "Opening an unselected card's menu selects and targets that exact instance across folders");
            check(window.FindName("ManageButton") is Button { IsVisible: true, IsEnabled: true } && ((Button)window.FindName("LaunchButton")).IsVisible, "The bottom launch bar shows both management and launch actions for the selected instance");
            if (captures is not null) App.SaveCapture(menu, Path.Combine(captures, "Instance-ContextMenu.png")); menu.IsOpen = false;
            foreach (var (label, relative) in new[] { ("游戏目录", ""), ("存档", "saves"), ("资源包", "resourcepacks"), ("光影", "shaderpacks") }) Click(Open(target), label);
            check(opened.SequenceEqual(new[] { shared, Path.Combine(shared, "saves"), Path.Combine(shared, "resourcepacks"), Path.Combine(shared, "shaderpacks") }, StringComparer.OrdinalIgnoreCase)
                && opened.All(Directory.Exists), "Shared-instance folder shortcuts use its real runtime root and create missing subfolders without opening another root");
            opened.Clear(); var independent = Card(isolated, "Beta"); Click(Open(independent), "存档");
            check(opened.Single() == Path.Combine(isolated, "versions", "Beta", "saves"), "Isolated-instance shortcuts resolve inside that version instead of the shared game root");
            var windowsBefore = Application.Current.Windows.Count;
            Click(Open(target), "Mod 管理"); window.UpdateLayout(); await Task.Delay(190);
            var modsPage = (ModManagerPage)window.ActiveManagementPage!;
            check(((ListView)LogicalTreeHelper.FindLogicalNode(modsPage, "ModsList")).Items.Cast<ModListRow>().Single().File.Name == "shared-beta.jar",
                "Inline mod management reads the exact right-clicked instance's runtime directory");
            check(Application.Current.Windows.Count == windowsBefore && modsPage.IsVisible && ((FrameworkElement)window.FindName("LibraryPage")).Visibility == Visibility.Collapsed,
                "Mod management occupies the main content area without opening a window");
            capture(window, "Instance-Inline-Mods"); modsPage.Close();
            Click(Open(target), "实例管理"); window.UpdateLayout(); await Task.Delay(190);
            var instancePage = (InstancePage)window.ActiveManagementPage!;
            check(instancePage.Title == target.DisplayName && Application.Current.Windows.Count == windowsBefore,
                "Inline instance management targets the card without a modal window");
            instancePage.SelectSection(1); window.UpdateLayout();
            var rows = Descendants<InstanceSettingRow>(instancePage).ToArray();
            check(rows.Length == 3 && rows.All(row => !row.Expanded && !row.IsEnabled), "Inherited runtime settings start as three locked summary cards");
            check(rows[0].Summary == "全局 · 沿用全局设置" && rows[1].Summary == "全局 · 自动分配内存" && rows[2].Summary == "全局 · 按需调整",
                "All three locked cards display their inherited summaries");
            rows[1].Expanded = true;
            check(!rows[1].Expanded, "An inherited runtime card cannot be expanded while locked");
            var inheritHint = Descendants<WrapPanel>(instancePage).Single(panel => panel.Name == "RuntimeInheritanceHint");
            var enableIndependent = inheritHint.Children.OfType<Button>().Single();
            await Task.Delay(300);
            capture(window, "Instance-Inline-Settings");
            enableIndependent.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var independentSettings = Descendants<CheckBox>(instancePage).Single(box => box.Name == "IndependentRuntimeBox");
            check(independentSettings.IsChecked == true && !inheritHint.IsVisible && rows.All(row => row.IsEnabled && !row.Expanded),
                "Switching to independent mode hides the explanation and unlocks three collapsed cards");
            window.UpdateLayout();
            capture(window, "Instance-Runtime-Independent");
            rows[1].Expanded = true; window.UpdateLayout();
            check(Descendants<MemoryAllocationEditor>(instancePage).Single().IsVisible, "Memory settings expand inside their row");
            var memory = Descendants<MemoryAllocationEditor>(instancePage).Single(); memory.Automatic = false; memory.ManualMemoryMb = 6144;
            check(memory.IsEnabled && rows[1].Summary.Contains("6.0"), "Independent memory edits update the compact summary");
            independentSettings.IsChecked = false;
            check(!memory.IsEnabled && rows.All(row => !row.IsEnabled && !row.Expanded) && inheritHint.IsVisible && rows[1].Summary.Contains("全局"),
                "Returning to global settings collapses and locks the cards and restores the inherited summary");
            var stats = Directory.CreateDirectory(Path.Combine(shared, "saves", "Existing World", "stats")).FullName;
            File.WriteAllText(Path.Combine(stats, "player.json"), """{"stats":{"minecraft:custom":{"minecraft:play_time":900000}}}""");
            FolderAndWorldTests.WriteWorld(shared, "Forest", "林间小屋", DateTimeOffset.Now.AddDays(-1));
            instancePage.SelectSection(3); window.UpdateLayout(); await Task.Delay(300);
            var browser = Descendants<WorldBrowser>(instancePage).Single();
            await Program.WaitUntil(() => browser.Worlds.Items.Count > 0, "Save list did not load");
            browser.Worlds.SelectAll();
            check(browser.Worlds.SelectedItems.Count == 2 && browser.BackupButton.IsEnabled && browser.KeysButton.IsEnabled && browser.IsVisible, "Instance saves support multi-select ZIP and key export");
            window.Width = 1020; window.Height = 700; window.UpdateLayout();
            check(Descendants<TextBlock>(browser).Any(label => label.Text.Contains("12 小时 30 分钟")), "World rows expose per-save statistics in the compact layout");
            var pin = Descendants<Button>(browser).Last(button => button.Content as string == "固定");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(store.Load().For(shared, "Beta").PinnedWorld == "Forest" && browser.Worlds.SelectedItems.Count == 2,
                "Pinning a save persists by directory and leaves multi-selection intact");
            window.UpdateLayout(); capture(window, "Instance-Worlds");
            instancePage.SelectSection(5); window.UpdateLayout(); await Task.Delay(300);
            var delete = Descendants<Button>(instancePage).Single(item => item.Content as string == "删除实例");
            check(delete.IsVisible && ((SolidColorBrush)delete.Foreground).Color.R > ((SolidColorBrush)delete.Foreground).Color.G,
                "The instance danger section presents the red destructive action");
            capture(window, "Instance-Danger-Section");
            instancePage.Close();
            ((Button)window.FindName("ManageButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(window.ActiveManagementPage is InstancePage && ((InstancePage)window.ActiveManagementPage).Title == ((InstanceCard)list.SelectedItem).DisplayName,
                "The bottom management button opens the currently selected inline instance page");
            window.ActiveManagementPage!.Close();
            list.SelectedItem = Card(isolated, "Alpha");
            await Program.WaitUntil(() => worldName.Text == "尚未发现单人存档", "The selected instance's empty save state did not finish loading");
            check(((TextBlock)window.FindName("RecentInstanceName")).Text == "Alpha"
                && ((TextBlock)window.FindName("RecentWorldName")).Text == "尚未发现单人存档",
                "Selecting an instance without saves clears the previous instance's save from the hero");
            window.Width = 1020; window.Height = 700; window.UpdateLayout(); capture(window, "Instance-Context-Library-1020");
        }
        finally { window.Close(); }
    }
}
