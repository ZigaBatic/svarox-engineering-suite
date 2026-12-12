using Dapper;
using Microsoft.Data.Sqlite;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Tests;

namespace SEM.IntegrationTests;

public class ProjectNumberingTests
{
    private static readonly NumberingRules Rules = new("{TypePrefix}{GroupCode}_{Seq:0000}",
        new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "R" }, "{ProjectNumber}-{Title}");

    private static SqliteDatabaseProvider NewDb(TestFolder t)
    {
        var db = new SqliteDatabaseProvider(t.Combine("Database", "sem.db"));
        db.EnableWal();
        new MigrationRunner(db, new EmbeddedMigrationSource(), t.Combine("Database", "Backup")).Migrate("test");
        return db;
    }

    private static string Reserve(SqliteDatabaseProvider db, ProjectKind kind, string group, bool commit = true)
    {
        using var c = db.OpenConnection();
        using var tx = c.BeginTransaction();
        var r = new ProjectNumberService(Rules).Reserve(c, tx, kind, group, "test");
        Assert.True(r.IsSuccess, r.ToString());
        if (commit) tx.Commit(); else tx.Rollback();
        return r.Value.Value;
    }

    /// <summary>Minimalen zapis projekta (register pride v 02c) – samo za preverjanje preskakovanja številk.</summary>
    private static void InsertProject(SqliteDatabaseProvider db, string number, string group, string typeCode)
    {
        using var c = db.OpenConnection();
        c.Execute("""
            INSERT INTO Projects (ProjectID, ProjectNumber, GroupID, TypeID, StatusID, Title, CreatedAt, CreatedBy)
            SELECT @id, @number, g.GroupID, t.TypeID, s.StatusID, 'test', '2026-12-12T00:00:00.000Z', 'test'
            FROM ProjectGroups g, ProjectTypes t, ProjectStatuses s
            WHERE g.GroupCode = @group AND t.Code = @typeCode AND s.Code = 'ACTIVE'
            """, new { id = Guid.NewGuid().ToString(), number, group, typeCode });
    }

    [Fact]
    public void Separate_counters_per_group_and_type()
    {
        using var t = new TestFolder();
        var db = NewDb(t);
        Assert.Equal("30_0001", Reserve(db, ProjectKind.Customer, "30"));
        Assert.Equal("30_0002", Reserve(db, ProjectKind.Customer, "30"));
        Assert.Equal("R30_0001", Reserve(db, ProjectKind.Development, "30"));
        Assert.Equal("10_0001", Reserve(db, ProjectKind.Customer, "10"));
        Assert.Equal("R30_0002", Reserve(db, ProjectKind.Development, "30"));
    }

    [Fact]
    public void Rollback_does_not_consume_number()
    {
        using var t = new TestFolder();
        var db = NewDb(t);
        Assert.Equal("30_0001", Reserve(db, ProjectKind.Customer, "30", commit: false));
        Assert.Equal("30_0001", Reserve(db, ProjectKind.Customer, "30"));
    }

    [Fact]
    public void Preview_does_not_reserve_and_skips_existing()
    {
        using var t = new TestFolder();
        var db = NewDb(t);
        var svc = new ProjectNumberService(Rules);
        using (var c = db.OpenConnection())
        {
            Assert.Equal("R30_0001", svc.PreviewNext(c, ProjectKind.Development, "30").Value!.Value);
            Assert.Equal("R30_0001", svc.PreviewNext(c, ProjectKind.Development, "30").Value!.Value);
        }
        InsertProject(db, "R30_0001", "30", "DEV"); // npr. ročno vpisan, števec ni dvignjen
        using (var c = db.OpenConnection())
            Assert.Equal("R30_0002", svc.PreviewNext(c, ProjectKind.Development, "30").Value!.Value);
        Assert.Equal("R30_0002", Reserve(db, ProjectKind.Development, "30")); // preskoči obstoječo
    }

    [Fact]
    public void Claim_existing_raises_counter_and_rejects_duplicates()
    {
        using var t = new TestFolder();
        var db = NewDb(t);
        var svc = new ProjectNumberService(Rules);
        using (var c = db.OpenConnection())
        using (var tx = c.BeginTransaction())
        {
            var r = svc.ClaimExisting(c, tx, "R30_0005", "test");
            Assert.True(r.IsSuccess, r.ToString());
            Assert.Equal(ProjectKind.Development, r.Value.Kind);
            tx.Commit();
        }
        Assert.Equal("R30_0006", Reserve(db, ProjectKind.Development, "30"));
        Assert.Equal("30_0001", Reserve(db, ProjectKind.Customer, "30")); // strankin števec nedotaknjen

        // Nižja številka ne zniža števca.
        using (var c = db.OpenConnection())
        using (var tx = c.BeginTransaction())
        {
            Assert.True(svc.ClaimExisting(c, tx, "R30_0002", "test").IsSuccess);
            tx.Commit();
        }
        Assert.Equal("R30_0007", Reserve(db, ProjectKind.Development, "30"));

        InsertProject(db, "R30_0002", "30", "DEV");
        using (var c = db.OpenConnection())
        using (var tx = c.BeginTransaction())
        {
            Assert.Equal("PROJECT_NUMBER_INVALID", svc.ClaimExisting(c, tx, "r30_0002", "test").Error!.Code); // predpona je občutljiva na velikost
            Assert.Equal("PROJECT_NUMBER_EXISTS", svc.ClaimExisting(c, tx, "R30_0002", "test").Error!.Code);
            Assert.Equal("PROJECT_NUMBER_INVALID", svc.ClaimExisting(c, tx, "R30-0002", "test").Error!.Code);
            Assert.Equal("PROJECT_GROUP_UNKNOWN", svc.ClaimExisting(c, tx, "R40_0001", "test").Error!.Code);
        }
    }

    [Fact]
    public void Unknown_or_inactive_group_is_rejected()
    {
        using var t = new TestFolder();
        var db = NewDb(t);
        var svc = new ProjectNumberService(Rules);
        using var c = db.OpenConnection();
        Assert.Equal("PROJECT_GROUP_UNKNOWN", svc.PreviewNext(c, ProjectKind.Customer, "40").Error!.Code);
        c.Execute("UPDATE ProjectGroups SET Active = 0 WHERE GroupCode = '70'");
        using var tx = c.BeginTransaction();
        Assert.Equal("PROJECT_GROUP_INACTIVE", svc.Reserve(c, tx, ProjectKind.Customer, "70", "test").Error!.Code);
    }

    [Fact]
    public async Task Concurrent_reservations_are_unique()
    {
        using var t = new TestFolder();
        var db = NewDb(t);
        const int perWorker = 15;
        var tasks = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            Enumerable.Range(0, perWorker).Select(_ => Reserve(db, ProjectKind.Customer, "30")).ToList())).ToArray();
        var all = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

        Assert.Equal(4 * perWorker, all.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 4 * perWorker).Select(i => $"30_{i:0000}"), all.Order());
        SqliteConnection.ClearAllPools();
    }
}
