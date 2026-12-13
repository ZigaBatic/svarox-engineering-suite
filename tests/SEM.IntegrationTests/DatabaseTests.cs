using Dapper;
using Microsoft.Data.Sqlite;
using SEM.Core;
using SEM.Database;
using SEM.Logging;
using SEM.Tests;

namespace SEM.IntegrationTests;

internal sealed class ListSource(IEnumerable<Migration> migrations) : IMigrationSource
{
    public IReadOnlyList<Migration> Load() => migrations.ToList();
}

public class MigrationTests
{
    private static IReadOnlyList<Migration> Embedded => new EmbeddedMigrationSource().Load();

    private static (SqliteDatabaseProvider Db, string BackupDir) NewDb(TestFolder t)
    {
        var db = new SqliteDatabaseProvider(t.Combine("Database", "sem.db"));
        return (db, t.Combine("Database", "Backup"));
    }

    [Fact]
    public void Embedded_migrations_are_sequential_from_0001()
    {
        var list = Embedded;
        Assert.True(list.Count >= 2);
        Assert.Equal(Enumerable.Range(1, list.Count), list.Select(m => m.Version));
        Assert.Equal("initial", list[0].Name);
    }

    [Fact]
    public void Fresh_database_gets_schema_and_reference_data()
    {
        using var t = new TestFolder();
        var (db, backups) = NewDb(t);
        Assert.Equal("wal", db.EnableWal());

        var report = new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("test");

        Assert.Equal(0, report.VersionBefore);
        Assert.Equal(Embedded.Count, report.VersionAfter);
        Assert.Null(report.BackupFile); // prazna baza – kopija ni potrebna
        using var c = db.OpenConnection();
        Assert.Equal(new[] { "10_5_56x45", "20_7_62x51", "30_12_7x99", "40_20", "50_25x137", "60_30x113", "70_30x173", "80_40x53" },
            c.Query<string>("SELECT FolderName FROM ProjectGroups ORDER BY GroupCode"));
        Assert.Equal(new[] { "CUS:", "DEV:R" }, c.Query<string>("SELECT Code || ':' || NumberPrefix FROM ProjectTypes ORDER BY Code"));
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT NextValue FROM ErpCounters WHERE Scope = 'ERP'"));
        Assert.Equal(1, c.ExecuteScalar<int>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void Second_run_changes_nothing()
    {
        using var t = new TestFolder();
        var (db, backups) = NewDb(t);
        new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("test");

        var again = new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("test");

        Assert.Empty(again.Applied);
        Assert.False(Directory.Exists(backups));
    }

    [Fact]
    public void New_migration_on_existing_database_creates_backup_first()
    {
        using var t = new TestFolder();
        var (db, backups) = NewDb(t);
        new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("test");
        var next = new Migration(Embedded.Count + 1, "test_column", "ALTER TABLE Customers ADD COLUMN Note TEXT;");

        var report = new MigrationRunner(db, new ListSource([.. Embedded, next]), backups).Migrate("test");

        Assert.Single(report.Applied);
        Assert.NotNull(report.BackupFile);
        Assert.True(File.Exists(report.BackupFile));
        // Kopija je cela baza na prejšnji verziji.
        using var copy = new SqliteConnection($"Data Source={report.BackupFile}");
        copy.Open();
        Assert.Equal(Embedded.Count, copy.ExecuteScalar<int>("SELECT MAX(Version) FROM SchemaMigrations"));
    }

    [Fact]
    public void Failed_migration_is_rolled_back_completely()
    {
        using var t = new TestFolder();
        var (db, backups) = NewDb(t);
        new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("test");
        var broken = new Migration(Embedded.Count + 1, "broken",
            "CREATE TABLE Delna (X TEXT); INSERT INTO NeObstaja VALUES (1);");

        var ex = Assert.Throws<MigrationException>(() =>
            new MigrationRunner(db, new ListSource([.. Embedded, broken]), backups).Migrate("test"));

        Assert.Contains("broken", ex.Message);
        using var c = db.OpenConnection();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'Delna'"));
        Assert.Equal(Embedded.Count, c.ExecuteScalar<int>("SELECT MAX(Version) FROM SchemaMigrations"));
    }

    [Fact]
    public void Changed_applied_migration_is_refused_and_database_untouched()
    {
        using var t = new TestFolder();
        var (db, backups) = NewDb(t);
        new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("test");
        var tampered = Embedded.Select(m => m.Version == 1 ? m with { Sql = m.Sql + "\n-- sprememba" } : m).ToList();
        var extra = new Migration(tampered.Count + 1, "extra", "CREATE TABLE NeSmeNastati (X TEXT);");

        var ex = Assert.Throws<MigrationException>(() =>
            new MigrationRunner(db, new ListSource([.. tampered, extra]), backups).Migrate("test"));

        Assert.Contains("kontrolna vsota", ex.Message);
        using var c = db.OpenConnection();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'NeSmeNastati'"));
    }

    [Fact]
    public void Line_endings_do_not_change_checksum()
    {
        var a = new Migration(1, "x", "CREATE TABLE A (X TEXT);\nSELECT 1;");
        var b = new Migration(1, "x", "CREATE TABLE A (X TEXT);\r\nSELECT 1;");
        Assert.Equal(a.Checksum, b.Checksum);
    }

    [Fact]
    public void Database_newer_than_program_is_refused()
    {
        using var t = new TestFolder();
        var (db, backups) = NewDb(t);
        var newer = new Migration(Embedded.Count + 1, "future", "CREATE TABLE Prihodnost (X TEXT);");
        new MigrationRunner(db, new ListSource([.. Embedded, newer]), backups).Migrate("test");

        var ex = Assert.Throws<MigrationException>(() =>
            new MigrationRunner(db, new EmbeddedMigrationSource(), backups).Migrate("starejši"));
        Assert.Contains("novejša", ex.Message);
    }
}

public class AuditAndUserTests
{
    private static SqliteDatabaseProvider Init(TestFolder t, out string userId)
    {
        var db = new SqliteDatabaseProvider(t.Combine("Database", "sem.db"));
        var (_, id) = new DatabaseInitializer(db, NullLogger.Instance).Initialize(new UserIdentity("DOM\\ziga", "ziga"));
        userId = id;
        return db;
    }

    [Fact]
    public void Initializer_registers_user_once()
    {
        using var t = new TestFolder();
        var db = Init(t, out var first);
        var (_, second) = new DatabaseInitializer(db, NullLogger.Instance).Initialize(new UserIdentity("dom\\ZIGA", "ziga"));
        Assert.Equal(first, second); // Windows račun ne loči velikih/malih črk
        using var c = db.OpenConnection();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM Users"));
    }

    [Fact]
    public void Audit_events_are_recorded_with_json_details_and_cannot_be_changed()
    {
        using var t = new TestFolder();
        var db = Init(t, out var userId);
        var audit = new SqliteAuditTrail(db, () => userId);

        audit.Record(new AuditEvent("App", "STORAGE_ROOT_CHANGE", "OK") { Details = new { NewRoot = "D:\\Knjižnica" } });

        var rows = new DatabaseQueries(db).RecentAuditEvents(10);
        var row = Assert.Single(rows);
        Assert.Equal("DOM\\ziga", row.WindowsAccount);
        Assert.Contains("Knjižnica", row.DetailsJson);

        using var c = db.OpenConnection();
        Assert.Throws<SqliteException>(() => c.Execute("UPDATE AuditEvents SET Result = 'X'"));
        Assert.Throws<SqliteException>(() => c.Execute("DELETE FROM AuditEvents"));
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM AuditEvents"));
    }

    [Fact]
    public void Sqlite_engine_has_security_fix()
    {
        // CVE-2025-6965: popravljeno v SQLite 3.50.2 (D24).
        using var t = new TestFolder();
        var db = new SqliteDatabaseProvider(t.Combine("Database", "sem.db"));
        using var c = db.OpenConnection();
        var version = Version.Parse(c.ExecuteScalar<string>("SELECT sqlite_version()")!);
        Assert.True(version >= new Version(3, 50, 2), $"SQLite {version} je ranljiv (potrebno >= 3.50.2).");
    }

    [Fact]
    public void Foreign_keys_are_enforced()
    {
        using var t = new TestFolder();
        var db = Init(t, out _);
        using var c = db.OpenConnection();
        Assert.Throws<SqliteException>(() => c.Execute("""
            INSERT INTO Projects (ProjectID, ProjectNumber, GroupID, TypeID, StatusID, Title, CreatedAt, CreatedBy)
            VALUES ('p', '30_0001', 'ni', 'ni', 'ni', 'Test', 'x', 'x')
            """));
    }

    [Fact]
    public void Registered_files_query_reads_relative_paths()
    {
        using var t = new TestFolder();
        var db = Init(t, out _);
        Assert.Empty(new DatabaseQueries(db).RegisteredFiles()); // faza 01: še ni registriranih datotek
    }

    [Fact]
    public void Backup_of_live_database_is_consistent()
    {
        using var t = new TestFolder();
        var db = Init(t, out _);
        using var open = db.OpenConnection(); // baza je v uporabi
        var target = t.Combine("Backup", "kopija.db");

        db.BackupTo(target);

        Assert.True(File.Exists(target));
        Assert.Throws<IOException>(() => db.BackupTo(target)); // obstoječe kopije ne prepiše
    }
}
