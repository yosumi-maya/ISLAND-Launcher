using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BlockDock.App;
using BlockDock.Core;
using Island.Core;
using Microsoft.Win32;

namespace Island.App;

public partial class DownloadCenter : UserControl
{
    private enum GameVersionKind { Release, Snapshot, Special, Historical }
    private sealed record GameVersionTypeChoice(GameVersionKind Kind, string Label);

    // The official manifest lists event builds as snapshots.
    private static readonly HashSet<string> SpecialVersionIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "26w14a", "25w14craftmine", "24w14potato", "23w13a_or_b", "22w13oneblockatatime",
        "20w14infinite", "3D Shareware v1.34", "1.RV-Pre1", "15w14a"
    };

    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private ILauncherDownloads service = new LauncherDownloads();
    private Func<AppSettings> settings = () => new();
    private Func<bool> canInstall = () => true;
    private Action<DownloadTask>? installed;
    private DownloadQueue? queue;
    private CancellationTokenSource? gamesCancellation, loaderCancellation, searchCancellation, importCancellation;
    private IReadOnlyList<GameVersion> versions = [];
    private readonly Dictionary<GameVersionKind, string> selectedGameVersions = [];
    private PackSearchFilter appliedFilter = new(Platform: PackPlatform.All);
    private int loaderRevision, pageIndex;
    private bool initialized, closed, nameEdited, preparing, hasNext, gameSelectionReady, updatingGameVersions;
    public DownloadQueue Queue => queue ?? throw new InvalidOperationException("下载中心尚未初始化。");
    public event EventHandler? QueueChanged;
    private Window OwnerWindow => Window.GetWindow(this) ?? throw new InvalidOperationException("下载中心没有所属窗口。");

    public DownloadCenter()
    {
        InitializeComponent();
        VersionFilter.SetVersions(PackGameVersion, []);
        PackGameVersion.LostKeyboardFocus += (_, _) => { if (VersionFilter.Value(PackGameVersion.Text).Length == 0) VersionFilter.SelectAll(PackGameVersion); };
        GameVersionType.ItemsSource = new GameVersionTypeChoice[]
        {
            new(GameVersionKind.Release, "正式版"),
            new(GameVersionKind.Snapshot, "快照版"),
            new(GameVersionKind.Special, "特殊版本"),
            new(GameVersionKind.Historical, "历史版本")
        };
        GameVersionType.SelectedValue = GameVersionKind.Release;
        GameLoader.ItemsSource = Enum.GetValues<LoaderKind>(); GameLoader.SelectedIndex = 0;
        PackLoader.ItemsSource = new[] { "全部加载器", "Forge", "Fabric", "NeoForge" }; PackLoader.SelectedIndex = 0;
        PackSortBox.ItemsSource = new[] { "综合排序", "下载量", "最近更新", "最新发布" }; PackSortBox.SelectedIndex = 0;
        CatalogSourceBox.ItemsSource = new[]
        {
            new CatalogSourceChoice("全部", PackPlatform.All),
            new CatalogSourceChoice("Modrinth", PackPlatform.Modrinth),
            new CatalogSourceChoice("CurseForge", PackPlatform.CurseForge)
        };
        CatalogSourceBox.SelectedValue = PackPlatform.All;
        PopulateCatalogCategories();
        SetSearchBusy(false);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && searchCancellation is not null) { e.Handled = true; searchCancellation.Cancel(); } };
        timer.Tick += (_, _) => queue?.FlushProgress();
    }
    public void Configure(Func<AppSettings> settings, string logDirectory, Action<DownloadTask> installed,
        ILauncherDownloads? service = null, DownloadQueue? queue = null, Func<bool>? canInstall = null,
        IContentDownloads? contentService = null, Func<IReadOnlyList<ContentTarget>>? targets = null, Func<string?>? preferredTarget = null)
    {
        if (initialized) throw new InvalidOperationException("下载中心不可重复初始化。");
        this.settings = settings; this.installed = installed; this.service = service ?? new LauncherDownloads();
        this.canInstall = canInstall ?? (() => true);
        this.contentService = contentService ?? new ContentDownloads(); this.targets = targets ?? (() => []); this.preferredTarget = preferredTarget ?? (() => null);
        this.queue = queue ?? new DownloadQueue(async (task, progress, token) =>
        {
            if (task.LogPath is null)
            {
                Directory.CreateDirectory(logDirectory); task.LogPath = Path.Combine(logDirectory, task.Id.ToString("N") + ".log");
                await File.WriteAllTextAsync(task.LogPath, task.LogText, token);
            }
            if (task.Work is { } work) return await work.Run(task.Settings, progress, token);
            if (task.OnlinePack is { } online)
            {
                var pack = await Task.Run(() => this.service.PrepareAsync(task.Settings, online.Project, online.Release, token, progress), token);
                token.ThrowIfCancellationRequested();
                DownloadAvailability.RequireSupported(pack, task.Settings);
                task.SetPreparedPack(PackConfirmationWindow.RequestFor(pack, task.Settings, task.Name), pack);
            }
            return await this.service.InstallAsync(task.Settings, task.Request, task.Pack, progress, token);
        });
        this.queue.Changed += Changed; this.queue.TaskSettled += Settled;
        TaskList.ItemsSource = this.queue.Items; initialized = true; UpdateQueue(); timer.Start();
    }
    public void Activate(bool showGames = false)
    {
        if (!initialized || closed) return;
        if (showGames && GamesTab.IsChecked != true) { GamesTab.IsChecked = true; return; }
        if (contentKind is not null) RefreshContentTargets();
        if (GamesTab.IsChecked == true && gamesCancellation is null) _ = LoadGamesAsync();
        else if (PacksPage.Visibility == Visibility.Visible && searchCancellation is null) _ = SearchAsync(pageIndex);
    }
    private void ChangeTab(object sender, RoutedEventArgs e)
    {
        if (!initialized || sender is not RadioButton tab) return;
        GamesPage.Visibility = tab.Tag as string == "Games" ? Visibility.Visible : Visibility.Collapsed;
        var page = tab.Tag as string;
        var catalog = page is "Packs" or "Mods" or "Shaders" or "Resources";
        PacksPage.Visibility = catalog ? Visibility.Visible : Visibility.Collapsed;
        TasksPage.Visibility = tab.Tag as string == "Tasks" ? Visibility.Visible : Visibility.Collapsed;
        if (catalog) SelectCatalog(page!);
        PageTransitions.Enter(catalog ? PacksPage : page == "Tasks" ? TasksPage : GamesPage);
        if ((GamesTab.IsChecked == true || (catalog && versions.Count == 0)) && gamesCancellation is null) _ = LoadGamesAsync();
    }
    private async void ReloadGames(object sender, RoutedEventArgs e) => await LoadGamesAsync(refresh: true);
    internal async Task LoadGamesAsync(bool refresh = false)
    {
        if (closed || gamesCancellation is not null || (!refresh && versions.Count > 0)) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); cancellation.CancelAfter(TimeSpan.FromSeconds(45));
        gamesCancellation = cancellation;
        ReloadGamesButton.IsEnabled = false;
        GameStatus.Text = refresh ? "正在刷新 Minecraft 版本列表…" : "正在读取 Minecraft 版本列表…";
        try
        {
            var snapshot = DownloadAvailability.Snapshot(settings());
            var found = refresh
                ? await service.RefreshGamesAsync(snapshot, cancellation.Token)
                : await service.GetGamesAsync(snapshot, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (found.Count == 0) throw new InvalidDataException("版本列表为空。");
            versions = found;
            UpdateGameVersions();
            VersionFilter.SetVersions(PackGameVersion, found.Where(v => v.Type == "release").Select(v => v.Id));
        }
        catch (OperationCanceledException) { ShowGameListError("版本查询已取消或超时。"); }
        catch (Exception ex) { ShowGameListError("无法读取版本列表：" + ex.Message); }
        finally { if (gamesCancellation == cancellation) { gamesCancellation = null; ReloadGamesButton.IsEnabled = !closed; } }
    }
    private void ShowGameListError(string message)
    {
        if (closed) return;
        GameStatus.Text = versions.Count > 0 ? "继续使用上次的版本列表。 " + message : message + " 请刷新重试。";
    }

    private static GameVersionKind ClassifyGameVersion(GameVersion version) => version.Type switch
    {
        "release" => GameVersionKind.Release,
        "old_alpha" or "old_beta" => GameVersionKind.Historical,
        "snapshot" when !SpecialVersionIds.Contains(version.Id) => GameVersionKind.Snapshot,
        _ => GameVersionKind.Special
    };

    private void FilterGameVersions(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && versions.Count > 0) UpdateGameVersions();
    }

    private void UpdateGameVersions()
    {
        if (GameVersionType.SelectedValue is not GameVersionKind kind) return;
        var found = versions.Where(version => ClassifyGameVersion(version) == kind).ToArray();
        selectedGameVersions.TryGetValue(kind, out var previous);
        updatingGameVersions = true;
        try
        {
            GameVersions.ItemsSource = found;
            GameVersions.SelectedItem = found.FirstOrDefault(version => version.Id == previous) ?? found.FirstOrDefault();
            GameVersions.IsEnabled = found.Length > 0;
        }
        finally { updatingGameVersions = false; }
        _ = UpdateGameSelectionAsync();
    }

    private async void GameSelected(object sender, SelectionChangedEventArgs e) => await UpdateGameSelectionAsync();

    private async Task UpdateGameSelectionAsync()
    {
        if (!initialized || closed || updatingGameVersions) return;
        var revision = ++loaderRevision; gameSelectionReady = false; InstallGameButton.IsEnabled = false; loaderCancellation?.Cancel(); LoaderVersions.ItemsSource = null;
        if (GameVersions.SelectedItem is not GameVersion game || GameLoader.SelectedItem is not LoaderKind loader)
        {
            LoaderVersions.IsEnabled = false;
            if (versions.Count > 0)
                GameStatus.Text = GameVersions.Items.IsEmpty ? "该类型暂无可用版本，请切换类型或刷新版本。" : "请从列表中选择一个具体版本。";
            return;
        }
        if (GameVersionType.SelectedValue is GameVersionKind kind) selectedGameVersions[kind] = game.Id;
        if (!nameEdited) NewInstanceName.Text = game.Id + (loader == LoaderKind.Vanilla ? "-我的世界" : "-" + loader);
        LoaderVersions.IsEnabled = loader != LoaderKind.Vanilla;
        if (loader == LoaderKind.Vanilla) { GameStatus.Text = "原版 Minecraft · 无模组加载器"; gameSelectionReady = true; ValidateGameName(); return; }
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); cancellation.CancelAfter(TimeSpan.FromSeconds(45));
        loaderCancellation = cancellation; GameStatus.Text = "正在查询加载器版本…";
        try
        {
            var found = await service.GetLoadersAsync(DownloadAvailability.Snapshot(settings()), loader, game.Id, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested(); if (revision != loaderRevision) return;
            LoaderVersions.ItemsSource = found; LoaderVersions.SelectedItem = found.FirstOrDefault(v => v.Stable) ?? found.FirstOrDefault();
            gameSelectionReady = found.Count > 0; ValidateGameName(); GameStatus.Text = found.Count > 0 ? $"找到 {found.Count} 个加载器版本。" : "该游戏版本没有可用的加载器版本。";
        }
        catch (OperationCanceledException) { if (!closed && revision == loaderRevision) GameStatus.Text = "加载器查询已取消或超时，请重新选择。"; }
        catch (Exception ex) { if (!closed && revision == loaderRevision) GameStatus.Text = "无法读取加载器版本：" + ex.Message; }
        finally { if (loaderCancellation == cancellation) loaderCancellation = null; }
    }
    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (NewInstanceName.IsKeyboardFocusWithin) nameEdited = true;
        if (initialized) ValidateGameName();
    }
    private void ValidateGameName()
    {
        try
        {
            InstanceCatalog.RequireAvailableName(settings().GameDirectory, NewInstanceName.Text);
            GameNameStatus.Text = ""; GameNameStatus.Visibility = Visibility.Collapsed;
            InstallGameButton.IsEnabled = gameSelectionReady;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            GameNameStatus.Text = ex.Message; GameNameStatus.Visibility = Visibility.Visible;
            InstallGameButton.IsEnabled = false;
        }
    }
    private void InstallGame(object sender, RoutedEventArgs e)
    {
        try
        {
            if (GameVersions.SelectedItem is not GameVersion game || GameLoader.SelectedItem is not LoaderKind loader) throw new ArgumentException("请先选择游戏版本。");
            var loaderVersion = (LoaderVersions.SelectedItem as LoaderVersion)?.Version;
            if (loader != LoaderKind.Vanilla && loaderVersion is null) throw new ArgumentException("请先选择加载器版本。");
            Enqueue(new(game.Id, NewInstanceName.Text.Trim(), loader, loaderVersion), DownloadAvailability.Snapshot(settings()));
        }
        catch (Exception ex) { GameStatus.Text = ex.Message; }
    }
    internal DownloadTask Enqueue(InstallRequest request, AppSettings snapshot, PackInfo? pack = null, PackReleaseDownload? onlinePack = null)
    {
        if (!canInstall()) throw new InvalidOperationException("请等待当前任务结束后再添加下载任务。");
        DownloadAvailability.RequireSupported(pack, snapshot);
        if (onlinePack?.Project.Platform == PackPlatform.CurseForge && string.IsNullOrWhiteSpace(snapshot.CurseForgeApiKey))
            throw new InvalidOperationException(DownloadAvailability.CurseForgeNotice);
        request = request with { InstanceName = InstanceCatalog.RequireAvailableName(snapshot.GameDirectory, request.InstanceName) };
        var task = Queue.Enqueue(request, DownloadAvailability.Snapshot(snapshot), pack, onlinePack); TasksTab.IsChecked = true; return task;
    }
    private PackSearchFilter ReadFilter() => new(PackQuery.Text.Trim(), VersionFilter.Value(PackGameVersion.Text), CatalogPlatform,
        PackLoader.SelectedIndex <= 0 ? null : PackLoader.SelectedIndex switch { 1 => LoaderKind.Forge, 2 => LoaderKind.Fabric, _ => LoaderKind.NeoForge }, (PackSort)PackSortBox.SelectedIndex)
        { Category = contentKind is null ? SelectedCatalogCategory : null };
    private async void SearchClick(object sender, RoutedEventArgs e) => await SearchAsync(0);
    private async void SearchKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(0); } }
    public bool FocusSearch()
    {
        if (PacksPage.Visibility != Visibility.Visible) return false;
        PackQuery.Focus(); PackQuery.SelectAll(); return true;
    }
    private void CancelSearch(object sender, RoutedEventArgs e) => searchCancellation?.Cancel();
    private void PackSelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (ChoosePackButton is not null) ChoosePackButton.IsEnabled = !closed && searchCancellation is null && PackResults.SelectedItem is not null; }
    private void SetSearchBusy(bool busy)
    {
        SearchButton.IsEnabled = !closed && !busy; SearchButton.Content = busy ? "搜索中…" : "搜索";
        CancelSearchButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BrowseCatalogButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        BrowseCatalogButton.Content = "浏览内容";
        PreviousPage.IsEnabled = !closed && !busy && pageIndex > 0;
        NextPage.IsEnabled = !closed && !busy && hasNext;
        ChoosePackButton.IsEnabled = !closed && !busy && PackResults.SelectedItem is not null;
    }
    private void SetCatalogStatus(string text)
    {
        PackSummary.Text = text;
        PackSummary.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
    private void ResetSearch(object sender, RoutedEventArgs e)
    {
        PackQuery.Clear(); VersionFilter.SelectAll(PackGameVersion); PackLoader.SelectedIndex = 0; PackSortBox.SelectedIndex = 0;
        ResetCatalogCategory();
        ClearCatalogResults();
    }
    private void ClearCatalogResults()
    {
        searchCancellation?.Cancel(); searchCancellation = null;
        PackResults.ItemsSource = null; PackEmpty.Visibility = Visibility.Visible; PackEmpty.Text = "搜索 " + CatalogSourceLabel + " 上的" + CatalogLabel;
        SetCatalogStatus(""); hasNext = false; pageIndex = 0; SetSearchBusy(false);
        PackSummary.ToolTip = null;
        CatalogEmptyHint.Text = "输入名称搜索，或保留全部版本，先浏览热门内容。";
        PackPageLabel.Text = "第 1 页";
        if (contentKind is not null) ApplyContentTarget();
    }
    private async void PreviousSearch(object sender, RoutedEventArgs e) => await SearchAsync(pageIndex - 1, appliedFilter, appliedContentFilter);
    private async void NextSearch(object sender, RoutedEventArgs e) => await SearchAsync(pageIndex + 1, appliedFilter, appliedContentFilter);
    internal async Task SearchAsync(int page, PackSearchFilter? filter = null, ContentFilter? resourceFilter = null)
    {
        if (closed || page < 0) return;
        searchCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); cancellation.CancelAfter(TimeSpan.FromSeconds(45));
        searchCancellation = cancellation; SetSearchBusy(true);
        PackEmpty.Visibility = PackResults.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PackEmpty.Text = "正在查询 " + CatalogSourceLabel + "…"; CatalogEmptyHint.Text = "正在读取项目与版本信息，可按 Esc 取消。";
        SetCatalogStatus("正在搜索" + CatalogLabel + "…");
        PackSummary.ToolTip = null;
        var query = filter ?? ReadFilter();
        var resourceQuery = contentKind is null ? null : resourceFilter ?? ReadContentFilter();
        try
        {
            var snapshot = DownloadAvailability.Snapshot(settings());
            var request = resourceQuery is null ? service.SearchAsync(snapshot, query, page, cancellation.Token)
                : contentService.SearchAsync(snapshot, resourceQuery, page, cancellation.Token);
            var result = await request.WaitAsync(cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            var pageChanged = pageIndex != result.Page;
            appliedFilter = query; pageIndex = result.Page; hasNext = result.HasNext;
            appliedContentFilter = resourceQuery;
            var selectedId = pageChanged ? null : (PackResults.SelectedItem as PackSearchCard)?.Project.Id;
            var cards = result.Projects.Select(project => new PackSearchCard(project)).ToArray();
            PackResults.ItemsSource = cards; ControlMotion.Fade(PackResults); PackResults.SelectedItem = cards.FirstOrDefault(card => card.Project.Id == selectedId) ?? cards.FirstOrDefault();
            if (pageChanged && cards.Length > 0) PackResults.ScrollIntoView(cards[0]);
            PackEmpty.Visibility = result.Projects.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PackEmpty.Text = result.Notices.Count > 0 ? string.Join("\n", result.Notices) : "没有匹配结果，请调整筛选条件。";
            CatalogEmptyHint.Text = SelectedCatalogCategory is null ? "试试简短的名称、选择全部版本，或重置筛选条件。" : "试试选择全部类型，或放宽其他筛选条件。";
            SetCatalogStatus(string.Join("；", result.Notices));
            PackPageLabel.Text = $"第 {pageIndex + 1} 页";
        }
        catch (OperationCanceledException)
        {
            if (!closed && searchCancellation == cancellation)
            {
                PackEmpty.Text = "搜索已取消或超时"; CatalogEmptyHint.Text = "检查网络后重新搜索，或调整筛选条件。";
                SetCatalogStatus(PackResults.Items.Count > 0 ? "搜索已取消，保留上次结果。" : "搜索已取消，可重新搜索。");
            }
        }
        catch (Exception ex)
        {
            if (!closed && searchCancellation == cancellation)
            {
                PackEmpty.Text = "暂时无法完成搜索"; CatalogEmptyHint.Text = "请检查网络后重新搜索。";
                SetCatalogStatus(ex is CurseForgeRequestException ? ex.Message : "搜索未完成，请检查网络后重试。" + (PackResults.Items.Count > 0 ? "（保留上次结果）" : ""));
                PackSummary.ToolTip = ex.Message;
            }
        }
        finally
        {
            if (searchCancellation == cancellation)
            {
                searchCancellation = null; SetSearchBusy(false);
                if (PackEmpty.Visibility == Visibility.Visible) BrowseCatalogButton.Content = "重新搜索";
            }
        }
    }
    private void OpenPack(object sender, RoutedEventArgs e)
    {
        if (searchCancellation is not null) return;
        if (PackResults.SelectedItem is not PackSearchCard card) { SetCatalogStatus("请先选择一个" + CatalogLabel + "。"); return; }
        if (contentKind is not null) { OpenContent(card.Project); return; }
        var project = card.Project;
        var dialog = new PackReleaseWindow(OwnerWindow, project, appliedFilter, DownloadAvailability.Snapshot(settings()), service,
            (request, snapshot, release) => Enqueue(request, snapshot, onlinePack: release));
        dialog.ShowDialog();
    }
    private void OpenPackRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element && ItemsControl.ContainerFromElement(PackResults, element) is ListBoxItem row)
        { PackResults.SelectedItem = row.DataContext; e.Handled = true; OpenPack(sender, e); }
    }
    private void PackKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; OpenPack(sender, e); } }
    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "导入本地整合包", Filter = "整合包|*.mrpack;*.zip" };
        if (picker.ShowDialog(OwnerWindow) == true) await ImportAsync(picker.FileName);
    }
    internal bool IsPreparingArchive => preparing;
    private void CancelArchiveImport(object sender, RoutedEventArgs e) => importCancellation?.Cancel();
    internal bool CanImportArchive => initialized && !preparing && !closed && canInstall();
    internal async Task ImportAsync(string path)
    {
        if (!CanImportArchive) return;
        preparing = true;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        importCancellation = cancellation;
        ArchiveImportStatus.Text = "正在识别整合包：" + Path.GetFileName(path);
        ArchiveImportStatusPanel.Visibility = Visibility.Visible;
        var snapshot = DownloadAvailability.Snapshot(settings());
        try
        {
            // Paint feedback before starting even a synchronously completing provider.
            await Dispatcher.Yield(DispatcherPriority.Render);
            cancellation.Token.ThrowIfCancellationRequested();
            var pack = await service.InspectAsync(path, cancellation.Token).WaitAsync(cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!canInstall()) throw new InvalidOperationException("请等待当前任务结束后再导入整合包。");
            ArchiveImportStatusPanel.Visibility = Visibility.Collapsed;
            DownloadAvailability.RequireSupported(pack);
            var confirmation = new PackConfirmationWindow(OwnerWindow, pack, snapshot);
            if (confirmation.ShowDialog() == true) Enqueue(confirmation.Request!, confirmation.Settings, pack);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed) MessageWindow.Inform(OwnerWindow, ex.Message, "整合包导入未完成"); }
        finally { preparing = false; importCancellation = null; ArchiveImportStatusPanel.Visibility = Visibility.Collapsed; }
    }
    private void Changed(object? sender, EventArgs e) { if (!closed) { UpdateQueue(); QueueChanged?.Invoke(this, EventArgs.Empty); } }
    private void Settled(DownloadTask task) { if (!closed && task.State == DownloadTaskState.Completed) installed?.Invoke(task); }
    private void UpdateQueue()
    {
        if (queue is null) return;
        var tasks = queue.Items; TasksEmpty.Visibility = tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TasksSummary.Text = tasks.Count == 0 ? "无下载任务" : $"共 {tasks.Count} 项 · {tasks.Count(t => t.State == DownloadTaskState.Running)} 项下载中 · {tasks.Count(t => t.State == DownloadTaskState.Queued)} 项等待";
        TasksTab.Content = tasks.Count == 0 ? "下载任务" : $"下载任务（{tasks.Count}）";
    }
    private void ToggleTask(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DownloadTask task }) return;
        if (task.ShowPause) Queue.Pause(task);
        else if (canInstall()) Queue.Resume(task);
        else MessageWindow.Inform(OwnerWindow, "请等待当前任务结束后再继续下载。");
    }
    private void CancelTask(object sender, RoutedEventArgs e) { if (sender is Button { DataContext: DownloadTask task }) Queue.Cancel(task); }
    private void ClearTasks(object sender, RoutedEventArgs e) => Queue.ClearEnded();
    public Task ShutdownAsync()
    {
        if (!closed) { closed = true; lifetime.Cancel(); timer.Stop(); }
        return queue?.ShutdownAsync() ?? Task.CompletedTask;
    }
}
