using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using BlockDock.App;
using BlockDock.Core;
using Island.App;
using Island.Core;

internal static class DownloadCenterUiTests
{
    private static T Find<T>(FrameworkElement parent, string name) => (T)parent.FindName(name);
    private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); if (child is T item) yield return item;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static async Task Wait(Func<bool> predicate)
    {
        var end = DateTime.UtcNow.AddSeconds(8);
        while (!predicate() && DateTime.UtcNow < end) await Task.Delay(20);
        if (!predicate()) throw new Exception("Download center did not reach the expected state.");
    }
    internal sealed class Service : ILauncherDownloads
    {
        public int GameRequests;
        public Exception? GameError;
        public IReadOnlyList<GameVersion> GameList =
        [
            Game("1.20.1", "release"), Game("26.4-pre-1", "snapshot"), Game("fixture-snapshot", "snapshot"),
            Game("26w14a", "snapshot"), Game("24w14potato", "snapshot"), Game("fixture-experiment", "experiment"),
            Game("b1.7.3", "old_beta"), Game("a1.2.6", "old_alpha")
        ];
        public int SearchRequests;
        public int LastPage;
        public PackSearchFilter? LastFilter;
        public TaskCompletionSource<CatalogSearchPage>? SearchGate;
        public Exception? SearchError;
        public readonly Dictionary<string, TaskCompletionSource> Gates = [];
        public readonly List<string> Runs = [];
        public TaskCompletionSource Gate(string name)
        { if (!Gates.TryGetValue(name, out var gate)) Gates[name] = gate = new(TaskCreationOptions.RunContinuationsAsynchronously); return gate; }
        private static GameVersion Game(string id, string type) => new(id, type, "https://fixture.invalid/version", null, DateTimeOffset.Now);
        public Task<IReadOnlyList<GameVersion>> GetGamesAsync(AppSettings settings, CancellationToken token)
        {
            GameRequests++;
            return GameError is { } error ? Task.FromException<IReadOnlyList<GameVersion>>(error) : Task.FromResult(GameList);
        }
        public Task<IReadOnlyList<LoaderVersion>> GetLoadersAsync(AppSettings settings, LoaderKind loader, string version, CancellationToken token)
            => Task.FromResult<IReadOnlyList<LoaderVersion>>([new("fixture-loader", "fixture-loader")]);
        public Task<CatalogSearchPage> SearchAsync(AppSettings settings, PackSearchFilter filter, int page, CancellationToken token)
        {
            SearchRequests++; LastFilter = filter; LastPage = page;
            if (SearchError is not null) return Task.FromException<CatalogSearchPage>(SearchError);
            return SearchGate?.Task ?? Task.FromResult(new CatalogSearchPage([
                new("fixture", filter.Name.Length == 0 ? "Fixture Pack" : filter.Name, "A fictional pack used for local UI verification with a long description that should stay on a single line.", PackPlatform.Modrinth, 19357000, DateTimeOffset.Now.AddDays(-4), DateTimeOffset.Now, ["1.20.1"], ["Fabric"], "https://modrinth.com/modpack/fixture") { Categories = ["fabric", "multiplayer", "lightweight", "optimization"] },
                new("second-fixture", "Another pack with a deliberately long title for compact row layout verification", "A separate row must keep its own hover and keyboard selection.", PackPlatform.Modrinth, 1234, DateTimeOffset.MinValue, DateTimeOffset.Now, ["1.19.2", "1.20.1"], ["Forge"], "https://modrinth.com/modpack/fixture-2")
            ], page, 42, page < 2, []));
        }
        public Task<CatalogVersionPage> GetReleasesAsync(AppSettings settings, CatalogProject project, PackSearchFilter filter, CancellationToken token)
            => Task.FromResult(new CatalogVersionPage(Enumerable.Range(0, 80).Select(i => new CatalogVersion("fixture-release-" + i,
                i == 0 ? "Fixture release" : "Fixture release " + i + " with a long name to verify readable version rows",
                ["1.20.1"], ["fabric"], DateTimeOffset.Now.AddDays(-i), i % 2 == 0 ? "正式版" : "测试版", new()))
                .Concat([new("modern-release", "Modern release", ["26.3"], ["neoforge", "fabric"], DateTimeOffset.Now.AddDays(-100), "正式版", new()),
                    new("snapshot-release", "Snapshot release", ["26w01a"], ["fabric"], DateTimeOffset.Now.AddDays(-101), "测试版", new())]).ToArray(), null));
        public TaskCompletionSource? PrepareGate;
        public async Task<PackInfo> PrepareAsync(AppSettings settings, CatalogProject project, CatalogVersion release, CancellationToken token, IProgress<InstallProgress>? progress = null)
        {
            progress?.Report(new("下载整合包文件", release.Name));
            if (PrepareGate is { } gate) await gate.Task.WaitAsync(token);
            return new PackInfo { ArchivePath = Path.Combine(settings.GameDirectory, "owned-fixture.mrpack"), Name = "Fixture Pack", MinecraftVersion = "1.20.1", Format = PackFormat.Modrinth, OptionalCount = 2, Manifest = new() };
        }
        public Func<string, CancellationToken, Task<PackInfo>>? Inspect;
        public Task<PackInfo> InspectAsync(string file, CancellationToken token) => Inspect?.Invoke(file, token) ?? throw new NotSupportedException();
        public async Task<string> InstallAsync(AppSettings settings, InstallRequest request, PackInfo? pack, IProgress<InstallProgress> progress, CancellationToken token)
        {
            Runs.Add(request.InstanceName); progress.Report(new("Fixture download", "Owned local data", 3, 10, 1024, 512) { TotalBytes = 4096, CompletedBytes = 1024 });
            await Gate(request.InstanceName).Task.WaitAsync(token);
            var directory = Path.Combine(settings.GameDirectory, "versions", request.InstanceName); Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, request.InstanceName + ".json"), new JsonObject { ["id"] = request.InstanceName, ["mainClass"] = "Fixture", ["type"] = "release" }.ToJsonString());
            return directory;
        }
    }
    public static async Task RunLiveAsync(Window owner, string root, Action<bool, string> check, Action<Window, string> capture)
    {
        var store = new LauncherStore(Path.Combine(root, "live-catalog-settings"));
        store.Save(new LauncherState { GameDirectory = Path.Combine(root, "live-catalog-game") });
        var cache = new JavaRuntimeCache(store.DirectoryPath, (_, _, _) => Task.FromResult<IReadOnlyList<JavaInstallation>>([]));
        var window = new MainWindow(store, javaRuntimes: cache) { Owner = owner, Left = -16000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        var center = Find<DownloadCenter>(window, "DownloadCenterView");
        try
        {
            Find<RadioButton>(window, "NavDownloads").IsChecked = true;
            Find<RadioButton>(center, "PacksTab").IsChecked = true;
            await center.SearchAsync(0); window.UpdateLayout();
            var list = Find<ListBox>(center, "PackResults");
            check(list.Items.Count > 0, "Live Modrinth search returns real pack rows");
            var until = DateTime.UtcNow.AddSeconds(30);
            while (Children<PackArtwork>(list).SelectMany(Children<Image>).Any(image => image.Source is null) && DateTime.UtcNow < until) await Task.Delay(100);
            check(Children<PackArtwork>(list).SelectMany(Children<Image>).Any(image => image.Source is not null), "Live HTTPS pack icons decode and display in native WPF rows");
            check(list.Items.Cast<PackSearchCard>().Any(card => card.Tags.Count > 0), "Real Modrinth categories reach compact result cards");
            foreach (var themeName in new[] { "草绿", "纯红", "青蓝" })
            {
                var choice = Find<WrapPanel>(window, "ThemePresetButtons").Children.OfType<Button>()
                    .Single(button => ((StackPanel)button.Content).Children.OfType<TextBlock>().Single().Text == themeName);
                Click(choice);
                foreach (var size in new[] { (1240d, 830d), (1020d, 700d) })
                {
                    window.Width = size.Item1; window.Height = size.Item2; window.UpdateLayout(); await Task.Delay(250);
                    capture(window, "Live-Packs-" + themeName + "-" + (int)size.Item1);
                }
            }
        }
        finally { await center.ShutdownAsync(); window.Close(); }
    }

    public static async Task RunAsync(Window owner, string root, Action<bool, string> check, Action<Window, string> capture)
    {
        foreach (var test in DownloadQueueTests.Cases()) { test.Run(Path.Combine(root, Guid.NewGuid().ToString("N"))); check(true, "Reused downloader queue: " + test.Name); }
        var data = Path.Combine(root, "download-center-ui"); var firstRoot = Path.Combine(data, "first"); var secondRoot = Path.Combine(data, "second");
        var store = new LauncherStore(Path.Combine(data, "settings")); var state = new LauncherState { GameDirectory = firstRoot, AutoMemory = false, MemoryMb = 512 };
        state.EnsureGameFolders(); state.AddGameFolder(secondRoot, "Second"); store.Save(state); var service = new Service(); var allowClose = false;
        var cache = new JavaRuntimeCache(store.DirectoryPath, (_, _, _) => Task.FromResult<IReadOnlyList<JavaInstallation>>([]));
        var window = new MainWindow(store, javaRuntimes: cache, downloadService: service, confirmDownloadClose: () => allowClose)
            { Owner = owner, Left = -16000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        try
        {
            window.Show(); window.UpdateLayout();
            check(service.GameRequests == 0, "Launcher startup does not query downloader services before opening the download center");
            Find<RadioButton>(window, "NavDownloads").IsChecked = true; var center = Find<DownloadCenter>(window, "DownloadCenterView");
            await Wait(() => Find<Button>(center, "InstallGameButton").IsEnabled); window.UpdateLayout();
            check(center.IsVisible && center.FindName("AvailabilityNotice") is null
                && Find<ComboBox>(center, "GameVersions").Items.Count == 1 && center.FindName("Destination") is null, "Download center shows game selection without the removed destination line or availability banner");
            Find<RadioButton>(window, "NavLibrary").IsChecked = true;
            Find<RadioButton>(window, "NavDownloads").IsChecked = true;
            check(service.GameRequests == 1, "Re-entering game downloads reuses the loaded version list");
            service.GameError = new IOException("fixture network offline");
            Click(Find<Button>(center, "ReloadGamesButton"));
            await Wait(() => Find<TextBlock>(center, "GameStatus").Text.Contains("继续使用上次的版本列表"));
            check(service.GameRequests == 2 && Find<ComboBox>(center, "GameVersions").Items.Count == 1
                && Find<Button>(center, "InstallGameButton").IsEnabled, "Manual refresh failure keeps the existing versions available to install");
            service.GameError = null;
            var typeBox = Find<ComboBox>(center, "GameVersionType");
            var gameBox = Find<ComboBox>(center, "GameVersions");
            var nameBox = Find<TextBox>(center, "NewInstanceName");
            IEnumerable<string> VersionIds() => gameBox.Items.OfType<GameVersion>().Select(game => game.Id);
            check(typeBox.SelectedIndex == 0 && typeBox.Items.Count == 4 && gameBox.IsEditable
                && VersionIds().SequenceEqual(new[] { "1.20.1" }), "The two selectors default to releases and preserve version type-ahead");
            typeBox.SelectedIndex = 1;
            check(VersionIds().SequenceEqual(new[] { "26.4-pre-1", "fixture-snapshot" }) && nameBox.Text == "26.4-pre-1-我的世界",
                "Snapshot selection includes prereleases and updates the default instance name");
            gameBox.SelectedIndex = 1;
            typeBox.SelectedIndex = 3;
            check(VersionIds().SequenceEqual(new[] { "b1.7.3", "a1.2.6" }), "Historical versions include Alpha and Beta only");
            typeBox.SelectedIndex = 2;
            check(VersionIds().SequenceEqual(new[] { "26w14a", "24w14potato", "fixture-experiment" }), "Special versions include named event builds and other manifest types");
            typeBox.SelectedIndex = 1;
            check(gameBox.SelectedItem is GameVersion { Id: "fixture-snapshot" }, "Returning to a category restores its previous version");
            await center.LoadGamesAsync(refresh: true);
            check(gameBox.SelectedItem is GameVersion { Id: "fixture-snapshot" }, "Refreshing preserves an available selection");
            var games = service.GameList;
            service.GameList = games.Where(game => game.Type is not ("old_alpha" or "old_beta")).ToArray();
            typeBox.SelectedIndex = 3;
            await center.LoadGamesAsync(refresh: true);
            check(!gameBox.IsEnabled && !Find<Button>(center, "InstallGameButton").IsEnabled
                && Find<TextBlock>(center, "GameStatus").Text.Contains("该类型暂无可用版本"), "An empty category prevents stale installs and provides recovery guidance");
            service.GameList = games;
            typeBox.SelectedIndex = 0;
            await center.LoadGamesAsync(refresh: true);
            foreach (var size in new[] { (1240d, 830d), (1020d, 700d) })
            {
                window.Width = size.Item1; window.Height = size.Item2; window.UpdateLayout();
                await Task.Delay(280);
                var install = Find<Button>(center, "InstallGameButton"); install.BringIntoView(); window.UpdateLayout();
                check(install.ActualWidth > 100 && install.TransformToAncestor(window).TransformBounds(new Rect(install.RenderSize)).Right < window.ActualWidth, "Game download controls stay within the launcher at " + (int)size.Item1);
                check(typeBox.ActualWidth < gameBox.ActualWidth && typeBox.TranslatePoint(new Point(), window).Y == gameBox.TranslatePoint(new Point(), window).Y,
                    "Version type and exact version are aligned side by side at " + (int)size.Item1);
                capture(window, "Downloads-Games-" + (int)size.Item1);
            }
            window.Width = 1240; window.Height = 830;
            var beforeBrowse = service.SearchRequests;
            Find<RadioButton>(center, "PacksTab").IsChecked = true;
            await Wait(() => Find<ListBox>(center, "PackResults").Items.Count > 0);
            check(service.SearchRequests == beforeBrowse + 1 && service.LastFilter is { Name: "", GameVersion: "" }, "Entering the pack catalog automatically loads popular content once without entering a query");
            var versionFilter = Find<ComboBox>(center, "PackGameVersion");
            check(versionFilter.Text == "全部" && versionFilter.SelectedItem as string == "全部" && !versionFilter.Items.Cast<string>().Contains(""), "Pack version filtering defaults to a visible All option without a blank dropdown item");
            await center.SearchAsync(0);
            check(service.LastFilter?.GameVersion == "", "The visible All version option sends an empty version filter to the catalog");
            check(versionFilter.IsEditable && versionFilter.Items.Cast<string>().Contains("1.20.1") && !versionFilter.Items.Cast<string>().Contains("fixture-snapshot"), "Pack Minecraft filter offers releases in an editable dropdown");
            versionFilter.SelectedItem = "1.20.1";
            check(versionFilter.Text == "1.20.1", "Selecting a Minecraft version updates the editable filter");
            versionFilter.Text = "custom-version";
            await center.SearchAsync(0);
            check(service.LastFilter?.GameVersion == "custom-version", "Pack filtering retains versions typed outside the dropdown choices");
            Find<TextBox>(center, "PackQuery").Text = "Fresh pack"; Find<ComboBox>(center, "PackGameVersion").Text = "1.20.1";
            Find<ComboBox>(center, "PackLoader").SelectedIndex = 2; Find<ComboBox>(center, "PackSortBox").SelectedIndex = 1;
            await center.SearchAsync(0); window.UpdateLayout();
            check(service.LastFilter is { Name: "Fresh pack", GameVersion: "1.20.1", Platform: PackPlatform.All, Loader: LoaderKind.Fabric, Sort: PackSort.Downloads }
                && Find<ListBox>(center, "PackResults").Items.Count == 2, "Pack search applies the displayed name, version, loader and ordering without querying CurseForge");
            var categoryBox = Find<ComboBox>(center, "CatalogCategoryBox");
            check(categoryBox.IsVisible && categoryBox.SelectedItem is CatalogCategory { Label: "全部类型" }, "The pack catalog offers a visible All Types default");
            categoryBox.SelectedItem = categoryBox.Items.OfType<CatalogCategory>().Single(category => category.ModrinthSlug == "quests");
            await Wait(() => service.LastFilter?.Category?.CurseForgeId == 4478);
            window.UpdateLayout();
            check(service.LastPage == 0 && service.LastFilter is { Name: "Fresh pack", GameVersion: "1.20.1", Loader: LoaderKind.Fabric, Sort: PackSort.Downloads },
                "Selecting a pack category immediately searches from page one and keeps other filters");
            var packList = Find<ListBox>(center, "PackResults");
            var firstCard = (PackSearchCard)packList.Items[0];
            check(firstCard.Tags.SequenceEqual(new[] { "多人", "轻量", "性能优化" }) && firstCard.Downloads == "1935.7 万" && firstCard.Updated == "4 天前", "Compact pack rows show translated category tags, download counts and relative update dates");
            check(!Children<Grid>(packList).Any(CardMotion.GetIsCard) && Children<PackArtwork>(packList).Count() == 2,
                "Download rows have independent artwork and do not inherit instance card motion");
            var secondRow = (ListBoxItem)packList.ItemContainerGenerator.ContainerFromIndex(1);
            packList.SelectedIndex = 1; secondRow.Focus();
            check(secondRow.IsSelected && !((ListBoxItem)packList.ItemContainerGenerator.ContainerFromIndex(0)).IsSelected, "Keyboard focus and selection target only the chosen pack row");
            foreach (var width in new[] { 1240d, 1020d })
            {
                window.Width = width; window.UpdateLayout();
                check(Children<PackArtwork>(packList).All(icon => icon.ActualWidth == 48) && secondRow.ActualHeight < 80,
                    "Pack artwork stays visible and result rows stay compact at " + width);
                capture(window, "Downloads-Compact-Packs-" + (int)width);
            }
            window.Width = 1240; window.UpdateLayout();
            var beforeReturn = service.SearchRequests;
            Find<RadioButton>(window, "NavLibrary").IsChecked = true;
            Find<RadioButton>(window, "NavDownloads").IsChecked = true;
            await Wait(() => service.SearchRequests == beforeReturn + 1 && Find<Button>(center, "SearchButton").IsEnabled);
            check(service.LastFilter is { Name: "Fresh pack", GameVersion: "1.20.1", Loader: LoaderKind.Fabric, Category.CurseForgeId: 4478 }
                && (packList.SelectedItem as PackSearchCard)?.Project.Id == "second-fixture", "Returning to downloads refreshes the catalog while retaining filters and the selected project");
            var retained = packList.ItemsSource; var retainedSelection = packList.SelectedItem;
            var canceledGate = service.SearchGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceledSearch = center.SearchAsync(0);
            beforeReturn = service.SearchRequests;
            center.Activate(); center.Activate();
            check(service.SearchRequests == beforeReturn, "Repeated activation does not duplicate a pending automatic refresh");
            check(ReferenceEquals(packList.ItemsSource, retained) && !Find<Button>(center, "ChoosePackButton").IsEnabled
                && Find<Button>(center, "CancelSearchButton").Visibility == Visibility.Visible, "Loading retains existing results and exposes cancellation while preventing installation from stale selection");
            Click(Find<Button>(center, "CancelSearchButton")); await canceledSearch;
            check(ReferenceEquals(packList.SelectedItem, retainedSelection) && Find<Button>(center, "SearchButton").IsEnabled
                && Find<Button>(center, "CancelSearchButton").Visibility == Visibility.Collapsed, "Canceling a query immediately restores the existing selection even if the provider ignores cancellation");
            service.SearchGate = null; canceledGate.SetResult(new([], 0, 0, false, []));
            var escapeGate = service.SearchGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var escapeSearch = center.SearchAsync(0);
            center.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(center)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await escapeSearch;
            check(Find<Button>(center, "SearchButton").IsEnabled && ReferenceEquals(packList.ItemsSource, retained), "Escape cancels a pending search without discarding its previous results");
            service.SearchGate = null; escapeGate.SetResult(new([], 0, 0, false, []));
            service.SearchError = new IOException("Fixture connection unavailable"); await center.SearchAsync(0);
            check(ReferenceEquals(packList.ItemsSource, retained) && Find<TextBlock>(center, "PackSummary").Text.Contains("保留上次结果"), "A failed search retains usable previous results and reports recovery inline");
            service.SearchError = null;
            check(center.FocusSearch() && Find<TextBox>(center, "PackQuery").SelectionLength == Find<TextBox>(center, "PackQuery").Text.Length, "Search focus selects the query for efficient keyboard replacement");
            var pagingRows = Enumerable.Range(0, 40).Select(i => ((PackSearchCard)packList.Items[0]).Project with { Id = "paging-" + i, Title = "Paging fixture " + i }).ToArray();
            var firstPageGate = service.SearchGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstPageLoad = center.SearchAsync(0); firstPageGate.SetResult(new(pagingRows, 0, 80, true, [])); await firstPageLoad;
            window.UpdateLayout(); var pagingScroll = Children<ScrollViewer>(packList).First();
            pagingScroll.ScrollToEnd(); window.UpdateLayout(); await Wait(() => pagingScroll.VerticalOffset > 0);
            var nextPageGate = service.SearchGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Find<Button>(center, "NextPage")); nextPageGate.SetResult(new(pagingRows, 1, 80, false, []));
            await Wait(() => service.LastPage == 1 && Find<TextBlock>(center, "PackPageLabel").Text == "第 2 页" && pagingScroll.VerticalOffset == 0);
            check(service.LastFilter?.Name == "Fresh pack" && ((PackSearchCard)packList.SelectedItem).Project.Id == "paging-0", "Next page retains filters and resets the scrolled list and selection to its first result");
            pagingScroll.ScrollToEnd(); window.UpdateLayout(); await Wait(() => pagingScroll.VerticalOffset > 0);
            var previousPageGate = service.SearchGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Find<Button>(center, "PreviousPage")); previousPageGate.SetResult(new(pagingRows, 0, 80, true, []));
            await Wait(() => Find<TextBlock>(center, "PackPageLabel").Text == "第 1 页" && pagingScroll.VerticalOffset == 0);
            check(((PackSearchCard)packList.SelectedItem).Project.Id == "paging-0", "Previous page also starts at the top after scrolling to the end");
            service.SearchGate = null;
            capture(window, "Downloads-Packs-1240");
            var gate = service.SearchGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var stale = center.SearchAsync(0, new("Old query", Platform: PackPlatform.Modrinth)); service.SearchGate = null;
            await center.SearchAsync(0, new("Latest query", Platform: PackPlatform.Modrinth)); gate.SetResult(new([], 0, 0, false, [])); await stale;
            check(((PackSearchCard)Find<ListBox>(center, "PackResults").Items[0]).Project.Title == "Latest query", "A late canceled search cannot replace the latest pack results");
            Click(Children<Button>(center).Single(b => b.Content as string == "重置"));
            check(Find<TextBox>(center, "PackQuery").Text == "" && versionFilter.Text == "全部" && Find<ListBox>(center, "PackResults").Items.Count == 0 && Find<Button>(center, "SearchButton").IsEnabled, "Reset clears search state, selects All versions and leaves search usable");
            service.SearchError = new IOException("Fixture query failure"); await center.SearchAsync(0);
            check(Find<TextBlock>(center, "PackEmpty").IsVisible && Find<Button>(center, "BrowseCatalogButton").Content as string == "重新搜索"
                && !Find<Button>(center, "ChoosePackButton").IsEnabled, "An empty failed search exposes an actionable retry and disables installation");
            service.SearchError = null;
            await center.SearchAsync(0); service.Gate("Queued pack").SetResult();
            service.PrepareGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Exception? modalError = null;
            _ = window.Dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await Wait(() => Application.Current.Windows.OfType<PackReleaseWindow>().Any());
                    var release = Application.Current.Windows.OfType<PackReleaseWindow>().Single();
                    await Wait(() => Children<Button>(release).Any(b => b.Content as string == "加入队列" && b.IsEnabled));
                    var browser = Children<CatalogReleaseBrowser>(release).Single();
                    check(browser.ReleaseFilters.Visibility == Visibility.Collapsed, "Modpack details omit the extra release search, version, loader and channel filter row");
                    var chips = Find<StackPanel>(browser, "VersionChips").Children.OfType<RadioButton>().ToArray();
                    check(chips.Select(chip => chip.Content as string).SequenceEqual(new[] { "全部", "26.3", "1.20", "快照 / 其他" })
                        && Children<Button>(browser).Any(button => button.Content as string == "转到 Modrinth")
                        && Children<Button>(browser).Any(button => button.Content as string == "转到 MC 百科")
                        && Children<Button>(browser).Any(button => button.Content as string == "复制名称"), "PCL-style project header offers source/wiki/copy actions and sorted Minecraft family chips");
                    chips.Single(chip => chip.Content as string == "26.3").IsChecked = true; release.UpdateLayout();
                    var modernGroups = ((System.Windows.Data.ListCollectionView)browser.ReleaseList.ItemsSource).Groups!;
                    check(browser.ReleaseList.Items.Cast<CatalogVersion>().Select(version => version.Id).Distinct().Count() == 1
                        && modernGroups.Count == 2 && modernGroups.Cast<System.Windows.Data.CollectionViewGroup>().All(group => group.Name.ToString()!.Contains("26.3"))
                        && browser.ReleaseStatus.Text.StartsWith("显示 1 /"), "Version chips filter locally and multi-loader releases appear in both loader groups without inflating the release count");
                    chips.Single(chip => chip.Content as string == "全部").IsChecked = true;
                    chips.Single(chip => chip.Content as string == "快照 / 其他").IsChecked = true;
                    check(browser.SelectedVersion?.Id == "snapshot-release", "Snapshot releases can be selected through the remaining version-series chips");
                    chips.Single(chip => chip.Content as string == "1.20").IsChecked = true; await Task.Delay(30);
                    release.UpdateLayout();
                    var releaseList = Children<ListBox>(release).Single();
                    var rows = Children<ListBoxItem>(releaseList).ToArray();
                    check(releaseList.Items.Count == 80 && rows.Length < 30 && rows.All(row => row.ActualHeight >= 58)
                        && !Children<Grid>(releaseList).Any(CardMotion.GetIsCard), "Release lists have readable independent rows and virtualize long catalogs without instance-card motion");
                    releaseList.SelectedIndex = 79; releaseList.ScrollIntoView(releaseList.SelectedItem); release.UpdateLayout();
                    check(((ListBoxItem)releaseList.ItemContainerGenerator.ContainerFromIndex(79)).ActualHeight >= 58, "The last release remains reachable in a long virtualized list");
                    releaseList.SelectedIndex = 0; releaseList.ScrollIntoView(releaseList.SelectedItem); release.UpdateLayout();
                    var group = Children<Expander>(releaseList).First(); group.IsExpanded = false; release.UpdateLayout();
                    check(group.IsExpanded == false && browser.CanInstall, "Release groups collapse without losing the selected version");
                    capture(release, "Downloads-Pack-Groups-Collapsed");
                    group.IsExpanded = true; release.UpdateLayout();
                    Children<ScrollViewer>(releaseList).First().ScrollToTop(); await Task.Delay(30); release.UpdateLayout();
                    capture(release, "Downloads-Pack-Releases");
                    release.Width = 680; release.Height = 620; release.UpdateLayout();
                    var next = Children<Button>(release).Single(b => b.Content as string == "加入队列");
                    check(next.TransformToAncestor(release).TransformBounds(new Rect(next.RenderSize)).Bottom < release.ActualHeight
                        && releaseList.ActualHeight >= 80, "Release scrolling and the fixed install action fit shorter windows");
                    capture(release, "Downloads-Pack-Releases-Compact");
                    var renderContext = new AppearanceRenderContext();
                    release.SetValue(MaterialBorder.RenderContextProperty, renderContext);
                    foreach (var dark in new[] { false, true })
                    {
                        renderContext.Apply(new LauncherAppearance { DarkTheme = dark }, "#2463EB");
                        ThemeManager.Apply("#2463EB", release.Resources, dark); release.UpdateLayout();
                        var row = Children<MaterialBorder>(releaseList).First();
                        var foreground = ((SolidColorBrush)row.FindResource("Muted")).Color;
                        var background = ((SolidColorBrush)row.FindResource("Surface")).Color;
                        check(ThemeManager.Contrast(foreground, background) >= 4.5, "Release metadata remains readable in " + (dark ? "dark" : "light") + " themes");
                        capture(release, dark ? "Downloads-Pack-Releases-Dark" : "Downloads-Pack-Releases-Blue");
                    }
                    _ = release.Dispatcher.BeginInvoke(new Action(() => Click(Children<Button>(release).Single(b => b.Content as string == "安装选项"))));
                    await Wait(() => Application.Current.Windows.OfType<PackConfirmationWindow>().Any());
                    var confirmation = Application.Current.Windows.OfType<PackConfirmationWindow>().Single();
                    var packName = Children<TextBox>(confirmation).Single();
                    var confirmPack = Children<Button>(confirmation).Single(b => b.Content as string == "确认并加入队列");
                    var existingPack = Path.Combine(firstRoot, "versions", "Fixture Pack");
                    Directory.CreateDirectory(existingPack);
                    packName.Text = "fixture pack";
                    check(!confirmPack.IsEnabled && Children<TextBlock>(confirmation).Any(t => t.Text.Contains("已有相同名称的实例")), "Pack confirmation immediately rejects an existing name ignoring case");
                    packName.Text = "   Fixture Pack   ";
                    check(!confirmPack.IsEnabled && center.Queue.Items.Count == 0, "Whitespace around a duplicate name cannot bypass validation or enqueue an install");
                    Directory.Delete(existingPack);
                    packName.Text = "Queued pack";
                    check(confirmPack.IsEnabled && !Children<TextBlock>(confirmation).Any(t => t.Text.Contains("已有相同名称的实例")), "Changing to an available name restores the install button and clears the error");
                    var raced = Path.Combine(firstRoot, "versions", "Queued pack"); Directory.CreateDirectory(raced);
                    Click(confirmPack);
                    check(confirmation.IsVisible && center.Queue.Items.Count == 0, "Confirmation rechecks names created after typing before accepting the install");
                    Directory.Delete(raced);
                    packName.Text = "Queued pack "; packName.Text = "Queued pack";
                    Children<CheckBox>(confirmation).Single().IsChecked = false; capture(confirmation, "Downloads-Pack-Confirmation");
                    Click(Children<Button>(confirmation).Single(b => b.Content as string == "确认并加入队列"));
                }
                catch (Exception ex)
                {
                    modalError = ex;
                    foreach (var dialog in Application.Current.Windows.OfType<Window>().Where(w => w is PackConfirmationWindow or PackReleaseWindow).ToArray()) dialog.Close();
                }
            }));
            Click(Find<Button>(center, "ChoosePackButton")); if (modalError is not null) throw modalError;
            var packTask = center.Queue.Items.Single();
            await Wait(() => { center.Queue.FlushProgress(); return packTask.Stage == "下载整合包文件"; });
            check(packTask.State == DownloadTaskState.Running && packTask.Pack is null && service.Runs.Count == 0,
                "The release dialog closes and the queue shows archive download progress before installation begins");
            service.PrepareGate.SetResult();
            await Wait(() => center.Queue.Items.Single().State == DownloadTaskState.Completed);
            check(center.Queue.Items.Single().Pack?.Format == PackFormat.Modrinth && !center.Queue.Items.Single().Settings.IncludeOptionalMods
                && File.Exists(Path.Combine(firstRoot, "versions", "Queued pack", "Queued pack.json")), "Selecting a release and confirming its name and optional mods installs through the shared queue");
            center.Queue.ClearEnded();
            service.PrepareGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Find<RadioButton>(center, "PacksTab").IsChecked = true;
            await center.SearchAsync(0);
            _ = window.Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Wait(() => Application.Current.Windows.OfType<PackReleaseWindow>().Any());
                var release = Application.Current.Windows.OfType<PackReleaseWindow>().Single();
                var enqueue = Children<Button>(release).Single(button => button.Content as string == "加入队列");
                try { await Wait(() => enqueue.IsEnabled); Click(enqueue); }
                catch (Exception ex) { modalError = ex; release.Close(); }
            }));
            Click(Find<Button>(center, "ChoosePackButton")); if (modalError is not null) throw modalError;
            var directPack = center.Queue.Items.Single();
            check(directPack.OnlinePack is not null && directPack.Pack is null && service.Runs.Count == 1,
                "Adding a release directly queues the archive download with default settings and no confirmation dialog");
            center.Queue.Cancel(directPack);
            await Wait(() => directPack.State == DownloadTaskState.Canceled);
            center.Queue.ClearEnded();
            Find<RadioButton>(center, "GamesTab").IsChecked = true; Find<TextBox>(center, "NewInstanceName").Text = "Queued A";
            Find<TextBox>(center, "NewInstanceName").Text = "Queued pack";
            check(!Find<Button>(center, "InstallGameButton").IsEnabled && Find<TextBlock>(center, "GameNameStatus").Text.Contains("已有相同名称的实例"), "Game installation rejects an existing instance name before enqueueing");
            Find<TextBox>(center, "NewInstanceName").Text = "Queued A";
            check(Find<Button>(center, "InstallGameButton").IsEnabled, "An available game name enables installation again");
            Click(Find<Button>(center, "InstallGameButton")); var first = center.Queue.Items.Single();
            var second = center.Enqueue(new("1.20.1", "Queued B"), state.DownloadSettings()); await Wait(() => first.State == DownloadTaskState.Running); window.UpdateLayout();
            await Wait(() => service.Runs.Contains("Queued A"));
            center.Queue.FlushProgress(); window.UpdateLayout();
            check(second.State == DownloadTaskState.Queued && Find<Button>(window, "LaunchButton").IsEnabled, "Independent instance launches remain available while installs queue sequentially");
            check(first.Percent == 30 && first.Stage == "Fixture download" && Children<ProgressBar>(center).Any(bar => bar.Value == 30), "Task cards show the actual throttled progress through read-only bindings");
            check(first.Numbers.Contains("512 B/s") && first.Numbers.Contains("4 KB") && first.Numbers.Contains("00:00:06") && first.Numbers.Contains("磁盘可用"), "Task progress shows total, remaining time and target disk space");
            capture(window, "Downloads-Tasks-1240");
            Find<ItemsControl>(window, "FolderTabs").Items.Cast<RadioButton>().Single(tab => tab.ToolTip as string == secondRoot).IsChecked = true; Find<ComboBox>(window, "SourceBox").SelectedValue = DownloadSource.Official;
            Find<ComboBox>(window, "DownloadParallelBox").SelectedItem = 16;
            Find<RadioButton>(window, "NavSettings").IsChecked = true;
            window.UpdateLayout();
            Click(Children<Button>(window).Single(b => b.Content as string == "保存设置"));
            check(store.Load().GameDirectory == secondRoot && store.Load().DownloadSettings().ParallelDownloads == 16 && first.Settings.GameDirectory == firstRoot && first.Settings.Source == DownloadSource.Auto && first.Settings.ParallelDownloads == 8, "Changing launcher settings affects new tasks while queued tasks retain their original destination, source and concurrency");
            Find<RadioButton>(window, "NavDownloads").IsChecked = true; window.UpdateLayout();
            Click(Children<Button>(center).Single(b => ReferenceEquals(b.DataContext, first) && b.Content as string == "暂停下载"));
            await Wait(() => first.State == DownloadTaskState.Paused && second.State == DownloadTaskState.Running && service.Runs.Contains("Queued B"));
            check(first.CanToggle && service.Runs.SequenceEqual(new[] { "Queued pack", "Queued A", "Queued B" }), "Pausing a card releases its installer and starts the next queued task");
            center.Queue.Cancel(second); await Wait(() => second.State == DownloadTaskState.Canceled);
            Click(Children<Button>(center).Single(b => ReferenceEquals(b.DataContext, first) && b.Content as string == "继续下载")); await Wait(() => first.State == DownloadTaskState.Running);
            Click(Children<Button>(center).Single(b => b.Content as string == "清除已结束"));
            check(center.Queue.Items.Count == 1 && ReferenceEquals(center.Queue.Items[0], first), "Clearing ended cards preserves the resumed task");
            service.Gate("Queued A").SetResult(); await Wait(() => first.State == DownloadTaskState.Completed);
            check(File.Exists(Path.Combine(firstRoot, "versions", "Queued A", "Queued A.json")) && store.Load().GameDirectory == secondRoot, "Resumed downloads install to the original folder without switching the launcher's current folder");
            Find<RadioButton>(window, "NavLibrary").IsChecked = true;
            var originalFolder = store.Load().GameFolders.Single(f => GameFolder.SamePath(f.Directory, firstRoot));
            ((RadioButton)Find<ItemsControl>(window, "FolderTabs").Items.Cast<RadioButton>().Single(b => b.Tag as string == originalFolder.Id)).IsChecked = true;
            check(Find<ListBox>(window, "InstanceList").Items.Cast<InstanceCard>().Any(c => c.Id == "Queued A"), "Completed downloads appear in the normal instance library");
            Find<RadioButton>(window, "NavDownloads").IsChecked = true;
            var closing = center.Enqueue(new("1.20.1", "Closing fixture"), state.DownloadSettings()); await Wait(() => closing.State == DownloadTaskState.Running);
            window.Close(); check(window.IsVisible && closing.State == DownloadTaskState.Running, "Declining close keeps the running download intact");
            allowClose = true; window.Close(); await Wait(() => !window.IsVisible);
            check(closing.State == DownloadTaskState.Canceled && !center.Queue.IsBusy, "Confirmed close waits for download cancellation before disposing the launcher");
        }
        finally { allowClose = true; if (window.IsVisible) { await Find<DownloadCenter>(window, "DownloadCenterView").ShutdownAsync(); window.Close(); } }
    }
}
