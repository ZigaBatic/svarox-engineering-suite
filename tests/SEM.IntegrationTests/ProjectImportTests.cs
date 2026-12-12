using System.IO.Compression;
using Dapper;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Storage;
using static SEM.IntegrationTests.ProjectTemplateTests;

namespace SEM.IntegrationTests;

public class ProjectImportTests
{
    private static readonly NumberingRules Rules = new("{TypePrefix}{GroupCode}_{Seq:0000}",
        new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "R" }, "{ProjectNumber}-{Title}");

    private static ProjectImportService Import(ProjectCreationTests.Env e, IStorageProvider? storage = null, bool inventorRunning = false) =>
        new(Paths(e.T), Rules, storage ?? new LocalFileStorage(), e.Db, new SqliteAuditTrail(e.Db, () => null),
            e.T.Combine("LocalBackup"), isInventorRunning: () => inventorRunning);

    /// <summary>Struktura kot pri SIDEC: projekt neposredno v mapi skupine, stara imena map, IPJ z imenom skupine.</summary>
    private static string CreateSidec(ProjectCreationTests.Env e)
    {
        var g = e.DevGroup;
        e.T.CreateDir("01_Projekti", "01_Razvojni projekti", "30_12_7x99", "01_Projektno Vodenje");
        File.WriteAllText(e.T.CreateFile("ipj", "01_Projekti", "01_Razvojni projekti", "30_12_7x99", "02_CAD", "30_12_7x99.ipj"), "ipj");
        e.T.CreateFile("sestav", "01_Projekti", "01_Razvojni projekti", "30_12_7x99", "02_CAD", "Sestav_30_12_7x99_render.iam");
        e.T.CreateFile("kos", "01_Projekti", "01_Razvojni projekti", "30_12_7x99", "02_CAD", "01_CAD", "Side_guide", "Side_guide.ipt");
        e.T.CreateFile("star", "01_Projekti", "01_Razvojni projekti", "30_12_7x99", "02_CAD", "OldVersions", "30_12_7x99.0001.ipj");
        e.T.CreateFile("spec", "01_Projekti", "01_Razvojni projekti", "30_12_7x99", "03_Podatki", "01_Vhodni Podatki", "zahteve.pdf");
        e.T.CreateDir("01_Projekti", "01_Razvojni projekti", "30_12_7x99", "03_Podatki", "02_Izhodni_podatki", "261029 - ATajson_CNC");
        foreach (var d in new[] { "04_Izracuni", "05_Kvaliteta", "99_Arhiv" })
            e.T.CreateDir("01_Projekti", "01_Razvojni projekti", "30_12_7x99", d);
        return g;
    }

    private static ProjectImportRequest Sidec(string source) =>
        new(source, ImportMode.Reorganize, "R30_0001", Title: "12_7 SIDEC 2026");

    private static int Count(ProjectCreationTests.Env e, string sql) => e.Scalar<int>(sql);

    private static string[] Tree(string root) =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Reorganize_sidec_layout()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        var svc = Import(e);

        var pv = svc.Preview(Sidec(group));
        Assert.True(pv.CanImport, string.Join("; ", pv.Errors));
        var target = Path.Combine(group, "R30_0001-12_7_SIDEC_2026");
        Assert.Equal(target, pv.ProjectFolder);
        Assert.Contains(pv.Operations, o => o.Description.Contains("01_Projektno Vodenje") && o.Target.EndsWith("01_Projektno_vodenje"));
        Assert.Contains(pv.Operations, o => o.Target.EndsWith(Path.Combine("03_Podatki", "01_Vhodni_podatki")) && o.Kind == ImportOperationKind.Move);
        Assert.StartsWith(e.T.Combine("LocalBackup", "Projects", "R30_0001_uvoz_"), pv.BackupFile);
        Assert.False(Directory.Exists(target)); // suhi tek ne spremeni ničesar
        Assert.Equal(0, Count(e, "SELECT COUNT(*) FROM Projects"));

        var r = svc.Import(Sidec(group), "test");
        Assert.True(r.IsSuccess, r.ToString());

        Assert.Equal(["R30_0001-12_7_SIDEC_2026"], Directory.GetFileSystemEntries(group).Select(Path.GetFileName));
        Assert.Equal(
        [
            "01_Projektno_vodenje",
            "02_CAD", "02_CAD/01_CAD", "02_CAD/01_CAD/Side_guide", "02_CAD/01_CAD/Side_guide/Side_guide.ipt",
            "02_CAD/OldVersions", "02_CAD/OldVersions/30_12_7x99.0001.ipj",
            "02_CAD/R30_0001-12_7_SIDEC_2026.ipj", "02_CAD/Sestav_30_12_7x99_render.iam",
            "03_Podatki", "03_Podatki/01_Vhodni_podatki", "03_Podatki/01_Vhodni_podatki/R30_0001_Opis_projekta.docx",
            "03_Podatki/01_Vhodni_podatki/zahteve.pdf",
            "03_Podatki/02_Izhodni_podatki", "03_Podatki/02_Izhodni_podatki/261029 - ATajson_CNC",
            "04_Izracuni", "05_Kvaliteta", "99_Arhiv",
        ], Tree(target));
        Assert.Equal("ipj", File.ReadAllText(Path.Combine(target, "02_CAD", "R30_0001-12_7_SIDEC_2026.ipj")));

        // Varnostna kopija vsebuje vse izvorne datoteke.
        using (var zip = ZipFile.OpenRead(r.Value!.BackupFile!))
            Assert.Equal(5, zip.Entries.Count(x => !x.FullName.EndsWith('/')));

        using var c = e.Db.OpenConnection();
        var row = c.QuerySingle<(string Number, string Title, string Rel, string Ipj, string? Tpl)>(
            "SELECT ProjectNumber, Title, RelativePath, IpjRelativePath, ProjectTemplateVersionID FROM Projects");
        Assert.Equal(("R30_0001", "12_7 SIDEC 2026", "01_Razvojni projekti/30_12_7x99/R30_0001-12_7_SIDEC_2026", "02_CAD/R30_0001-12_7_SIDEC_2026.ipj"),
            (row.Number, row.Title, row.Rel, row.Ipj));
        Assert.Null(row.Tpl);
        Assert.Equal(1, Count(e, "SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'PROJECT_IMPORT' AND Result = 'OK'"));

        // Mapa skupine je urejena → čarovnik zdaj ustvari naslednji razvojni projekt.
        var next = e.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Nov razvoj"), "test");
        Assert.True(next.IsSuccess, next.ToString());
        Assert.Equal("R30_0002", next.Value!.Number.Value);
    }

    [Fact]
    public void Failure_in_the_middle_undoes_all_moves()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        var before = Tree(group);

        var r = Import(e, new ProjectCreationTests.FaultyStorage(failOnMoveNumber: 5)).Import(Sidec(group), "test");

        Assert.Equal("PROJECT_IMPORT_FAILED", r.Error!.Code);
        Assert.Equal(before, Tree(group));
        Assert.Equal(0, Count(e, "SELECT COUNT(*) FROM Projects"));
        Assert.Equal(0, Count(e, "SELECT COUNT(*) FROM ProjectCounters WHERE NextValue > 1"));
        Assert.Single(Directory.GetFiles(e.T.Combine("LocalBackup", "Projects"))); // kopija ostane
    }

    [Fact]
    public void Register_failure_undoes_all_operations()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        var before = Tree(group);
        using (var c = e.Db.OpenConnection())
            c.Execute("CREATE TRIGGER TestFail BEFORE INSERT ON Projects BEGIN SELECT RAISE(ABORT, 'simulirana napaka baze'); END;");

        Assert.Equal("PROJECT_IMPORT_FAILED", Import(e).Import(Sidec(group), "test").Error!.Code);
        Assert.Equal(before, Tree(group)); // tudi kopije iz predloge in nove mape odstranjene
    }

    [Fact]
    public void Reorganize_is_blocked_when_inventor_runs_or_number_is_taken()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        Assert.Contains(Import(e, inventorRunning: true).Preview(Sidec(group)).Errors, x => x.Code == "INVENTOR_RUNNING");
        Assert.Equal("INVENTOR_RUNNING", Import(e, inventorRunning: true).Import(Sidec(group), "test").Error!.Code);
        Assert.Equal("PROJECT_NUMBER_INVALID", Import(e).Preview(Sidec(group) with { ProjectNumber = "R30-0001" }).Errors.Single().Code);
        Assert.False(Directory.Exists(Path.Combine(group, "R30_0001-12_7_SIDEC_2026")));
    }

    [Fact]
    public void Multiple_ipj_files_are_rejected()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        File.WriteAllText(Path.Combine(group, "02_CAD", "drugi.ipj"), "x");
        Assert.Contains(Import(e).Preview(Sidec(group)).Errors, x => x.Code == "IMPORT_MULTIPLE_IPJ");
    }

    [Fact]
    public void Subfolder_of_a_project_or_non_project_folder_is_rejected()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        Assert.Equal("IMPORT_SOURCE_INSIDE_PROJECT",
            Import(e).Preview(Sidec(Path.Combine(group, "02_CAD", "01_CAD"))).Errors.Single().Code);

        var notProject = e.T.CreateDir("01_Projekti", "Razno", "Slike");
        Assert.Equal("IMPORT_SOURCE_NOT_PROJECT", Import(e).Preview(Sidec(notProject)).Errors.Single().Code);
    }

    [Fact]
    public void In_place_import_only_registers()
    {
        using var e = new ProjectCreationTests.Env();
        var folder = e.T.CreateDir("01_Projekti", "30_12_7x99", "30_0007-Stara_stranka");
        e.T.CreateFile("ipj", "01_Projekti", "30_12_7x99", "30_0007-Stara_stranka", "02_CAD", "30_0007-Stara_stranka.ipj");
        var before = Tree(folder);

        var req = new ProjectImportRequest(folder, ImportMode.InPlace, "30_0007", NewCustomer: new NewCustomer("Stara stranka", "Nemčija", null));
        var pv = Import(e).Preview(req);
        Assert.True(pv.CanImport, string.Join("; ", pv.Errors));
        Assert.Empty(pv.Operations);
        Assert.Null(pv.BackupFile);

        var r = Import(e).Import(req, "test");
        Assert.True(r.IsSuccess, r.ToString());
        Assert.Equal(before, Tree(folder));
        Assert.Equal("02_CAD/30_0007-Stara_stranka.ipj", e.Scalar<string>("SELECT IpjRelativePath FROM Projects"));
        // Števec dvignjen nad uvoženo številko.
        var next = e.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30", CustomerId: r.Value!.ProjectId is null ? null : e.Scalar<string>("SELECT CustomerID FROM Customers")), "test");
        Assert.Equal("30_0008", next.Value!.Number.Value);

        Assert.Equal("PROJECT_NUMBER_EXISTS", Import(e).Preview(req with { NewCustomer = null, CustomerId = e.Scalar<string>("SELECT CustomerID FROM Customers") }).Errors.First().Code);
    }

    [Fact]
    public void In_place_import_of_group_folder_is_rejected()
    {
        using var e = new ProjectCreationTests.Env();
        var group = CreateSidec(e);
        Assert.Contains(Import(e).Preview(Sidec(group) with { Mode = ImportMode.InPlace }).Errors, x => x.Code == "IMPORT_SOURCE_IS_GROUP");
    }

    [Fact]
    public void Reorganize_moves_whole_folder_into_group()
    {
        using var e = new ProjectCreationTests.Env();
        var old = e.T.CreateDir("01_Projekti", "Stari projekti", "Chute za stranko");
        e.T.CreateFile("kos", "01_Projekti", "Stari projekti", "Chute za stranko", "02_CAD", "kos.ipt");

        var req = new ProjectImportRequest(old, ImportMode.Reorganize, "30_0003", NewCustomer: new NewCustomer("Stranka X", null, null), CreateIpjIfMissing: false);
        var r = Import(e).Import(req, "test");
        Assert.True(r.IsSuccess, r.ToString());
        Assert.False(Directory.Exists(old));
        var target = Path.Combine(e.CusGroup, "30_0003-Stranka_X");
        Assert.True(File.Exists(Path.Combine(target, "02_CAD", "kos.ipt")));
        Assert.True(Directory.Exists(Path.Combine(target, "06_Porocila", "01_Draft"))); // strankin: dodano iz predloge
        Assert.Empty(Directory.GetFiles(Path.Combine(target, "02_CAD"), "*.ipj"));
        Assert.Null(r.Value!.IpjFile);
    }
}
