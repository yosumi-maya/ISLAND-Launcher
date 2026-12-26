using System.Text.Json;
using System.Text.RegularExpressions;
using BlockDock.Core;

namespace Island.Core;

public static class ServerHistory
{
    public static bool TryParse(string? address, out string host, out int port)
    {
        host = ""; port = 25565;
        if (string.IsNullOrWhiteSpace(address) || address.Length > 270) return false;
        var match = Regex.Match(address, @"\A(?<host>\[[0-9a-fA-F:]+\]|[\p{L}\p{N}][\p{L}\p{N}.-]*)(?::(?<port>[0-9]{1,5}))?\z");
        if (!match.Success) return false;
        host = match.Groups["host"].Value.Trim('[', ']');
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown) return false;
        return !match.Groups["port"].Success || int.TryParse(match.Groups["port"].Value, out port) && port is > 0 and <= 65535;
    }

    public static string? Read(string runtime, DateTime startedUtc)
    {
        try
        {
            var path = SafePaths.Under(runtime, "quickPlay/island.json");
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) < startedUtc) return null;
            using var file = File.OpenRead(path);
            if (file.Length > 1024 * 1024) return null;
            using var json = JsonDocument.Parse(file);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return null;
            string? last = null;
            foreach (var item in json.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var world = item.TryGetProperty("world", out var nested) ? nested : item;
                if (world.ValueKind != JsonValueKind.Object || !world.TryGetProperty("type", out var type)
                    || type.ValueKind != JsonValueKind.String || type.GetString() != "multiplayer"
                    || !world.TryGetProperty("identifier", out var id) || id.ValueKind != JsonValueKind.String) continue;
                if (TryParse(id.GetString(), out _, out _)) last = id.GetString();
            }
            return last;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    public static string? FromLog(string line)
    {
        if (line.Length > 800 || !line.Contains("Connecting to ", StringComparison.Ordinal) || line.Contains("[CHAT]", StringComparison.Ordinal)) return null;
        var match = Regex.Match(line, @"(?:^|\]:?\s+)Connecting to ([^,\s]+), (\d{1,5})\s*$");
        if (!match.Success) return null;
        var host = match.Groups[1].Value;
        var address = (host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host) + ":" + match.Groups[2].Value;
        return TryParse(address, out _, out _) ? address : null;
    }
}
