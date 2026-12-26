using System.Reflection;
using System.Security.Cryptography;

namespace Island.App;

public sealed record AppearancePreset(string Name, string Color);

public static class AppearancePresets
{
    public static IReadOnlyList<AppearancePreset> All { get; } = Array.AsReadOnly<AppearancePreset>([
        new("纯红", "#F44336"), new("纯蓝", "#2563EB"), new("纯粉", "#EC4899"), new("纯紫", "#9333EA"), new("鲜橙", "#F97316"),
        new("明黄", "#EAB308"), new("草绿", "#22C55E"), new("青蓝", "#06B6D4"), new("樱花粉", "#F3A5C2"), new("曜石黑", "#262626")
    ]);
    private static readonly Lazy<byte[]> GlassBackground = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Island.App.PrismaticGlass.png")
            ?? throw new InvalidOperationException("内置玻璃背景无法读取。");
        using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray();
    });
    public static string GlassBackgroundName => "builtin-glass-" + Convert.ToHexString(SHA256.HashData(GlassBackground.Value)).ToLowerInvariant() + ".png";
}
