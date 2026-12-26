using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Island.Core;
using Microsoft.Win32;

namespace Island.App;

public partial class MainWindow
{
    private LaunchDiagnosis? diagnosis;
    private InstanceCard? failureCard;
    private string reportText = "";

    private static string SessionKey(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private async Task RecoverInterruptedGameAsync()
    {
        var directory = Path.Combine(store.DirectoryPath, "logs");
        var seen = Path.Combine(store.DirectoryPath, "last-recovered.txt");
        try
        {
            var previous = await Task.Run(() =>
            {
                if (!Directory.Exists(directory)) return null;
                var file = new DirectoryInfo(directory).EnumerateFiles("????????-??????-???.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (file is null || File.Exists(seen) && File.ReadAllText(seen) == file.Name) return null;
                // A live launcher still owns its log for writing. Don't diagnose that session.
                using var input = new StreamReader(File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read));
                var buffer = new char[8192];
                var header = new string(buffer, 0, input.ReadBlock(buffer, 0, buffer.Length));
                var instance = Regex.Match(header, @"(?m)^Island Launcher · (.+) · Java [^\r\n]+");
                if (!instance.Success) return null;
                var process = Regex.Match(header, @"(?m)^Island JVM (\d+) ([A-F0-9]{64})");
                return new { File = file, Id = instance.Groups[1].Value, Key = process.Groups[2].Value,
                    Pid = int.TryParse(process.Groups[1].Value, out var pid) ? (int?)pid : null };
            });
            if (previous is null || lifetime.IsCancellationRequested || currentLog.Length != 0) return;
            var matches = cards.Where(c => c.Id == previous.Id &&
                (previous.Key.Length == 0 || SessionKey(c.Key) == previous.Key)).ToArray();
            if (matches.Length != 1) return;
            var player = state.Accounts.FirstOrDefault(a => a.Id == state.SelectedAccountId);
            await ShowDiagnosisAsync(matches[0], null, previous.File.CreationTimeUtc, player, previous.File.FullName,
                previous.Pid, previous.File.LastWriteTimeUtc.AddMinutes(2));
            if (diagnosis != null && currentLog.Length == 0) await File.WriteAllTextAsync(seen, previous.File.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        catch (Exception ex) { if (!lifetime.IsCancellationRequested) Log("上次游戏诊断未完成：" + ex.Message); }
    }

    private async Task<bool> ShowDiagnosisAsync(InstanceCard card, int? exit, DateTime startedUtc, PlayerAccount? player,
        string path, int? pid, DateTime? end = null)
    {
        var secret = sensitiveToken;
        var runtime = card.RuntimeDirectory;
        var fallback = path.Length == 0 ? LogBox.Text : "";
        var status = exit.HasValue ? $"退出码 {exit}" : $"上次游戏  {startedUtc.ToLocalTime():MM.dd HH:mm}  ·  未记录退出码";
        var (analysis, report) = await Task.Run(() =>
        {
            var text = CrashAnalysis.ReadSession(runtime, path, startedUtc, fallback, pid, end);
            if (exit is null && (text.Contains("\nIsland finished ", StringComparison.Ordinal) ||
                !(CrashAnalysis.NativeFailure(text) || text.Contains("JVM fatal error") ||
                  text.Contains("Minecraft crash report") || text.Contains("java.lang.OutOfMemoryError"))))
                return (null, "");
            if (CrashAnalysis.IsShutdownTimeout(exit, text, runtime, startedUtc, end))
                return (null, "");
            if (secret.Length > 0) text = text.Replace(secret, "[已隐藏凭据]", StringComparison.Ordinal);
            var result = CrashAnalysis.Analyze(text);
            var output = $"Minecraft {card.Instance.Minecraft}   {card.Loader}\n{status}\n{result.Title}\n{result.Suggestion}\n\n{text}";
            return ((LaunchDiagnosis?)result, CrashAnalysis.ForExport(output, player?.Name, player?.Uuid, card.GameDirectory, card.RuntimeDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), card.Preferences.LastServer));
        });
        if (analysis is null) return false;
        if (lifetime.IsCancellationRequested || exit is null && currentLog.Length != 0) return true;
        diagnosis = analysis;
        failureCard = card;
        reportText = report;
        DiagnosisTitle.Text = (exit.HasValue ? "游戏异常退出" : "已恢复上次崩溃分析") + "   ·   " + analysis.Title;
        DiagnosisDescription.Text = $"{card.DisplayName}   /   {status}     {analysis.Suggestion}";
        if (exit is null) Log(analysis.Title + "  " + analysis.Suggestion);
        RecoveryButton.Content = analysis.Action switch
        {
            RecoveryAction.Dependency => "查找缺失前置",
            RecoveryAction.Mods => "管理模组",
            RecoveryAction.Memory => "检查内存设置",
            RecoveryAction.Java => "检查运行设置",
            _ => "打开日志目录"
        };
        DiagnosisPanel.Visibility = Visibility.Visible;
        if (exit.HasValue || LibraryPage.IsVisible && ActiveManagementPage is null) NavLogs.IsChecked = true;
        else ShowSettingsFeedback("已恢复上次崩溃分析，请查看运行日志。");
        LogBox.ScrollToEnd();
        return true;
    }

    private void RecoverLaunch(object sender, RoutedEventArgs e)
    {
        if (failureCard is null || diagnosis is null || operation != null) return;
        var card = cards.FirstOrDefault(item => item.Key == failureCard.Key);
        if (card is null) { Notice("原实例已移除。"); return; }
        try
        {
            switch (diagnosis.Action)
            {
                case RecoveryAction.Dependency:
                    NavDownloads.IsChecked = true;
                    DownloadCenterView.FindDependency(card.Key, diagnosis.Dependency!);
                    break;
                case RecoveryAction.Mods:
                    OpenModManagement(card);
                    break;
                case RecoveryAction.Java:
                case RecoveryAction.Memory:
                    OpenInstanceManagement(card);
                    (ActiveManagementPage as InstancePage)?.SelectSection(1);
                    break;
                default:
                    OpenLogs(sender, e);
                    break;
            }
        }
        catch (Exception ex) { Report(ex); }
    }

    private void ShowReport(object sender, RoutedEventArgs e)
    {
        if (diagnosis is not null) new ReportWindow(this, diagnosis, reportText).ShowDialog();
    }

    private sealed class ReportWindow : FormWindow
    {
        public ReportWindow(MainWindow owner, LaunchDiagnosis result, string report)
            : base(owner, result.Title, result.Suggestion + " 以下为脱敏后的本次日志与可用崩溃报告，分享前请检查内容。", 760)
        {
            Body.Children.Add(new TextBox
            {
                IsReadOnly = true, Text = report, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12,
                Height = 370, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            Actions.Children.Add(Button("导出脱敏报告", owner.ExportDiagnosis, true));
            Actions.Children.Add(Button("关闭", (_, _) => Close()));
            KeepActionsVisible();
        }
    }

    private async void ExportDiagnosis(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出脱敏诊断报告", Filter = "诊断报告|*.txt", DefaultExt = ".txt",
            FileName = $"岛屿诊断-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        try
        {
            if (dialog.ShowDialog(this) != true) return;
            await File.WriteAllTextAsync(dialog.FileName, reportText);
            ShowSettingsFeedback("诊断报告已导出，分享前请检查第三方模组的输出。");
        }
        catch (Exception ex) { Report(ex); }
    }
}
