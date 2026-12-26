using System.Windows.Media;
using System.Windows.Media.Imaging;
using Island.Core;

namespace Island.App;

internal sealed record ModListRow(ModFile File, string Title, string VersionLabel, string Details, ImageSource? Icon)
{
    public string[] Ids { get; init; } = [];
    public string SearchNames { get; init; } = "";
    public string? Duplicate { get; init; }
    public string Issue => Duplicate != null ? "重复 ID " + Duplicate : Updated != default && Ids.Length == 0 ? "未识别模组信息" : "";
    public string Summary => Issue.Length > 0 ? Issue + " · " + Details : Details;
    public DateTime Installed { get; init; }
    public DateTime Updated { get; init; }

    private static readonly Dictionary<string, ModListRow> Cache = new(StringComparer.OrdinalIgnoreCase);
    public static ModListRow Cached(ModFile file)
    {
        try
        {
            var info = new FileInfo(file.Path);
            if (!info.Exists) return Fallback(file);
            var created = info.CreationTimeUtc;
            var updated = info.LastWriteTimeUtc;
            var key = file.Path;
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var hit) && hit.File.Bytes == file.Bytes &&
                    hit.Installed == created && hit.Updated == updated)
                    return hit with { File = file };
            }
            var row = Read(file) with { Installed = created, Updated = updated };
            lock (Cache)
            {
                if (Cache.Count >= 2048) Cache.Remove(Cache.Keys.First());
                Cache[key] = row;
            }
            return row;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Fallback(file); }
    }

    public static void RememberRename(ModFile before, ModFile after)
    {
        lock (Cache)
        {
            if (Cache.Remove(before.Path, out var row)) Cache[after.Path] = row with { File = after };
        }
    }

    public static ModListRow Read(ModFile file)
    {
        var entries = ModMetadataReader.Read(file.Path, includeIcons: true);
        var metadata = entries.FirstOrDefault(mod => mod.Id.Length > 0 || mod.Name.Length > 0);
        var title = Clean(metadata?.Name);
        var version = Clean(metadata?.Version);
        var description = Clean(metadata?.Description);
        return new(file, title.Length > 0 ? title : Path.GetFileNameWithoutExtension(file.Name),
            version.Length > 0 && !version.StartsWith('$') ? "  |  " + version : "",
            description.Length > 0 ? file.Name + " · " + description : file.Name, Decode(metadata?.Icon))
        {
            Ids = entries.Select(m => m.Id).Where(id => id.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            SearchNames = string.Join(" ", entries.Select(m => $"{m.Id} {m.Name} {m.LocalName}"))
        };
    }

    public static ModListRow Fallback(ModFile file) => new(file, Path.GetFileNameWithoutExtension(file.Name), "", file.Name, null);

    private static string Clean(string? value) => value is null ? "" :
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static ImageSource? Decode(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
