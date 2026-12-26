using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BlockDock.Core;
using Island.Core;
using Microsoft.Win32;

namespace Island.App;

public partial class WorldBrowser : UserControl
{
    private sealed record Row(SavedWorld World, WorldPlayTime? Time, ImageSource? Image, InstancePreferences Preferences) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public void UpdatePin() => PropertyChanged?.Invoke(this, new(nameof(PinText)));
        public string PinText => Preferences.PinnedWorld == World.FolderName ? "取消固定" : "固定";
        public bool CanPin => !World.Unreadable;
        public string Information => World.Unreadable ? "存档信息无法读取，仍可备份" :
            $"{World.Mode}  ·  {(World.VersionName.Length > 0 ? World.VersionName : "版本未知")}  ·  {World.LastPlayed.LocalDateTime:yyyy.MM.dd HH:mm}";
        public string Folder => "文件夹  " + World.FolderName;
        public string Duration => Time?.Label ?? "暂无统计";
        public string Source => Time?.Source ?? "游玩时长";
    }

    private readonly string runtime;
    private readonly InstancePreferences preferences;
    private readonly Action save;
    private readonly string? player;
    private readonly CancellationToken lifetime;
    private CancellationTokenSource? exporting;
    private bool loaded;
    internal bool IsExporting => exporting != null;

    internal WorldBrowser(InstanceCard card, Action save, string? player, CancellationToken lifetime)
    {
        preferences = card.Preferences;
        this.save = save;
        runtime = card.RuntimeDirectory; this.player = player; this.lifetime = lifetime;
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible && !loaded) Refresh(this, new RoutedEventArgs()); };
    }

    private async void Refresh(object sender, RoutedEventArgs e)
    {
        if (!RefreshButton.IsEnabled) return;
        loaded = true; KeysButton.IsEnabled = RefreshButton.IsEnabled = false; UpdateSelection(); Status.Text = "正在读取存档…";
        try
        {
            var rows = await Task.Run(() => WorldHistory.List(runtime, lifetime).Select(world =>
                new Row(world, WorldFiles.PlayTime(runtime, world.FolderName, player, lifetime), WorldThumbnail.Load(world.IconPath, 80), preferences)).ToArray(), lifetime);
            lifetime.ThrowIfCancellationRequested();
            Worlds.ItemsSource = rows;
            if (rows.Length > 0) ControlMotion.Fade(Worlds);
            Status.Text = rows.Length == 0 ? "这个运行目录还没有单人存档。进入游戏创建世界后，点击刷新。" :
                "选中的世界会保存在同一个 ZIP 中，解压到 saves 文件夹即可恢复。";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { KeysButton.IsEnabled = RefreshButton.IsEnabled = true; UpdateSelection(); }
    }

    private void Changed(object sender, SelectionChangedEventArgs e) => UpdateSelection();
    private void UpdateSelection()
    {
        var count = Worlds.SelectedItems.Count;
        CountLabel.Text = $"已选 {count} / {Worlds.Items.Count}";
        SelectAllBox.IsChecked = count > 0 && count == Worlds.Items.Count;
        SelectAllBox.IsEnabled = Worlds.Items.Count > 0 && !IsExporting;
        BackupButton.IsEnabled = count > 0 && !IsExporting && RefreshButton.IsEnabled;
    }
    private void SelectAll(object sender, RoutedEventArgs e)
    {
        if (SelectAllBox.IsChecked == true) Worlds.SelectAll(); else Worlds.UnselectAll();
    }
    private void PinWorld(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Row row } || !row.CanPin) return;
        var previous = preferences.PinnedWorld;
        preferences.PinnedWorld = previous == row.World.FolderName ? null : row.World.FolderName;
        try
        {
            save();
            foreach (Row item in Worlds.Items) item.UpdatePin();
            Status.Text = preferences.PinnedWorld is null ? "已取消固定，首页会优先显示最近的存档。" : "已固定「" + row.World.Name + "」，首页可一键继续。";
        }
        catch (Exception ex) { preferences.PinnedWorld = previous; Status.Text = ex.Message; }
    }

    private void OpenWorld(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Row row }) return;
        try
        {
            var path = SafePaths.Under(runtime, "saves/" + row.World.FolderName);
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("存档文件夹已移动，请刷新列表。");
            MainWindow.OpenPath(path);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void Cancel(object sender, RoutedEventArgs e) => exporting?.Cancel();
    private async void Backup(object sender, RoutedEventArgs e) => await ExportAsync(false);
    private async void ExportKeys(object sender, RoutedEventArgs e) => await ExportAsync(true);
    private async Task ExportAsync(bool keys)
    {
        if (IsExporting) return;
        var selected = Worlds.SelectedItems.Cast<Row>().Select(row => row.World.FolderName).ToArray();
        var picker = new SaveFileDialog
        {
            Title = keys ? "导出键位配置" : "备份所选存档", DefaultExt = keys ? ".txt" : ".zip",
            FileName = (keys ? "键位配置-" : "存档备份-") + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            Filter = keys ? "Minecraft 键位配置|*.txt" : "ZIP 备份|*.zip"
        };
        using var job = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        try
        {
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            exporting = job;
            Worlds.IsEnabled = KeysButton.IsEnabled = RefreshButton.IsEnabled = false;
            CancelButton.Visibility = Visibility.Visible; UpdateSelection();
            Status.Text = "正在导出…";
            var path = picker.FileName;
            if (keys)
            {
                var count = await WorldFiles.ExportKeysAsync(runtime, path, job.Token);
                Status.Text = $"已导出 {count} 条键位记录到 {path}";
            }
            else
            {
                var progress = new Progress<string>(value => { if (exporting == job) Status.Text = value; });
                await Task.Run(() => WorldFiles.BackupAsync(runtime, selected, path, progress, job.Token));
                Status.Text = $"已备份 {selected.Length} 个存档到 {path}";
            }
        }
        catch (OperationCanceledException) { Status.Text = "导出已取消。"; }
        catch (Exception ex) { Status.Text = "导出失败，请确认文件未被占用。" + ex.Message; }
        finally
        {
            exporting = null; CancelButton.Visibility = Visibility.Collapsed;
            Worlds.IsEnabled = KeysButton.IsEnabled = RefreshButton.IsEnabled = true; UpdateSelection();
        }
    }
}
