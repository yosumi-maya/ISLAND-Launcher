using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BlockDock.Core;
using Island.Core;

namespace Island.App;

public partial class MainWindow
{
    private sealed record RecentGame(InstanceCard Card, SavedWorld? World, DateTimeOffset? PlayedAt)
    {
        public IReadOnlyList<SavedWorld> Choices { get; init; } = [];
    }
    private string? observedServer;
    private RecentGame? recentGame;
    private CancellationTokenSource? recentGameLookup;

    private async Task RefreshRecentGameAsync()
    {
        recentGameLookup?.Cancel();
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        recentGameLookup = lookup;
        var token = lookup.Token;
        var selected = Selected;
        var candidates = selected is null ? RecentGameCandidates() : [new RecentGame(selected, null, selected.Preferences.LastPlayed)];

        ShowRecentGame(selected is null ? null : candidates[0], selected is not null, loading: candidates.Length > 0);
        if (candidates.Length == 0)
        {
            recentGameLookup = null;
            return;
        }
        try
        {
            var (recent, thumbnail) = await Task.Run(() =>
            {
                var result = LoadRecentGame(candidates, selected is not null, token);
                token.ThrowIfCancellationRequested();
                return (result, WorldThumbnail.Load(result?.World?.IconPath));
            }, token);
            if (!token.IsCancellationRequested) ShowRecentGame(recent, selected is not null, thumbnail: thumbnail);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(recentGameLookup, lookup)) recentGameLookup = null;
        }
    }

    private RecentGame[] RecentGameCandidates()
    {
        var candidates = new List<RecentGame>();
        foreach (var group in cards.GroupBy(card => card.RuntimeDirectory, StringComparer.OrdinalIgnoreCase))
        {
            // Shared saves cannot identify a version. Prefer an actual launch record or the folder's last selection.
            var card = group.OrderByDescending(card => card.Preferences.LastPlayed).First();
            if (group.Count() > 1 && card.Preferences.LastPlayed is null)
            {
                var previous = state.GameFolders.First(folder => GameFolder.SamePath(folder.Directory, card.GameDirectory)).LastSelectedInstanceId;
                card = group.FirstOrDefault(candidate => candidate.Id == previous);
                if (card is null) continue;
            }
            candidates.Add(new(card, null, card.Preferences.LastPlayed));
        }
        return candidates.ToArray();
    }

    private static RecentGame? LoadRecentGame(RecentGame[] candidates, bool hasSelection, CancellationToken token)
    {
        RecentGame? recent = null;
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            var choices = WorldHistory.List(candidate.Card.RuntimeDirectory, token).Where(w => !w.Unreadable).ToArray();
            var world = choices.FirstOrDefault(w => w.FolderName == candidate.Card.Preferences.PinnedWorld) ?? choices.FirstOrDefault();
            if (hasSelection) return candidate with { World = world, Choices = choices };
            var played = candidate.PlayedAt;
            if (world is not null && (played is null || world.LastPlayed > played)) played = world.LastPlayed;
            if (played is not null && (recent is null || played > recent.PlayedAt))
                recent = candidate with { World = world, PlayedAt = played, Choices = choices };
        }
        return recent;
    }

    private void ShowRecentGame(RecentGame? recent, bool hasSelection, bool loading = false, ImageSource? thumbnail = null)
    {
        var displayName = recent?.Card.DisplayName ?? "还没有游玩记录";
        var worldName = loading ? "正在读取存档…" : recent?.World?.Name ?? (recent is null ? "还没有地图记录" : "尚未发现单人存档");
        if (RecentInstanceName.Text != displayName) ControlMotion.Fade(RecentSummary);
        if (!loading && (RecentWorldName.Text != worldName || RecentWorldThumbnail.Source != thumbnail))
            ControlMotion.Fade(RecentMapSurface);
        recentGame = loading ? null : recent;
        RecentInstanceCaption.Text = hasSelection ? "当前实例" : "上次游玩";
        RecentInstanceName.Text = displayName;
        RecentInstanceDetail.Text = recent is null ? "从下方选择实例，开始你的第一次游玩。" : recent.Card.FolderName + "  ·  " + recent.Card.VersionLine + "  ·  " + recent.Card.Loader;
        RecentWorldName.Text = worldName;
        RecentWorldName.ToolTip = recent?.World?.Name;
        ChooseWorldButton.IsEnabled = recentGame != null;
        RecentWorldCaption.Text = recent?.World is { } shown
            ? (shown.FolderName == recent.Card.Preferences.PinnedWorld ? "已固定" : "选择存档") + "  ·  " + shown.Mode + "  ▾"
            : recent?.Card.Preferences.LastServer != null ? "存档与上次服务器  ▾" : "选择存档  ▾";
        RecentWorldThumbnail.Source = thumbnail;
        RecentWorldThumbnailFrame.Visibility = thumbnail is not null ? Visibility.Visible : Visibility.Collapsed;
        var lastPlayed = recent?.World?.LastPlayed ?? recent?.PlayedAt;
        RecentPlayedTime.Text = lastPlayed is null ? "尚未游玩" : "上次游玩  " + lastPlayed.Value.ToLocalTime().ToString("yyyy.MM.dd  HH:mm");
        ContinueButton.IsEnabled = recentGame is not null && CanContinue(recentGame.Card);
    }
    private void ClipRecentWorld(object sender, SizeChangedEventArgs e) => ((FrameworkElement)sender).Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
    private void ClipWorldThumbnail(object sender, SizeChangedEventArgs e) => ((FrameworkElement)sender).Clip = new RectangleGeometry(new Rect(e.NewSize), 8, 8);
    private void ChooseWorld(object sender, RoutedEventArgs e)
    {
        if (CreateWorldMenu() is { } menu) menu.IsOpen = true;
    }

    internal ContextMenu? CreateWorldMenu()
    {
        if (recentGame is not { } recent) return null;
        var card = recent.Card;
        var menu = new ContextMenu { PlacementTarget = RecentMapSurface, Placement = PlacementMode.Bottom, MinWidth = 250, MaxHeight = 440 };
        menu.SetResourceReference(Control.BackgroundProperty, "Surface");
        menu.SetResourceReference(Control.ForegroundProperty, "Ink");
        if (recent.World is { } current)
        {
            var pinned = card.Preferences.PinnedWorld == current.FolderName;
            var pin = new MenuItem { Header = pinned ? "取消固定当前存档" : "固定当前存档" };
            pin.Click += async (_, _) =>
            {
                var previous = card.Preferences.PinnedWorld;
                card.Preferences.PinnedWorld = pinned ? null : current.FolderName;
                try { store.Save(state); await RefreshRecentGameAsync(); }
                catch (Exception ex) { card.Preferences.PinnedWorld = previous; Report(ex); }
            };
            menu.Items.Add(pin);
            menu.Items.Add(new Separator());
        }
        foreach (var world in recent.Choices.Take(10))
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = $"{world.Name}   ·   {world.Mode}   {world.LastPlayed.LocalDateTime:MM.dd HH:mm}",
                    MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap },
                ToolTip = world.FolderName + "   " + world.VersionName, IsChecked = world == recent.World
            };
            item.Click += (_, _) =>
            {
                if (recentGame != recent) return;
                ShowRecentGame(recent with { World = world }, Selected is not null, thumbnail: WorldThumbnail.Load(world.IconPath));
            };
            menu.Items.Add(item);
        }
        if (ServerHistory.TryParse(card.Preferences.LastServer, out _, out _))
        {
            var server = card.Preferences.LastServer!;
            var connect = new MenuItem { Header = "进入上次服务器   " + server, IsEnabled = CanContinue(card) };
            connect.Click += async (_, _) =>
            {
                if (!CanContinue(card)) return;
                try { await LaunchInstanceAsync(card, activateFolder: true, server: server); }
                catch (Exception ex) { Report(ex); }
            };
            menu.Items.Add(connect);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = "管理全部存档与备份", IsEnabled = operation is null && game is null };
        manage.Click += (_, _) =>
        {
            if (operation is not null || game is not null) return;
            try { OpenInstanceManagement(card); (ActiveManagementPage as InstancePage)?.SelectSection(3); }
            catch (Exception ex) { Report(ex); }
        };
        menu.Items.Add(manage);
        return menu;
    }

    private bool CanContinue(InstanceCard card) => operation is null && game is null && !Conflicts(DownloadCenterView.Queue.Current, card);
    private async void ContinueGame(object sender, RoutedEventArgs e)
    {
        if (recentGame is not { } recent || operation is not null || game is not null) return;
        try
        {
            if (recent.World is { } world)
            {
                var path = SafePaths.Under(recent.Card.RuntimeDirectory, "saves/" + world.FolderName + "/level.dat");
                if (File.Exists(path))
                {
                    var info = await Task.Run(() => WorldHistory.Read(path, world.FolderName));
                    if (recentGame != recent || !CanContinue(recent.Card)) return;
                    if (WorldHistory.VersionDiffers(info, recent.Card.Instance.Minecraft) &&
                        !MessageWindow.Confirm(this, "存档与实例版本不同",
                            $"「{info.Name}」上次使用 {info.VersionName}，当前实例是 {recent.Card.Instance.Minecraft}。\n跨版本打开可能损坏存档，建议先在实例管理中导出备份。", "仍然进入")) return;
                }
            }
            if (CanContinue(recent.Card)) await LaunchInstanceAsync(recent.Card, recent.World?.FolderName, activateFolder: true);
        }
        catch (Exception ex) { Report(ex); }
    }
}
