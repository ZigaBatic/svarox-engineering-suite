using Dapper;
using Microsoft.Data.Sqlite;

namespace SEM.Database;

/// <summary>Stanje baze, kot ga vidi drug proces (npr. Add-In v Inventorju).</summary>
public sealed record DatabaseProbeResult(
    string DatabaseFile,
    bool Exists,
    string? SqliteVersion,
    string? JournalMode,
    int SchemaVersion,
    int ExpectedSchemaVersion,
    int? ProjectCount,
    string? Error)
{
    public bool Ok => Exists && Error is null && SchemaVersion == ExpectedSchemaVersion;
}

/// <summary>
/// Preverjanje baze samo za branje: ne ustvari datoteke, ne izvaja migracij, ničesar ne zapiše.
/// Migracije izvaja samo Engineering Manager ob zagonu (D30: Add-In ne spreminja podatkov sam).
/// </summary>
public static class DatabaseProbe
{
    public static DatabaseProbeResult Probe(string databaseFile, IMigrationSource? source = null)
    {
        var file = Path.GetFullPath(databaseFile);
        var expected = (source ?? new EmbeddedMigrationSource()).Load().Select(m => m.Version).DefaultIfEmpty(0).Max();
        if (!File.Exists(file))
            return new DatabaseProbeResult(file, false, null, null, 0, expected, null,
                "Baza ne obstaja – najprej zaženi Engineering Manager.");

        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            conn.Execute("PRAGMA busy_timeout = 5000;");
            var sqlite = conn.ExecuteScalar<string>("SELECT sqlite_version()");
            var journal = conn.ExecuteScalar<string>("PRAGMA journal_mode");
            var hasTable = conn.ExecuteScalar<long>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'SchemaMigrations'") > 0;
            var schema = hasTable ? conn.ExecuteScalar<int?>("SELECT MAX(Version) FROM SchemaMigrations") ?? 0 : 0;
            int? projects = schema > 0 ? conn.ExecuteScalar<int>("SELECT COUNT(*) FROM Projects") : null;

            string? error = schema < expected
                ? $"Shema baze v{schema:0000} je starejša od v{expected:0000} – zaženi Engineering Manager (migracija)."
                : schema > expected
                    ? $"Shema baze v{schema:0000} je novejša od Add-Ina (v{expected:0000}) – posodobi Add-In."
                    : null;
            return new DatabaseProbeResult(file, true, sqlite, journal, schema, expected, projects, error);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            return new DatabaseProbeResult(file, true, null, null, 0, expected, null, ex.Message);
        }
    }
}
