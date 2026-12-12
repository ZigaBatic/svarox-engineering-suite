using Dapper;
using SEM.Core;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Storage;
using SEM.Tests;
using static SEM.IntegrationTests.ProjectTemplateTests;

namespace SEM.IntegrationTests;

public class ProjectCreationTests
{
    private static readonly NumberingRules Rules = new("{TypePrefix}{GroupCode}_{Seq:0000}",
        new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "R" }, "{ProjectNumber}-{Title}");

    /// <summary>Shramba, ki ob izbranem klicu vrže IOException (simulacija napake v posameznem koraku).</summary>
    internal sealed class FaultyStorage(int failOnCopy = 0, bool failOnMove = false, int failOnMoveNumber = 0) : IStorageProvider
    {
        private readonly LocalFileStorage _inner = new();
        private int _copies;
        private int _moves;
        public bool FileExists(string path) => _inner.FileExists(path);
        public bool DirectoryExists(string path) => _inner.DirectoryExists(path);
        public Task<string> ComputeSha256Async(string path, CancellationToken ct = default) => _inner.ComputeSha256Async(path, ct);
        public Result CheckWritable(string directory) => _inner.CheckWritable(directory);
        public IReadOnlyList<string> ListEntries(string directory) => _inner.ListEntries(directory);
        public void CreateDirectory(string path) => _inner.CreateDirectory(path);
        public void DeleteDirectory(string path) => _inner.DeleteDirectory(path);
        public void MoveFile(string source, string target)
        {
            if (++_moves == failOnMoveNumber) throw new IOException("Simulirana napaka pri premiku datoteke.");
            _inner.MoveFile(source, target);
        }
        public IReadOnlyList<string> FindLockedFiles(string directory) => _inner.FindLockedFiles(directory);
        public void DeleteFile(string path) => _inner.DeleteFile(path);
        public int CreateZip(string sourceDirectory, string zipFile) => _inner.CreateZip(sourceDirectory, zipFile);

        public void CopyFile(string source, string target)
        {
            if (++_copies == failOnCopy) throw new IOException("Simulirana napaka pri kopiranju.");
            _inner.CopyFile(source, target);
        }

        public void MoveDirectory(string source, string target)
        {
            if (failOnMove || ++_moves == failOnMoveNumber) throw new IOException("Simulirana napaka pri preimenovanju.");
            _inner.MoveDirectory(source, target);
        }
    }

    internal sealed class Env : IDisposable
    {
        public Env()
        {
            CreateTemplate(T);
            Db = NewDb(T);
        }

        public TestFolder T { get; } = new();
        public SqliteDatabaseProvider Db { get; }
        public string DevGroup => T.Combine("01_Projekti", "01_Razvojni projekti", "30_12_7x99");
        public string CusGroup => T.Combine("01_Projekti", "30_12_7x99");

        public ProjectCreationService Service(IStorageProvider? storage = null) =>
            new(Paths(T), Rules, storage ?? new LocalFileStorage(), Db, new SqliteAuditTrail(Db, () => null));

        public T1 Scalar<T1>(string sql, object? args = null)
        {
            using var c = Db.OpenConnection();
            return c.ExecuteScalar<T1>(sql, args)!;
        }

        public void Dispose() => T.Dispose();
    }

    private static ProjectCreationRequest Dev(string title = "12_7 SIDEC 2026", string? folderTitle = null) =>
        new(ProjectKind.Development, "30", Title: title, FolderTitle: folderTitle);

    private static ProjectCreationRequest NewCus(string name = "Žična tovarna d.o.o.") =>
        new(ProjectKind.Customer, "30", NewCustomer: new NewCustomer(name, "Slovenija", "Janez Novak"));

    private static void AssertNothingCreated(Env e)
    {
        Assert.Equal(0, e.Scalar<int>("SELECT COUNT(*) FROM Projects"));
        Assert.Equal(0, e.Scalar<int>("SELECT COUNT(*) FROM Customers"));
        Assert.Equal(0, e.Scalar<int>("SELECT COUNT(*) FROM ProjectCounters WHERE NextValue > 1"));
        Assert.Equal(0, e.Scalar<int>("SELECT COUNT(*) FROM ProjectTemplateVersions"));
    }

    [Fact]
    public void Creates_development_project_from_template()
    {
        using var e = new Env();
        var r = e.Service().Create(Dev(), "test");
        Assert.True(r.IsSuccess, r.ToString());
        var p = r.Value!;

        Assert.Equal("R30_0001", p.Number.Value);
        Assert.Equal(Path.Combine(e.DevGroup, "R30_0001-12_7_SIDEC_2026"), p.ProjectFolder);
        Assert.True(p.GroupFolderCreated);
        Assert.True(File.Exists(Path.Combine(p.ProjectFolder, "02_CAD", "R30_0001-12_7_SIDEC_2026.ipj")));
        Assert.Equal(Path.Combine(p.ProjectFolder, "02_CAD", "R30_0001-12_7_SIDEC_2026.ipj"), p.IpjFile);
        Assert.False(File.Exists(Path.Combine(p.ProjectFolder, "02_CAD", "Project.ipj")));
        Assert.True(File.Exists(Path.Combine(p.ProjectFolder, "03_Podatki", "01_Vhodni_podatki", "R30_0001_Opis_projekta.docx")));
        Assert.True(Directory.Exists(Path.Combine(p.ProjectFolder, "01_Projektno_vodenje")));
        Assert.False(Directory.Exists(Path.Combine(p.ProjectFolder, "06_Porocila")));
        Assert.False(Directory.Exists(Path.Combine(p.ProjectFolder, "02_CAD", "OldVersions")));
        Assert.False(File.Exists(Path.Combine(p.ProjectFolder, "Thumbs.db")));
        Assert.False(File.Exists(Path.Combine(p.ProjectFolder, "template.json")));
        Assert.False(Directory.Exists(p.ProjectFolder + ".tmp"));

        using var c = e.Db.OpenConnection();
        var row = c.QuerySingle<(string Number, string Title, string RootKey, string RelativePath, string Ipj, string Status, string Type, string? Tpl)>("""
            SELECT p.ProjectNumber, p.Title, p.RootKey, p.RelativePath, p.IpjRelativePath, s.Code, t.Code, p.ProjectTemplateVersionID
            FROM Projects p JOIN ProjectStatuses s ON s.StatusID = p.StatusID JOIN ProjectTypes t ON t.TypeID = p.TypeID
            """);
        Assert.Equal(("R30_0001", "12_7 SIDEC 2026", "ProjectsRoot", "01_Razvojni projekti/30_12_7x99/R30_0001-12_7_SIDEC_2026",
            "02_CAD/R30_0001-12_7_SIDEC_2026.ipj", "ACTIVE", "DEV"), (row.Number, row.Title, row.RootKey, row.RelativePath, row.Ipj, row.Status, row.Type));
        Assert.NotNull(row.Tpl);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'PROJECT_CREATE' AND Result = 'OK'"));

        // Naslednji razvojni projekt dobi naslednjo številko, isti register predloge.
        var r2 = e.Service().Create(Dev("Drugi razvoj"), "test");
        Assert.Equal("R30_0002", r2.Value!.Number.Value);
        Assert.False(r2.Value.GroupFolderCreated);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ProjectTemplateVersions"));
    }

    [Fact]
    public void Creates_customer_project_with_new_and_existing_customer()
    {
        using var e = new Env();
        var r = e.Service().Create(NewCus(), "test");
        Assert.True(r.IsSuccess, r.ToString());
        Assert.Equal(Path.Combine(e.CusGroup, "30_0001-Zicna_tovarna_doo"), r.Value!.ProjectFolder);
        Assert.Equal("Žična tovarna d.o.o.", r.Value.Title);
        Assert.True(r.Value.CustomerCreated);
        Assert.True(Directory.Exists(Path.Combine(r.Value.ProjectFolder, "06_Porocila", "02_Released")));
        Assert.True(File.Exists(Path.Combine(r.Value.ProjectFolder, "02_CAD", "30_0001-Zicna_tovarna_doo.ipj")));
        Assert.Equal(1, e.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'CUSTOMER_CREATE'"));
        Assert.Equal("Slovenija", e.Scalar<string>("SELECT Country FROM Customers"));

        // Ista stranka ponovno kot nova → napaka; izbor obstoječe → 30_0002, ročno skrajšano ime mape.
        Assert.Equal("CUSTOMER_EXISTS", e.Service().Create(NewCus("ŽIČNA TOVARNA d.o.o. "), "test").Error!.Code);
        var r2 = e.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30", CustomerId: r.Value.CustomerId, FolderTitle: "Zicna"), "test");
        Assert.True(r2.IsSuccess, r2.ToString());
        Assert.Equal(Path.Combine(e.CusGroup, "30_0002-Zicna"), r2.Value!.ProjectFolder);
        Assert.False(r2.Value.CustomerCreated);
        Assert.Equal(1, e.Scalar<int>("SELECT COUNT(*) FROM Customers"));
    }

    [Fact]
    public void Preview_does_not_reserve_or_create_anything()
    {
        using var e = new Env();
        var pv = e.Service().Preview(Dev());
        Assert.True(pv.CanCreate, string.Join("; ", pv.Errors));
        Assert.Equal("R30_0001", pv.Number!.Value.Value);
        Assert.Equal("R30_0001-12_7_SIDEC_2026", pv.FolderName);
        Assert.Equal("1.0.0", pv.TemplateVersion);
        Assert.Contains(pv.Warnings, w => w.Contains("bo ustvarjena"));
        Assert.False(Directory.Exists(e.DevGroup));
        AssertNothingCreated(e);
    }

    [Theory]
    [InlineData("", "PROJECT_TITLE_EMPTY")]
    [InlineData("!!!", "FOLDER_TITLE_INVALID")]
    public void Invalid_title_is_rejected(string title, string code)
    {
        using var e = new Env();
        Assert.Equal(code, e.Service().Create(Dev(title), "test").Error!.Code);
        Assert.Equal(code, e.Service().Preview(Dev(title)).Errors.Single().Code);
        AssertNothingCreated(e);
    }

    [Theory]
    [InlineData("Ima presledek")]
    [InlineData("_zacetek")]
    [InlineData("dvojni__podcrtaj")]
    [InlineData("Šumnik")]
    [InlineData("A12345678901234567890123456789012345678901")] // 42 > 40
    public void Invalid_manual_folder_title_is_rejected(string folderTitle)
    {
        using var e = new Env();
        Assert.Equal("FOLDER_TITLE_INVALID", e.Service().Create(Dev(folderTitle: folderTitle), "test").Error!.Code);
        AssertNothingCreated(e);
    }

    [Fact]
    public void Customer_project_requires_customer()
    {
        using var e = new Env();
        Assert.Equal("CUSTOMER_MISSING", e.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30"), "test").Error!.Code);
        Assert.Equal("CUSTOMER_UNKNOWN", e.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30", CustomerId: "x"), "test").Error!.Code);
        Assert.Equal("PROJECT_GROUP_UNKNOWN", e.Service().Create(Dev() with { GroupCode = "99" }, "test").Error!.Code);
        AssertNothingCreated(e);
    }

    [Fact]
    public void Existing_folder_with_same_number_blocks_creation()
    {
        using var e = new Env();
        var old = e.T.CreateDir("01_Projekti", "01_Razvojni projekti", "30_12_7x99", "R30_0001-Star_projekt");
        File.WriteAllText(Path.Combine(old, "pomembno.txt"), "ne dotikaj se");

        Assert.Equal("PROJECT_FOLDER_NUMBER_EXISTS", e.Service().Preview(Dev()).Errors.Single().Code);
        var r = e.Service().Create(Dev(), "test");
        Assert.Equal("PROJECT_FOLDER_NUMBER_EXISTS", r.Error!.Code);
        Assert.Equal(["R30_0001-Star_projekt"], Directory.GetFileSystemEntries(e.DevGroup).Select(Path.GetFileName));
        Assert.Equal("ne dotikaj se", File.ReadAllText(Path.Combine(old, "pomembno.txt")));
        AssertNothingCreated(e);
    }

    [Theory]
    [InlineData("02_CAD")]
    [InlineData("30_12_7x99.ipj")]
    public void Group_folder_that_is_itself_a_project_blocks_creation(string marker)
    {
        using var e = new Env();
        if (marker.EndsWith(".ipj")) e.T.CreateFile("ipj", "01_Projekti", "01_Razvojni projekti", "30_12_7x99", marker);
        else e.T.CreateDir("01_Projekti", "01_Razvojni projekti", "30_12_7x99", marker);

        Assert.Equal("PROJECT_GROUP_FOLDER_UNORGANIZED", e.Service().Preview(Dev()).Errors.Single().Code);
        Assert.Equal("PROJECT_GROUP_FOLDER_UNORGANIZED", e.Service().Create(Dev(), "test").Error!.Code);
        Assert.Equal([marker], Directory.GetFileSystemEntries(e.DevGroup).Select(Path.GetFileName));
        AssertNothingCreated(e);
    }

    [Fact]
    public void Leftover_temp_folder_is_not_touched()
    {
        using var e = new Env();
        var tmp = e.T.CreateDir("01_Projekti", "01_Razvojni projekti", "30_12_7x99", "R30_0001-12_7_SIDEC_2026.tmp");
        File.WriteAllText(Path.Combine(tmp, "x.txt"), "ostanek");

        Assert.Equal("PROJECT_TEMP_EXISTS", e.Service().Create(Dev(), "test").Error!.Code);
        Assert.True(File.Exists(Path.Combine(tmp, "x.txt")));
        AssertNothingCreated(e);
    }

    [Fact]
    public void Copy_failure_removes_own_temp_folder_and_rolls_back()
    {
        using var e = new Env();
        var r = e.Service(new FaultyStorage(failOnCopy: 2)).Create(NewCus(), "test");

        Assert.Equal("PROJECT_COPY_FAILED", r.Error!.Code);
        Assert.False(Directory.Exists(e.CusGroup)); // mapa skupine je bila nova in prazna → odstranjena
        AssertNothingCreated(e);
        Assert.Equal(1, e.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'PROJECT_CREATE' AND Result = 'FAILED'"));

        // Po napaki gre normalno naprej z isto številko.
        Assert.Equal("30_0001", e.Service().Create(NewCus(), "test").Value!.Number.Value);
    }

    [Fact]
    public void Move_failure_keeps_existing_group_folder_and_its_content()
    {
        using var e = new Env();
        var other = e.T.CreateDir("01_Projekti", "30_12_7x99", "Druga_mapa");
        var r = e.Service(new FaultyStorage(failOnMove: true)).Create(NewCus(), "test");

        Assert.Equal("PROJECT_COPY_FAILED", r.Error!.Code);
        Assert.Equal(["Druga_mapa"], Directory.GetFileSystemEntries(e.CusGroup).Select(Path.GetFileName));
        Assert.True(Directory.Exists(other));
        AssertNothingCreated(e);
    }

    [Fact]
    public void Register_failure_after_rename_keeps_folder_and_records_recovery()
    {
        using var e = new Env();
        using (var c = e.Db.OpenConnection())
            c.Execute("CREATE TRIGGER TestFail BEFORE INSERT ON Projects BEGIN SELECT RAISE(ABORT, 'simulirana napaka baze'); END;");

        var r = e.Service().Create(Dev(), "test");

        Assert.Equal("PROJECT_RECOVERY_REQUIRED", r.Error!.Code);
        var folder = Path.Combine(e.DevGroup, "R30_0001-12_7_SIDEC_2026");
        Assert.Contains(folder, r.Error.Message);
        Assert.True(Directory.Exists(folder)); // mapa ostane
        AssertNothingCreated(e);
        Assert.Equal(1, e.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'RECOVERY_REQUIRED'"));
    }

    [Fact]
    public void Unusable_template_blocks_creation()
    {
        using var e = new Env();
        File.Delete(TemplateDir(e.T, "02_CAD", "Project.ipj"));
        Assert.Contains(e.Service().Preview(Dev()).Errors, x => x.Code == "TEMPLATE_UNUSABLE");
        Assert.Equal("TEMPLATE_UNUSABLE", e.Service().Create(Dev(), "test").Error!.Code);
        Assert.False(Directory.Exists(e.DevGroup));
        AssertNothingCreated(e);
    }
}
