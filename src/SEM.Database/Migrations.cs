using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using SEM.Logging;

namespace SEM.Database;

public sealed record Migration(int Version, string Name, string Sql)
{
    /// <summary>SHA-256 besedila (konci vrstic poenoteni, da git ne spremeni kontrolne vsote).</summary>
    public string Checksum => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(Sql.Replace("\r\n", "\n"))));
}

public interface IMigrationSource
{
    IReadOnlyList<Migration> Load();
}

/// <summary>Migracije, vgrajene v SEM.Database.dll (migrations/sqlite/NNNN_ime.sql).</summary>
public sealed partial class EmbeddedMigrationSource(Assembly? assembly = null, string prefix = "migrations/sqlite/") : IMigrationSource
{
    [GeneratedRegex(@"^(\d{4})_([A-Za-z0-9_]+)\.sql$")]
    private static partial Regex FileNameRegex();

    public IReadOnlyList<Migration> Load()
    {
        var asm = assembly ?? typeof(EmbeddedMigrationSource).Assembly;
        var list = new List<Migration>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var m = FileNameRegex().Match(name[prefix.Length..]);
            if (!m.Success) continue;
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            list.Add(new Migration(int.Parse(m.Groups[1].Value), m.Groups[2].Value, reader.ReadToEnd()));
        }
        return Validate(list);
    }

    internal static IReadOnlyList<Migration> Validate(List<Migration> list)
    {
        list.Sort((a, b) => a.Version.CompareTo(b.Version));
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Version != i + 1)
                throw new MigrationException($"Migracije morajo biti zaporedne od 0001 (manjka ali podvojena {i + 1:0000}).");
        }
        return list;
    }
}

public sealed class MigrationException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record MigrationReport(int VersionBefore, int VersionAfter, IReadOnlyList<Migration> Applied, string? BackupFile);

/// <summary>
/// Izvede manjkajoče migracije. Pravila:
/// - vsaka migracija v svoji transakciji; ob napaki rollback in prekinitev;
/// - pred migracijo obstoječe baze varnostna kopija (VACUUM INTO);
/// - že izvedena migracija, ki se je spremenila (kontrolna vsota), je napaka – baza se ne spreminja;
/// - baza, novejša od programa, je napaka (starejši program je ne sme pisati).
/// </summary>
public sealed class MigrationRunner(SqliteDatabaseProvider database, IMigrationSource source, string backupDirectory,
    ISemLogger? logger = null, TimeProvider? time = null)
{
    private readonly ISemLogger _log = logger ?? NullLogger.Instance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private const string CreateTable = """
        CREATE TABLE IF NOT EXISTS SchemaMigrations (
            Version     INTEGER PRIMARY KEY,
            Name        TEXT NOT NULL,
            AppliedAt   TEXT NOT NULL,
            Checksum    TEXT NOT NULL,
            AppVersion  TEXT NOT NULL
        );
        """;

    private sealed record AppliedRow(long Version, string Name, string Checksum);

    public int CurrentVersion()
    {
        using var conn = database.OpenConnection();
        conn.Execute(CreateTable);
        return conn.ExecuteScalar<int?>("SELECT MAX(Version) FROM SchemaMigrations") ?? 0;
    }

    public MigrationReport Migrate(string appVersion)
    {
        var migrations = source.Load();
        List<AppliedRow> applied;
        using (var conn = database.OpenConnection())
        {
            conn.Execute(CreateTable);
            applied = conn.Query<AppliedRow>("SELECT Version, Name, Checksum FROM SchemaMigrations ORDER BY Version").ToList();
        }

        var byVersion = migrations.ToDictionary(m => m.Version);
        foreach (var row in applied)
        {
            if (!byVersion.TryGetValue((int)row.Version, out var m))
                throw new MigrationException($"Baza ima migracijo {row.Version:0000} ({row.Name}), ki je ta verzija programa ne pozna – baza je novejša od programa.");
            if (!string.Equals(m.Checksum, row.Checksum, StringComparison.OrdinalIgnoreCase))
                throw new MigrationException($"Migracija {row.Version:0000} ({row.Name}) se razlikuje od izvedene (kontrolna vsota). Baza ni bila spremenjena.");
        }

        var before = applied.Count == 0 ? 0 : (int)applied[^1].Version;
        var pending = migrations.Where(m => m.Version > before).ToList();
        if (pending.Count == 0)
            return new MigrationReport(before, before, [], null);

        string? backup = null;
        if (before > 0)
        {
            var stamp = _time.GetLocalNow().ToString("yyyyMMdd_HHmmss");
            backup = Path.Combine(backupDirectory, $"sem_v{before:0000}_pred_{pending[0].Version:0000}_{stamp}.db");
            database.BackupTo(backup);
            _log.Info("Database", "Backup", $"Varnostna kopija pred migracijo: {backup}");
        }

        var done = new List<Migration>();
        using (var conn = database.OpenConnection())
        {
            foreach (var m in pending)
            {
                using var tx = conn.BeginTransaction();
                try
                {
                    conn.Execute(m.Sql, transaction: tx);
                    conn.Execute(
                        "INSERT INTO SchemaMigrations (Version, Name, AppliedAt, Checksum, AppVersion) VALUES (@Version, @Name, @AppliedAt, @Checksum, @AppVersion)",
                        new { m.Version, m.Name, AppliedAt = SqliteDatabaseProvider.UtcNow(_time), m.Checksum, AppVersion = appVersion },
                        tx);
                    tx.Commit();
                    done.Add(m);
                    _log.Info("Database", "Migrate", $"Migracija {m.Version:0000}_{m.Name} izvedena.");
                }
                catch (Exception ex)
                {
                    tx.Rollback();
                    _log.Error("Database", "Migrate", $"Migracija {m.Version:0000}_{m.Name} ni uspela – razveljavljena.", ex);
                    throw new MigrationException($"Migracija {m.Version:0000}_{m.Name} ni uspela: {ex.Message}" +
                        (backup is null ? "" : $" Varnostna kopija: {backup}"), ex);
                }
            }
        }
        return new MigrationReport(before, done[^1].Version, done, backup);
    }
}
