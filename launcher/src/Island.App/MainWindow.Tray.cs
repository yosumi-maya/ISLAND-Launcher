using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using Forms = System.Windows.Forms;
using Island.Core;

namespace Island.App;

public partial class MainWindow
{
    private Forms.NotifyIcon? tray;
    private WindowState beforePlay;
    private bool movedForGame;

    private void InitializeGameWindow()
    {
        GameWindowBox.ItemsSource = new[] { "保持显示", "最小化到任务栏", "最小化到系统托盘" };
        GameWindowBox.SelectedIndex = Enum.IsDefined(state.GameWindow) ? (int)state.GameWindow : 0;
        RestoreAfterPlayBox.IsChecked = state.RestoreAfterPlay;
        GameWindowBox.SelectionChanged += SaveWindowMode;
        RestoreAfterPlayBox.Click += SaveWindowMode;
        Closed += (_, _) => DisposeTray();
    }

    private void SaveWindowMode(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        var old = (state.GameWindow, state.RestoreAfterPlay);
        state.GameWindow = (GameWindowMode)GameWindowBox.SelectedIndex;
        state.RestoreAfterPlay = RestoreAfterPlayBox.IsChecked == true;
        try { store.Save(state); }
        catch (Exception ex)
        {
            (state.GameWindow, state.RestoreAfterPlay) = old;
            GameWindowBox.SelectionChanged -= SaveWindowMode;
            GameWindowBox.SelectedIndex = (int)state.GameWindow;
            GameWindowBox.SelectionChanged += SaveWindowMode;
            RestoreAfterPlayBox.IsChecked = state.RestoreAfterPlay;
            ShowSettingsFeedback(ex.Message, true);
        }
    }

    internal void ApplyPlayingWindow()
    {
        if (state.GameWindow == GameWindowMode.Visible) return;
        beforePlay = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        movedForGame = true;
        if (state.GameWindow == GameWindowMode.Tray)
        {
            try
            {
                EnsureTray();
                Hide();
                return;
            }
            catch (Exception ex)
            {
                DisposeTray();
                Log("无法创建托盘图标，已改为最小化到任务栏。" + ex.Message);
            }
        }
        WindowState = WindowState.Minimized;
    }

    private void EnsureTray()
    {
        if (tray is not null) return;
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/岛屿启动器;component/Island.ico"))!.Stream;
        using var icon = new System.Drawing.Icon(stream, 32, 32);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开岛屿启动器", null, (_, _) => RestoreFromTray());
        var downloads = menu.Items.Add("下载任务", null, (_, _) =>
        {
            RestoreFromTray();
            NavDownloads.IsChecked = true;
            DownloadCenterView.TasksTab.IsChecked = true;
        });
        var back = menu.Items.Add("返回游戏", null, (_, _) => FocusGame());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出启动器…", null, (_, _) => { RestoreFromTray(); Close(); });
        menu.Opening += (_, _) =>
        {
            var queue = DownloadCenterView.Queue;
            downloads.Text = queue.Current is { } current ? $"下载任务   {current.PercentLabel}" : $"下载任务   {queue.Items.Count(t => !t.IsEnded)} 项未完成";
            back.Enabled = game is { HasExited: false };
        };
        tray = new Forms.NotifyIcon { Icon = (System.Drawing.Icon)icon.Clone(), Text = "岛屿启动器", ContextMenuStrip = menu };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) RestoreFromTray(); };
        tray.Visible = true;
    }

    private void DisposeTray()
    {
        if (tray is null) return;
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Icon?.Dispose();
        tray.Dispose();
        tray = null;
    }

    private void RestoreFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = beforePlay;
        Activate();
        if (game is null) DisposeTray();
    }

    internal void FinishPlayingWindow(bool failed)
    {
        if (!movedForGame) return;
        movedForGame = false;
        if (!closeAfterOperation && (state.RestoreAfterPlay || failed)) RestoreFromTray();
        if (IsVisible || closeAfterOperation) DisposeTray();
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);

    private void FocusGame()
    {
        try
        {
            if (game is null || game.HasExited) return;
            game.Refresh();
            var handle = game.MainWindowHandle;
            if (handle != IntPtr.Zero)
            {
                if (IsIconic(handle)) ShowWindowAsync(handle, 9);
                if (SetForegroundWindow(handle)) return;
            }
            RestoreFromTray();
            ShowSettingsFeedback("暂时无法切换，游戏窗口可能还在加载。");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { RestoreFromTray(); }
    }
}
