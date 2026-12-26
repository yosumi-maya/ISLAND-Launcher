using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Island.Core;

namespace Island.App;

public partial class MainWindow
{
    private readonly MenuItem dollCleanMemoryItem = new() { Name = "DollCleanMemoryMenuItem", Header = "清理内存" };
    private readonly DispatcherTimer dollMemoryFeedbackTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    internal Popup DollMemoryFeedback { get; } = new() { Placement = PlacementMode.Center, StaysOpen = true,
        AllowsTransparency = true, PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None, HorizontalOffset = 8 };

    private void InitializeDollMemoryMenu()
    {
        var menu = SidebarDoll.ContextMenu!;
        menu.Items.Add(new Separator()); menu.Items.Add(dollCleanMemoryItem);
        dollCleanMemoryItem.Click += CleanMemoryNow;
        var capeItem = new MenuItem { Header = "切换正版披风…" };
        capeItem.Click += (_, _) => { var account = state.Accounts.FirstOrDefault(a => a.Id == state.SelectedAccountId); if (account is not null) OpenCapeWindow(account); };
        menu.Items.Add(capeItem);
        menu.Opened += (_, _) => capeItem.IsEnabled = operation is null && state.Accounts.Any(a => a.Id == state.SelectedAccountId && a.Microsoft);
        dollMemoryFeedbackTimer.Tick += (_, _) => { HideFeedback(); };
        Closed += (_, _) => { HideFeedback(); };
    }

    private void ShowRuntimeFeedback(string text)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontFamily = FontFamily, FontSize = 12 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var surface = new Border { Child = label, MaxWidth = 320, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        surface.SetResourceReference(Border.BackgroundProperty, "Surface"); surface.SetResourceReference(Border.BorderBrushProperty, "Line");
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        HideFeedback();
        DollMemoryFeedback.PlacementTarget = MainContentSurface;
        DollMemoryFeedback.Child = surface;
        DollMemoryFeedback.IsOpen = true;
        dollMemoryFeedbackTimer.Start();
    }

    internal Border MemoryFeedbackHost => BarMemoryHost.Child is null ? PageMemoryHost : BarMemoryHost;

    private void HideFeedback()
    {
        dollMemoryFeedbackTimer.Stop();
        DollMemoryFeedback.IsOpen = false;
        MemoryFeedbackHost.Child = null;
        LaunchActionsColumn.Width = GridLength.Auto;
        LaunchBarHost.ShowFeedback(false);
    }

    private void ShowMemoryFeedback(MemoryBubble bubble, bool dismiss = true)
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        HideFeedback();
        if (LibraryPage.IsVisible)
        {
            LaunchActionsColumn.Width = new GridLength(1, GridUnitType.Star);
            BarMemoryHost.Child = bubble;
            LaunchBarHost.ShowFeedback(true);
        }
        else PageMemoryHost.Child = bubble;
        bubble.Reveal(dismiss ? dollMemoryFeedbackTimer.Interval : null);
        if (dismiss) dollMemoryFeedbackTimer.Start();
    }

    private async void CleanMemoryNow(object sender, RoutedEventArgs e)
    {
        if (operation is not null || game is not null) return;
        var fromDoll = ReferenceEquals(sender, dollCleanMemoryItem);
        if (!fromDoll && !MessageWindow.Confirm(this, "立即清理内存", "现在回收系统工作集与备用内存？Windows 可能请求管理员授权。", "立即清理")) return;
        await RunOperationAsync(token => CleanMemoryAsync(token, beforeLaunch: false), "正在清理内存…");
    }

    private async Task<MemoryCleanupResult> CleanMemoryAsync(CancellationToken token, bool beforeLaunch)
    {
        OperationLabel.Text = "正在清理内存（Windows 可能请求管理员授权）…";
        MemoryCleanupStatus.Visibility = Visibility.Visible;
        MemoryCleanupStatus.Text = "正在回收系统工作集和备用内存…";
        CleanMemoryNowButton.Content = "清理中…";
        dollCleanMemoryItem.Header = "清理中…";
        HideFeedback();
        if (beforeLaunch) ShowMemoryFeedback(new MemoryBubble("正在清理内存…", "清理结束后再启动 Minecraft。"), dismiss: false);
        Log("内存清理：" + MemoryCleanupStatus.Text);
        try
        {
            var before = AvailableMemory();
            MemoryCleanupResult result;
            try { result = await cleanMemory(token); }
            catch (Exception ex) when (ex is not OperationCanceledException) { result = new(MemoryCleanupOutcome.Failed, ex.Message); }
            token.ThrowIfCancellationRequested();
            Log("内存清理：" + (beforeLaunch ? result.Message : result.Summary));
            var after = AvailableMemory();
            var readings = before is not null && after is not null ? $"系统可用内存：{before / 1024d:0.00} → {after / 1024d:0.00} GB（实时读数）" : "";
            if (readings.Length > 0) Log(readings);
            MemoryCleanupStatus.Text = result.Report(before, after);
            ShowMemoryFeedback(MemoryBubble.Result(result, before, after));
            GlobalMemoryEditor.Refresh();
            if (!beforeLaunch && SettingsPage.IsVisible)
            {
                MemoryCleanupStatus.UpdateLayout(); MemoryCleanupStatus.BringIntoView();
            }
            return result;
        }
        catch (OperationCanceledException)
        {
            MemoryCleanupStatus.Text = "已取消内存清理任务。";
            ShowMemoryFeedback(new MemoryBubble("已取消内存清理", beforeLaunch ? "本次未启动 Minecraft。" : "可以稍后再试。"));
            throw;
        }
        finally { CleanMemoryNowButton.Content = "立即清理"; dollCleanMemoryItem.Header = "清理内存"; }
    }
}
