using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;

namespace Island.App;

// The kernel objects exist until the last handle closes, even if the first window exits first.
internal sealed class LauncherSession : IDisposable
{
    private readonly Mutex presence;
    private readonly string key;
    private Mutex? colorLease;
    public bool IsDuplicate { get; }

    public LauncherSession(string directory, bool checkPreviousBuild)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant();
        key = @"Local\Island.Launcher." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        presence = new Mutex(false, key, out var first);
        IsDuplicate = !first || (checkPreviousBuild && PreviousBuildIsOpen());
    }

    private static bool PreviousBuildIsOpen()
    {
        using var current = Process.GetCurrentProcess();
        var found = false;
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                try
                {
                    if (process.Id != current.Id && process.SessionId == current.SessionId
                        && process.MainWindowTitle == "岛屿启动器 · Island Launcher"
                        && !string.Equals(process.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                        found = true;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return found;
    }

    public string ReserveColor(string saved)
    {
        if (colorLease is not null) throw new InvalidOperationException("副本颜色已选定。");
        var original = (Color)ColorConverter.ConvertFromString(saved);
        foreach (var candidate in Candidates())
        {
            var color = (Color)ColorConverter.ConvertFromString(candidate);
            if (Math.Abs(color.R - original.R) + Math.Abs(color.G - original.G) + Math.Abs(color.B - original.B) < 170) continue;
            var lease = new Mutex(false, key + "." + candidate, out var available);
            if (available)
            {
                colorLease = lease;
                return candidate;
            }
            lease.Dispose();
        }
        throw new InvalidOperationException("无法选择副本颜色。");
    }

    private static IEnumerable<string> Candidates()
    {
        foreach (var color in new[] { "#2563EB", "#9333EA", "#009688", "#F97316", "#DB2777", "#4D8D20" })
            yield return color;
        while (true) yield return $"#{Random.Shared.Next(0x1000000):X6}";
    }

    public void Dispose()
    {
        colorLease?.Dispose();
        presence.Dispose();
    }
}
