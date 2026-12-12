using System.IO.Compression;
using System.Text.Json.Nodes;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Paths;
using SEM.Logging;
using SEM.Storage;
using SEM.Tests;

namespace SEM.UnitTests;

/// <summary>Nastavljiv čas za teste rotacije.</summary>
internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public class FileLoggerTests
{
    [Fact]
    public void Line_has_all_fields_in_documented_order()
    {
        using var t = new TestFolder();
        var log = new FileLogger(t.Combine("Logs"), "DOM\\ziga", "0.1.0");
        log.Write(new LogEntry(DateTimeOffset.Now, LogLevel.Info, "Projects", "Create", "Ustvarjen | projekt")
        { Project = "30_0001", Document = "30_0001-01", Result = "OK", DurationMs = 42 });

        var line = File.ReadAllLines(log.CurrentFile).Single();
        var f = line.Split(" | ");
        Assert.Equal(12, f.Length); // 11 polj; sporočilo je zadnje in sme vsebovati '|' (tu razdeljeno na 2 dela)
        Assert.Equal(new[] { "INFO", "0.1.0", "Projects", "Create", "DOM\\ziga", "30_0001", "30_0001-01", "OK", "42" }, f[1..10]);
        Assert.Equal("Ustvarjen | projekt", string.Join(" | ", f[10..]));
    }

    [Fact]
    public void Operation_scope_without_complete_is_logged_as_error()
    {
        using var t = new TestFolder();
        var log = new FileLogger(t.Combine("Logs"), "u", "0.1.0");
        using (log.BeginOperation("Storage", "Copy")) { }
        using (var op = log.BeginOperation("Storage", "Copy")) op.Complete("ok");

        var lines = File.ReadAllLines(log.CurrentFile);
        Assert.Contains("| INCOMPLETE |", lines[0]);
        Assert.Contains("| OK |", lines[1]);
    }

    [Fact]
    public void Exception_is_written_on_following_lines()
    {
        using var t = new TestFolder();
        var log = new FileLogger(t.Combine("Logs"), "u", "0.1.0");
        log.Error("App", "Test", "Napaka", new InvalidOperationException("notranja"));
        var text = File.ReadAllText(log.CurrentFile);
        Assert.Contains("InvalidOperationException: notranja", text);
    }

    [Fact]
    public void Housekeep_archives_old_files_and_keeps_recent()
    {
        using var t = new TestFolder();
        var time = new FixedTime(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        var log = new FileLogger(t.Combine("Logs"), "u", "0.1.0", time: time);
        File.WriteAllText(log.FileFor(new DateOnly(2026, 10, 1)), "star");
        File.WriteAllText(log.FileFor(new DateOnly(2026, 12, 1)), "nov");
        File.WriteAllText(Path.Combine(log.LogsDirectory, "SEM_neveljavno.log"), "ne dotikaj se");

        var archived = log.Housekeep(30);

        Assert.Equal(new[] { "SEM_2026-10-01.log" }, archived);
        Assert.False(File.Exists(log.FileFor(new DateOnly(2026, 10, 1))));
        Assert.True(File.Exists(log.FileFor(new DateOnly(2026, 12, 1))));
        Assert.True(File.Exists(Path.Combine(log.LogsDirectory, "SEM_neveljavno.log")));
        using var zip = ZipFile.OpenRead(Path.Combine(log.ArchiveDirectory, "SEM_2026-10.zip"));
        Assert.NotNull(zip.GetEntry("SEM_2026-10-01.log"));
    }

    [Fact]
    public void ReadTail_returns_last_lines()
    {
        using var t = new TestFolder();
        var log = new FileLogger(t.Combine("Logs"), "u", "0.1.0");
        for (var i = 0; i < 10; i++) log.Info("App", "N", i.ToString());
        var tail = log.ReadTail(3);
        Assert.Equal(3, tail.Count);
        Assert.EndsWith("| 9", tail[^1]);
    }
}

public class StorageTests
{
    private static string DefaultConfig => Path.Combine(AppContext.BaseDirectory, "config", "default.json");

    [Fact]
    public async Task Sha256_matches_known_value()
    {
        using var t = new TestFolder();
        var f = t.CreateFile("abc", "a.txt");
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", await new LocalFileStorage().ComputeSha256Async(f));
    }

    [Fact]
    public void Change_storage_root_validates_and_backs_up()
    {
        using var t = new TestFolder();
        t.CreateSvaroxStructure();
        var loc = new SemLocations(t.Combine("local"));
        var store = new ConfigurationStore(loc);
        var service = new StorageRootService(store, new LocalFileStorage());
        var cfg = new ConfigurationLoader(DefaultConfig, loc).Load();

        var missing = service.Change(t.Combine("ne obstaja"), cfg);
        Assert.Equal("STORAGE_ROOT_NOT_FOUND", missing.Error!.Code);
        Assert.False(File.Exists(loc.MachineConfigFile)); // neuspeh ne zapiše ničesar

        var relative = service.Change("relativna\\pot", cfg);
        Assert.Equal("STORAGE_ROOT_RELATIVE", relative.Error!.Code);

        var ok = service.Change(t.Path, cfg);
        Assert.True(ok.IsSuccess, ok.ToString());
        Assert.Empty(ok.Value!.Warnings);
        Assert.Null(ok.Value.MachineConfigBackup);

        var empty = t.CreateDir("..", "Prazna mapa");
        var second = service.Change(empty, new ConfigurationLoader(DefaultConfig, loc).Load());
        Assert.True(second.IsSuccess);
        Assert.NotNull(second.Value!.MachineConfigBackup);                 // varnostna kopija pred prepisom
        Assert.Contains(second.Value.Warnings, w => w.StartsWith("ProjectsRoot")); // opozorilo, ne napaka
        Assert.Empty(Directory.GetFileSystemEntries(empty));                // nič ustvarjeno
    }

    [Fact]
    public async Task Relink_after_move_finds_files_and_reports_missing_and_changed()
    {
        using var t = new TestFolder();
        var oldRoot = t.CreateDir("star");
        var newRoot = t.CreateDir("nov");
        var file = Path.Combine(oldRoot, "02_Knjižnica", "01_Master_modeli", "30", "000001.ipt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "model");
        var storage = new LocalFileStorage();
        var keys = new Dictionary<string, string?> { ["StorageRoot"] = oldRoot, ["LibraryRoot"] = "02_Knjižnica", ["MasterModelsRoot"] = "{LibraryRoot}\\01_Master_modeli" };
        var rel = new PathResolver(keys).Relativize(file)!.Value;
        var registered = new List<RegisteredFile>
        {
            new(rel.RootKey, rel.RelativePath, await storage.ComputeSha256Async(file)),
            new("MasterModelsRoot", "30/000002.ipt", null),
            new("NeznanRoot", "x.ipt", null),
        };

        // Premik celotne strukture na novo lokacijo (kot bi to naredil uporabnik).
        Directory.Delete(newRoot);
        Directory.Move(oldRoot, newRoot);
        keys["StorageRoot"] = newRoot;
        var report = await new RelinkChecker(storage, new PathResolver(keys)).CheckAsync(registered, verifyChecksums: true);

        Assert.Equal(3, report.Checked);
        Assert.Equal(new[] { RelinkIssueKind.Missing, RelinkIssueKind.UnresolvableRoot }, report.Issues.Select(i => i.Kind));

        File.AppendAllText(Path.Combine(newRoot, "02_Knjižnica", "01_Master_modeli", "30", "000001.ipt"), "spremenjen");
        var changed = await new RelinkChecker(storage, new PathResolver(keys)).CheckAsync(registered.Take(1), verifyChecksums: true);
        Assert.Equal(RelinkIssueKind.ChecksumMismatch, changed.Issues.Single().Kind);
    }
}
