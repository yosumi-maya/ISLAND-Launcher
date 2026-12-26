using System.Text;
using System.Text.RegularExpressions;
using BlockDock.Core;

namespace Island.Core;

public enum RecoveryAction { Logs, Mods, Dependency, Java, Memory }
public sealed record LaunchDiagnosis(string Title, string Suggestion, RecoveryAction Action, string? Dependency = null);

public static class CrashAnalysis
{
    private const int Limit = 96 * 1024;
    public static bool IsShutdownTimeout(int? exit, string session, string runtime, DateTime start, DateTime? end = null)
    {
        // Only the post-main watchdog runs after the client has already finished.
        if (exit is not (null or -8) || NativeFailure(session) ||
            session.Contains("JVM fatal error") || session.Contains("A fatal error has been detected") ||
            session.Contains("java.lang.OutOfMemoryError") || session.Contains("Encountered an unexpected exception"))
            return false;
        try
        {
            var dir = SafePaths.Under(runtime, "crash-reports");
            if (!Directory.Exists(dir)) return false;
            var found = false;
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*.txt"))
            {
                if (file.LastWriteTimeUtc < start || file.LastWriteTimeUtc > end) continue;
                // Large thread dumps can push the actual exception out of ReadTail.
                using var reader = File.OpenText(SafePaths.Under(dir, file.Name));
                var buffer = new char[2048];
                var header = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
                if (!header.Contains("Description: Client shutdown from post-main") ||
                    !header.Contains("java.lang.Error: Watchdog (Client shutdown from post-main)") ||
                    !header.Contains("ClientShutdownWatchdog.")) return false;
                found = true;
            }
            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    public static bool NativeFailure(string text) =>
        text.Contains("Native memory allocation", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("insufficient memory for the Java Runtime", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("os::commit_memory", StringComparison.OrdinalIgnoreCase) && text.Contains("failed", StringComparison.OrdinalIgnoreCase);
    private static readonly Regex MissingDependency = new(
        @"requires\b.{0,320}?\bof\s+(?:mod\s+)?(?:['""][^'""]{1,120}['""]\s+\()?" +
        @"['""]?(?<id>[\w.-]+)['""]?\)?,?\s+which is missing" +
        @"|requires\s+['""]?(?<id>[\w.-]+)['""]?.{0,240}?(?:not installed|is missing)" +
        @"|mod id:\s*'(?<id>[\w.-]+)'.*?actual version:\s*'\[missing\]'" +
        @"|install\s+(?<id>[\w.-]+),\s*(?:version|any version)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public static LaunchDiagnosis Analyze(string log)
    {
        if (NativeFailure(log))
        {
            var free = Regex.Match(log, @"AvailPageFile size (\d+)M");
            var detail = free.Success ? $"崩溃时系统可用提交额度仅剩 {free.Groups[1].Value} MB。" : "";
            return new("Java 本机内存分配失败", detail + "请先关闭占用内存较多的程序，检查 Windows 虚拟内存设置，必要时降低实例内存上限。", RecoveryAction.Memory);
        }
        var text = log.Length > Limit ? log[^Limit..] : log;
        bool Has(string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("UnsupportedClassVersionError") || Has("has been compiled by a more recent version") || Has("Unsupported major.minor version"))
            return new("Java 版本过低", "当前 Java 无法加载游戏或模组。请在实例运行设置中切换到兼容的 Java，并检查模组要求。", RecoveryAction.Java);
        if (Has("Could not reserve enough space") || Has("Invalid maximum heap size") || Has("Native memory allocation") || Has("Could not allocate enough memory"))
            return new("无法分配启动内存", "关闭占用内存的应用，降低分配上限，并确认使用的是 64 位 Java。", RecoveryAction.Memory);
        if (Has("OutOfMemoryError") || Has("GC overhead limit exceeded"))
            return new("游戏内存不足", "检查系统可用内存和实例的内存上限。也可先停用高分辨率资源包，再尝试启动。", RecoveryAction.Memory);
        if (Has("DuplicateModsFoundException") || Has("Duplicate mods") || Has("Duplicate mod id") || Has("Found duplicate mods"))
            return new("检测到重复模组", "在模组管理中筛选「异常模组」，核对相同 ID 的文件，只保留一个兼容版本。", RecoveryAction.Mods);
        var missing = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Length > 2048 ? raw[..2048] : raw;
            if (!line.Contains("install ", StringComparison.OrdinalIgnoreCase) && !line.Contains("requires", StringComparison.OrdinalIgnoreCase) && !line.Contains("missing", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("not installed", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("[CHAT]", StringComparison.OrdinalIgnoreCase)) continue;
            var match = MissingDependency.Match(line);
            if (!match.Success) continue;
            var id = match.Groups["id"].Value;
            if (id.Length > 100 || id is "a" or "version" or "any" or "mod") continue;
            if (id is "minecraft" or "fabricloader" or "forge" or "neoforge" or "quilt_loader")
                return new("模组与游戏或加载器版本不符", $"检查日志中对 {id} 的版本要求，替换不兼容的模组。", RecoveryAction.Mods);
            if (id == "java") return new("模组要求其他 Java 版本", "检查模组要求，并为当前实例选择相符的 Java。", RecoveryAction.Java);
            if (!missing.TryGetValue(id, out var mods)) missing[id] = mods = new(StringComparer.OrdinalIgnoreCase);
            var source = Regex.Match(line, @"(?i)(?:\(([\w.-]+)\).{0,80}requires|mod\s+['""]?([\w.-]+)['""]?\s+requires|requested by:\s*'([\w.-]+)')");
            if (source.Success) mods.Add(source.Groups.Cast<Group>().Skip(1).First(group => group.Success).Value);
        }
        if (missing.Count > 0)
        {
            var first = missing.First();
            var more = missing.Count > 1 ? $" 等 {missing.Count} 个前置" : "";
            var dependents = first.Value.Count > 0 ? $"依赖它的模组有 {string.Join("、", first.Value.Take(4))}。 " : "";
            return new($"缺少 {first.Key}{more}", dependents + "请核对版本，在下载中心确认安装前置后再启动。", RecoveryAction.Dependency, first.Key);
        }
        if (Has("incompatible mods") || Has("ModResolutionException") || Has("Missing or unsupported mandatory dependencies") || Has("Incompatible mod set"))
            return new("模组依赖或版本不匹配", "在下方日志中查找 requires，检查前置模组、游戏版本与加载器。", RecoveryAction.Mods);
        if (Has("MixinApplyError") || Has("InvalidMixinException") || Has("MixinTransformerError") || Has("Mixin apply failed"))
        {
            var match = Regex.Match(text, @"(?i)from mod ([\w.-]{1,80})");
            var suspect = match.Success ? $"日志提到了 {match.Groups[1].Value}，请先核对其版本。" : "";
            return new("模组注入失败", suspect + "可尝试停用最近添加或更新的模组，逐个排查。", RecoveryAction.Mods);
        }
        if (Has("GLFW error 65542") || Has("does not support OpenGL") || Has("Failed to create window"))
            return new("图形环境初始化失败", "请检查显卡驱动和 OpenGL 支持，或在实例运行设置中尝试高性能显卡。", RecoveryAction.Java);
        if (Has("Unrecognized VM option") || Has("Unrecognized option:") || Has("Could not create the Java Virtual Machine"))
            return new("Java 启动参数异常", "检查额外 JVM 参数、垃圾回收器与当前 Java 版本是否匹配。", RecoveryAction.Java);
        return new("暂时无法确定退出原因", "请查看本次日志和崩溃报告。可以导出脱敏摘要，保留原始日志以便进一步排查。", RecoveryAction.Logs);
    }

    internal static string ReadTail(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var count = (int)Math.Min(file.Length, Limit);
        if (file.Length > count) file.Seek(-count, SeekOrigin.End);
        using var reader = new StreamReader(file);
        var block = new char[count];
        return new string(block, 0, reader.ReadBlock(block, 0, count));
    }

    public static string ReadSession(string runtime, string logPath, DateTime start, string fallback, int? pid = null, DateTime? end = null)
    {
        string log;
        try { log = File.Exists(logPath) ? ReadTail(logPath) : fallback; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log = fallback; }
        if (pid is null && int.TryParse(Regex.Match(log, @"hs_err_pid(\d+)\.log").Groups[1].Value, out var parsed)) pid = parsed;
        if (pid is > 0)
        {
            try
            {
                var path = SafePaths.Under(runtime, $"hs_err_pid{pid}.log");
                var modified = File.GetLastWriteTimeUtc(path);
                if (File.Exists(path) && modified >= start && (end is null || modified <= end))
                {
                    // Never copy the JVM command line or environment from a fatal error dump.
                    using var input = File.OpenText(path);
                    var header = new char[2048];
                    var prefix = new string(header, 0, input.ReadBlock(header, 0, header.Length));
                    if (NativeFailure(prefix)) log += "\nNative memory allocation failed";
                    else if (prefix.Contains("A fatal error has been detected")) log += "\nJVM fatal error";
                    foreach (Match match in Regex.Matches(ReadTail(path), @"(?m)^(?:Memory: .*physical \d+M \(\d+M free\)|TotalPageFile size \d+M \(AvailPageFile size \d+M\))"))
                        log += "\n" + match.Value;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        if (NativeFailure(log)) return log;
        try
        {
            var dir = SafePaths.Under(runtime, "crash-reports");
            if (!Directory.Exists(dir)) return log;
            var report = new DirectoryInfo(dir).EnumerateFiles("*.txt").Where(file => file.LastWriteTimeUtc >= start && (end is null || file.LastWriteTimeUtc <= end))
                .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault();
            return report is null ? log : log + "\n\nMinecraft crash report\n" + ReadTail(SafePaths.Under(dir, report.Name));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return log; }
    }

    public static string ForExport(string text, params string?[] privateValues)
    {
        var safe = new StringBuilder();
        var values = privateValues.OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Length > 2048 ? raw[..2048] : raw;
            if (Regex.IsMatch(line, @"(?i)\[chat\]|token|password|authorization|bearer |sessionid|api[-_ ]?key|--username|setting user:|connecting to|server address|jvm flags|command line|launch arguments|clientid|cookie|xuid|user properties"))
                continue;
            foreach (var value in values)
                line = line.Replace(value, "[已隐藏]", StringComparison.OrdinalIgnoreCase);
            line = Regex.Replace(line, @"(?i)https?://\S+|[\w.+-]{1,128}@[\w.-]+|\b[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}\b|(?:\b\d{1,3}\.){3}\d{1,3}(:\d+)?|[A-Z]:[\\/].*", "[已隐藏]");
            safe.AppendLine(line.TrimEnd());
        }
        return safe.ToString();
    }
}
