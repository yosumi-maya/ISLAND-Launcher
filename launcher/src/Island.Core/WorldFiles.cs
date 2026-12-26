using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BlockDock.Core;

namespace Island.Core;

public sealed record WorldPlayTime(TimeSpan Duration, string Source)
{
    public string Label => Duration.TotalHours >= 1 ? $"{(long)Duration.TotalHours} 小时 {Duration.Minutes} 分钟"
        : Duration.TotalMinutes >= 1 ? $"{Duration.Minutes} 分钟" : $"{Duration.Seconds} 秒";
}

public static class WorldFiles
{
    private static string WorldPath(string runtime, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || Path.GetFileName(folder) != folder)
            throw new InvalidDataException("存档目录名称无效。");
        return SafePaths.Under(runtime, "saves/" + folder);
    }

    public static WorldPlayTime? PlayTime(string runtime, string folder, string? player, CancellationToken token = default)
    {
        var world = WorldPath(runtime, folder);
        var ticks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in new[] { "players/stats", "stats" })
        {
            try
            {
                var stats = SafePaths.Under(world, relative);
                if (!Directory.Exists(stats)) continue;
                foreach (var file in Directory.EnumerateFiles(stats, "*.json"))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var path = SafePaths.Under(stats, Path.GetFileName(file));
                        using var stream = File.OpenRead(path);
                        if (stream.Length > 8 * 1024 * 1024) continue;
                        using var json = JsonDocument.Parse(stream);
                        var data = json.RootElement;
                        if (data.ValueKind != JsonValueKind.Object) continue;
                        if (data.TryGetProperty("stats", out var types) && types.ValueKind == JsonValueKind.Object &&
                            types.TryGetProperty("minecraft:custom", out var custom) && custom.ValueKind == JsonValueKind.Object) data = custom;
                        if (!(data.TryGetProperty("minecraft:play_time", out var value) ||
                              data.TryGetProperty("minecraft:play_one_minute", out value) ||
                              data.TryGetProperty("stat.playOneMinute", out value)) ||
                            value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var count) || count < 0 || count > int.MaxValue) continue;
                        var key = Path.GetFileNameWithoutExtension(path).Replace("-", "");
                        if (player?.Replace("-", "").Equals(key, StringComparison.OrdinalIgnoreCase) == true)
                            return new(TimeSpan.FromSeconds(count / 20d), "当前玩家");
                        ticks.TryAdd(key, count);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        return ticks.Count == 0 ? null : new(TimeSpan.FromSeconds(ticks.Values.Sum() / 20d),
            ticks.Count == 1 ? "存档内单人统计" : $"存档内 {ticks.Count} 位玩家合计");
    }

    public static async Task BackupAsync(string runtime, IEnumerable<string> folders, string output,
        IProgress<string>? progress = null, CancellationToken token = default)
    {
        var selected = folders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.Length == 0) throw new InvalidOperationException("请先选择存档。");
        var saves = SafePaths.Under(runtime, "saves");
        if (Path.GetFullPath(output).StartsWith(saves + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请将备份保存在存档目录之外。");
        await WriteAsync(output, ".zip", async file =>
        {
            using var archive = new ZipArchive(file, ZipArchiveMode.Create, true, Encoding.UTF8);
            foreach (var folder in selected)
            {
                token.ThrowIfCancellationRequested();
                var world = WorldPath(runtime, folder);
                if (!File.Exists(SafePaths.Under(world, "level.dat"))) throw new IOException($"存档已移动或缺少 level.dat（{folder}）。");
                progress?.Report($"正在备份 {folder}");
                var session = SafePaths.Under(world, "session.lock");
                using var guard = File.Exists(session) ? File.Open(session, FileMode.Open, FileAccess.Read, FileShare.None) : null;
                var pending = new Stack<string>();
                pending.Push(world);
                while (pending.TryPop(out var directory))
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                    {
                        token.ThrowIfCancellationRequested();
                        var attributes = File.GetAttributes(path);
                        if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException($"存档中存在链接，已停止备份（{path}）。");
                        if (path.Equals(session, StringComparison.OrdinalIgnoreCase)) continue;
                        var name = Path.GetRelativePath(saves, path).Replace('\\', '/');
                        if (attributes.HasFlag(FileAttributes.Directory))
                        {
                            archive.CreateEntry(name + "/");
                            pending.Push(path);
                            continue;
                        }
                        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
                        var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
                        var modified = File.GetLastWriteTime(path);
                        if (modified.Year is >= 1980 and <= 2107) entry.LastWriteTime = modified;
                        using var target = entry.Open();
                        await source.CopyToAsync(target, token).ConfigureAwait(false);
                    }
                }
            }
        }, token).ConfigureAwait(false);
    }

    public static async Task<int> ExportKeysAsync(string runtime, string output, CancellationToken token = default)
    {
        var source = SafePaths.Under(runtime, "options.txt");
        if (!File.Exists(source)) throw new InvalidOperationException("未找到 options.txt，请先进入游戏并保存按键设置。");
        if (Path.GetFullPath(output).Equals(source, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("请选择其他文件，不能覆盖原始 options.txt。");
        if (new FileInfo(source).Length > 8 * 1024 * 1024) throw new InvalidDataException("options.txt 过大，请检查配置。");
        var keys = (await File.ReadAllLinesAsync(source, token).ConfigureAwait(false))
            .Where(line => line.StartsWith("key_", StringComparison.Ordinal) && line.IndexOf(':') > 4).ToArray();
        if (keys.Length == 0) throw new InvalidOperationException("options.txt 中没有找到键位记录。");
        await WriteAsync(output, ".txt", async stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            foreach (var key in keys) await writer.WriteLineAsync(key.AsMemory(), token).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
        return keys.Length;
    }

    private static async Task WriteAsync(string output, string extension, Func<Stream, Task> write, CancellationToken token)
    {
        var path = Path.GetFullPath(output);
        if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"文件扩展名应为 {extension}。");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await write(file).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
