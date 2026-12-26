using System.IO.Compression;
using Island.Core;

internal static class WorldFilesTests
{
    internal static async Task RunAsync(string root, Action<bool,string> check)
    {
        var runtime = Path.Combine(root, "world-files");
        var first = FolderAndWorldTests.WriteWorld(runtime, "测试", "World", DateTimeOffset.Now);
        FolderAndWorldTests.WriteWorld(runtime, "B", "World", DateTimeOffset.Now);
        var world = WorldHistory.Read(first, "测试");
        check(world.Mode == "创造" && world.VersionName == "1.21.1" && WorldHistory.VersionDiffers(world, "1.20.1"), "NBT mode, version and downgrade warning");
        var dir = Directory.CreateDirectory(Path.Combine(runtime, "saves", "测试", "stats")).FullName;
        File.WriteAllText(Path.Combine(dir, "a-b.json"), """{"stats":{"minecraft:custom":{"minecraft:play_time":72000}}}""");
        File.WriteAllText(Path.Combine(dir, "c.json"), """{"stat.playOneMinute":1200}""");
        File.WriteAllText(Path.Combine(dir, "bad.json"), "{");
        check(WorldFiles.PlayTime(runtime, "测试", "ab")?.Duration.TotalHours == 1 &&
            WorldFiles.PlayTime(runtime, "测试", null)?.Duration.TotalMinutes == 61 &&
            WorldFiles.PlayTime(runtime, "B", "ab") is null, "Player, aggregate and missing duration are distinct");
        var path = Path.Combine(runtime, "worlds.zip");
        await WorldFiles.BackupAsync(runtime, ["测试", "B"], path);
        using (var zip = ZipFile.OpenRead(path))
            check(zip.GetEntry("测试/level.dat")?.Length == new FileInfo(first).Length && zip.GetEntry("B/level.dat") != null
                && zip.GetEntry("测试/stats/a-b.json") != null, "Multi-world backup preserves directory names and nested data");
        var bytes = File.ReadAllBytes(path);
        try { await WorldFiles.BackupAsync(runtime, ["B", "../bad"], path); throw new Exception("Unexpected backup"); }
        catch (InvalidDataException) { }
        try { await WorldFiles.BackupAsync(runtime, ["测试"], path, token: new CancellationToken(true)); throw new Exception("Unexpected backup"); }
        catch (OperationCanceledException) { }
        check(File.ReadAllBytes(path).SequenceEqual(bytes) && !Directory.EnumerateFiles(runtime, "*.tmp").Any(), "Cancellation and path traversal preserve the existing archive");
        using (var locked = File.Create(Path.Combine(runtime, "saves", "B", "session.lock")))
        {
            try { await WorldFiles.BackupAsync(runtime, ["B"], path); throw new Exception("Unexpected live backup"); }
            catch (IOException) { check(bytes.SequenceEqual(File.ReadAllBytes(path)), "Live session lock blocks overwriting an existing ZIP"); }
        }
        try { await WorldFiles.BackupAsync(runtime, ["B"], Path.Combine(runtime, "saves", "B", "loop.zip")); throw new Exception("Recursive ZIP"); }
        catch (InvalidOperationException) { check(true, "Backup refuses an output inside saves"); }
        var keys = Path.Combine(runtime, "keys.txt");
        File.WriteAllText(Path.Combine(runtime,"options.txt"), "version:1\nkey_key.forward:key.keyboard.w\nlastServer:private\nkey_mod:42:SHIFT");
        check(await WorldFiles.ExportKeysAsync(runtime, keys) == 2 &&
            File.ReadAllLines(keys).SequenceEqual(new[] { "key_key.forward:key.keyboard.w", "key_mod:42:SHIFT" }), "Key export keeps modded keybinds without unrelated options");
        var log = "Mod 'Extra' (extra) 1.0 requires version 1.0 or later of fabric-api, which is missing!\n";
        var reports = Directory.CreateDirectory(Path.Combine(runtime, "crash-reports")).FullName;
        var shutdown = Path.Combine(reports, "shutdown.txt");
        File.WriteAllText(shutdown, "Description: Client shutdown from post-main\n\njava.lang.Error: Watchdog (Client shutdown from post-main)\n" +
            " at com.mojang.blaze3d.platform.ClientShutdownWatchdog.lambda$startShutdownWatchdog$0\n" + new string('x', 110000));
        var stamp = File.GetLastWriteTimeUtc(shutdown);
        var session = CrashAnalysis.ReadSession(runtime, "", stamp, "Stopping!");
        check(CrashAnalysis.IsShutdownTimeout(-8, session, runtime, stamp) &&
            CrashAnalysis.IsShutdownTimeout(null, session, runtime, stamp, stamp), "Post-main watchdog is quiet on exit and recovery");
        check(!CrashAnalysis.IsShutdownTimeout(1, session, runtime, stamp) &&
            !CrashAnalysis.IsShutdownTimeout(-8, session, runtime, stamp.AddSeconds(1)) &&
            !CrashAnalysis.IsShutdownTimeout(null, session, runtime, stamp.AddMinutes(-1), stamp.AddSeconds(-1)) &&
            !CrashAnalysis.IsShutdownTimeout(-8, session + "JVM fatal error", runtime, stamp), "Keep unrelated and fatal exit diagnostics");
        File.WriteAllText(Path.Combine(reports, "server.txt"), "Description: Watching Server\njava.lang.Error: Watchdog");
        check(!CrashAnalysis.IsShutdownTimeout(-8, session, runtime, stamp.AddSeconds(-1)), "Never hide another crash in the same session");
        var problem = CrashAnalysis.Analyze(log);
        check(problem.Action == RecoveryAction.Dependency && problem.Dependency == "fabric-api" && problem.Suggestion.Contains("extra"), "Dependency diagnosis includes a mod ID and referring mod");
        check(CrashAnalysis.Analyze("Mod 'A' (first) requires any version of mod 'Cloth Config' (cloth-config), which is missing!").Dependency == "cloth-config",
            "Extract the dependency ID even when the error includes a separate display name");
        check(CrashAnalysis.Analyze("Mod ID: 'cloth_config', Requested by: 'demo', Expected range: 'any', Actual version: '[MISSING]'").Dependency == "cloth_config", "Forge requirements map to dependency search");
        check(CrashAnalysis.Analyze("UnsupportedClassVersionError").Action == RecoveryAction.Java &&
            CrashAnalysis.Analyze("java.lang.OutOfMemoryError: Java heap space").Action == RecoveryAction.Memory &&
            CrashAnalysis.Analyze("DuplicateModsFoundException").Action == RecoveryAction.Mods &&
            CrashAnalysis.Analyze("Unknown issue").Action == RecoveryAction.Logs, "Diagnostics distinguish JVM, memory, duplicate mods and unknown failures");
        var clean = CrashAnalysis.ForExport("user Player123\n--accessToken topSecret\n[CHAT] topSecret\nC:\\Users\\test\\private\nmail@nowhere.test\n10.1.2.3\n" + log, "Player123");
        check(clean.Contains("fabric-api") && !new[] {"topSecret","Player123","private","nowhere.test","10.1.2.3"}.Any(clean.Contains), "Diagnostic redaction removes credentials, local paths, chat, addresses and account names");
        check(ServerHistory.FromLog("[Render thread/INFO]: Connecting to example.test, 25565") == "example.test:25565"
            && ServerHistory.FromLog("[CHAT] Connecting to other.example, 25565") == null
            && !ServerHistory.TryParse("invalid:123 --foo", out _, out _), "Recognize server connections but ignore chat and malformed addresses");
        var quick = Directory.CreateDirectory(Path.Combine(runtime, "quickPlay")).FullName;
        File.WriteAllText(Path.Combine(quick,"island.json"), """[{"world":{"type":"multiplayer","identifier":"example.test:25565"}}]""");
        check(ServerHistory.Read(runtime, DateTime.UtcNow.AddSeconds(-30)) == "example.test:25565"
            && ServerHistory.Read(runtime, DateTime.UtcNow.AddMinutes(1)) == null, "Recent server only uses this launch's Quick Play file");
    }
}
