using SEM.Database;
using SEM.Tests;
using Xunit;

namespace SEM.IntegrationTests;

/// <summary>Preverjanje baze iz drugega procesa (Add-In, D30): samo branje.</summary>
public class DatabaseProbeTests
{
    [Fact]
    public void Missing_database_is_reported_and_not_created()
    {
        using var t = new TestFolder();
        var file = t.Combine("Database", "sem.db");

        var r = DatabaseProbe.Probe(file);

        Assert.False(r.Exists);
        Assert.False(r.Ok);
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(t.Combine("Database")));
    }

    [Fact]
    public void Migrated_database_is_ok_and_unchanged()
    {
        using var t = new TestFolder();
        var db = ProjectTemplateTests.NewDb(t);
        db.EnableWal();
        var before = Bytes(db.DatabaseFile);

        var r = DatabaseProbe.Probe(db.DatabaseFile);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(r.ExpectedSchemaVersion, r.SchemaVersion);
        Assert.Equal(0, r.ProjectCount);
        Assert.Equal("wal", r.JournalMode);
        Assert.False(string.IsNullOrEmpty(r.SqliteVersion));
        Assert.Equal(before, Bytes(db.DatabaseFile));
    }

    private static byte[] Bytes(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    [Fact]
    public void Older_schema_is_an_error_without_migration()
    {
        using var t = new TestFolder();
        var file = t.Combine("Database", "sem.db");
        var all = new EmbeddedMigrationSource().Load();
        var db = new SqliteDatabaseProvider(file);
        new MigrationRunner(db, new ListSource(all.Take(1)), t.Combine("Database", "Backup")).Migrate("test");

        var r = DatabaseProbe.Probe(file);

        Assert.False(r.Ok);
        Assert.Equal(1, r.SchemaVersion);
        Assert.Contains("starejša", r.Error);
        Assert.Equal(1, DatabaseProbe.Probe(file).SchemaVersion);
    }
}
