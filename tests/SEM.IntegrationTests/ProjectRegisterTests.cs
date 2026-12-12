using Dapper;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Storage;
using static SEM.IntegrationTests.ProjectTemplateTests;

namespace SEM.IntegrationTests;

public class ProjectRegisterTests
{
    private static readonly NumberingRules Rules = new("{TypePrefix}{GroupCode}_{Seq:0000}",
        new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "R" }, "{ProjectNumber}-{Title}");

    private static ProjectRegisterService Register(ProjectCreationTests.Env e, bool inventorRunning = false, IStorageProvider? storage = null) =>
        new(Paths(e.T), Rules, storage ?? new LocalFileStorage(), e.Db, new SqliteAuditTrail(e.Db, () => null), isInventorRunning: () => inventorRunning);

    private static CreatedProject CreateDev(ProjectCreationTests.Env e, string title = "Tockovno varjenje")
    {
        var r = e.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "20", Title: title), "test");
        Assert.True(r.IsSuccess, r.ToString());
        return r.Value!;
    }

    private static CreatedProject CreateCus(ProjectCreationTests.Env e, string name = "Žična tovarna d.o.o.")
    {
        var r = e.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30", NewCustomer: new NewCustomer(name, "Slovenija", "Janez")), "test");
        Assert.True(r.IsSuccess, r.ToString());
        return r.Value!;
    }

    private static int AuditCount(ProjectCreationTests.Env e, string operation, string result = "OK") =>
        e.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = @operation AND Result = @result", new { operation, result });

    [Fact]
    public void Lists_projects_with_details()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        var cus = CreateCus(e);
        var reg = Register(e);

        var list = reg.Projects();
        Assert.Equal(["30_0001", "R20_0001"], list.Select(p => p.ProjectNumber));
        var c = list[0];
        Assert.Equal(("CUS", "ACTIVE", "Žična tovarna d.o.o.", "Slovenija", "Janez", "30", "SVAROX_PROJEKT", "1.0.0"),
            (c.TypeCode, c.StatusCode, c.CustomerName, c.CustomerCountry, c.CustomerContact, c.GroupCode, c.TemplateCode, c.TemplateVersion));
        Assert.Equal(cus.ProjectFolder, reg.ProjectFolder(c));
        Assert.Equal(dev.IpjFile, reg.IpjFile(list[1]));
        Assert.Equal(["ACTIVE", "ON_HOLD", "CLOSED", "ARCHIVED"], reg.Statuses().Select(s => s.Code));
    }

    [Fact]
    public void Update_details_changes_only_database()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        var reg = Register(e);

        Assert.True(reg.UpdateDetails(dev.ProjectId, "Točkovno varjenje 2", null, "test").IsSuccess);
        Assert.Equal("Točkovno varjenje 2", reg.Find(dev.ProjectId)!.Title);
        Assert.True(Directory.Exists(dev.ProjectFolder)); // mapa ostane
        Assert.Equal(1, AuditCount(e, "PROJECT_UPDATE"));
        Assert.Equal("PROJECT_TITLE_EMPTY", reg.UpdateDetails(dev.ProjectId, " ", null, "test").Error!.Code);
        Assert.Equal("CUSTOMER_UNKNOWN", reg.UpdateDetails(dev.ProjectId, "x", "ni-je", "test").Error!.Code);

        var cus = CreateCus(e);
        Assert.Equal("CUSTOMER_MISSING", reg.UpdateDetails(cus.ProjectId, "Nekaj", null, "test").Error!.Code);
        // Brez spremembe ni zapisa v Audit.
        Assert.True(reg.UpdateDetails(dev.ProjectId, "Točkovno varjenje 2", null, "test").IsSuccess);
        Assert.Equal(1, AuditCount(e, "PROJECT_UPDATE"));
    }

    [Fact]
    public void Status_change_is_recorded_and_moves_nothing()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        var reg = Register(e);

        Assert.True(reg.ChangeStatus(dev.ProjectId, "ARCHIVED", "test").IsSuccess);
        Assert.Equal("ARCHIVED", reg.Find(dev.ProjectId)!.StatusCode);
        Assert.True(Directory.Exists(dev.ProjectFolder));
        Assert.Equal(1, AuditCount(e, "PROJECT_STATUS_CHANGE"));
        Assert.Equal("PROJECT_STATUS_UNKNOWN", reg.ChangeStatus(dev.ProjectId, "IZBRISAN", "test").Error!.Code);
    }

    [Fact]
    public void Customer_update_and_duplicate_check()
    {
        using var e = new ProjectCreationTests.Env();
        var a = CreateCus(e);
        CreateCus(e, "Druga stranka");
        var reg = Register(e);

        Assert.True(reg.UpdateCustomer(a.CustomerId!, "Žična tovarna d.o.o.", "Hrvaška", "Ana", "test").IsSuccess);
        Assert.Equal(("Hrvaška", "Ana"), (reg.Find(a.ProjectId)!.CustomerCountry, reg.Find(a.ProjectId)!.CustomerContact));
        Assert.Equal("CUSTOMER_EXISTS", reg.UpdateCustomer(a.CustomerId!, "DRUGA stranka", null, null, "test").Error!.Code);
        Assert.Equal(1, AuditCount(e, "CUSTOMER_UPDATE"));
    }

    [Fact]
    public void Rename_folder_moves_folder_and_ipj_and_updates_register()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e, "Test tockovno varjenje");
        var reg = Register(e);
        Assert.True(reg.UpdateDetails(dev.ProjectId, "Točkovno varjenje okvirja", null, "test").IsSuccess);

        var pv = reg.PreviewRename(dev.ProjectId, null);
        Assert.True(pv.CanRename, string.Join("; ", pv.Errors));
        var newFolder = Path.Combine(Path.GetDirectoryName(dev.ProjectFolder)!, "R20_0001-Tockovno_varjenje_okvirja");
        Assert.Equal(newFolder, pv.NewFolder);
        Assert.Equal(Path.Combine(newFolder, "02_CAD", "R20_0001-Tockovno_varjenje_okvirja.ipj"), pv.NewIpj);

        var r = reg.RenameFolder(dev.ProjectId, null, "test");
        Assert.True(r.IsSuccess, r.ToString());
        Assert.False(Directory.Exists(dev.ProjectFolder));
        Assert.True(File.Exists(Path.Combine(newFolder, "02_CAD", "R20_0001-Tockovno_varjenje_okvirja.ipj")));
        Assert.False(File.Exists(Path.Combine(newFolder, "02_CAD", "R20_0001-Test_tockovno_varjenje.ipj")));
        Assert.True(File.Exists(Path.Combine(newFolder, "03_Podatki", "01_Vhodni_podatki", "R20_0001_Opis_projekta.docx")));

        var p = reg.Find(dev.ProjectId)!;
        Assert.Equal("01_Razvojni projekti/20_7_62x51/R20_0001-Tockovno_varjenje_okvirja", p.RelativePath);
        Assert.Equal("02_CAD/R20_0001-Tockovno_varjenje_okvirja.ipj", p.IpjRelativePath);
        Assert.Equal(1, AuditCount(e, "PROJECT_FOLDER_RENAME"));

        // Ročno ime mape; ponovno isto ime ni dovoljeno.
        Assert.True(reg.RenameFolder(dev.ProjectId, "Okvir", "test").IsSuccess);
        Assert.Equal("PROJECT_RENAME_SAME", reg.PreviewRename(dev.ProjectId, "Okvir").Errors.Single().Code);
        Assert.Equal("FOLDER_TITLE_INVALID", reg.PreviewRename(dev.ProjectId, "Ne veljavno").Errors.Single().Code);
    }

    [Fact]
    public void Rename_is_blocked_when_inventor_runs_or_files_are_locked()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        Assert.True(Register(e).UpdateDetails(dev.ProjectId, "Nov naziv", null, "test").IsSuccess);

        Assert.Equal("INVENTOR_RUNNING", Register(e, inventorRunning: true).RenameFolder(dev.ProjectId, null, "test").Error!.Code);

        using (new FileStream(dev.IpjFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var pv = Register(e).PreviewRename(dev.ProjectId, null);
            Assert.Contains(pv.Errors, x => x.Code == "PROJECT_FILES_LOCKED" && x.Message.Contains(".ipj"));
            Assert.Equal("PROJECT_FILES_LOCKED", Register(e).RenameFolder(dev.ProjectId, null, "test").Error!.Code);
        }
        Assert.True(Directory.Exists(dev.ProjectFolder));
        Assert.Equal(0, AuditCount(e, "PROJECT_FOLDER_RENAME"));
    }

    [Fact]
    public void Rename_to_existing_folder_is_rejected()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(dev.ProjectFolder)!, "R20_0001-Zasedeno"));
        Assert.Equal("PROJECT_FOLDER_EXISTS", Register(e).RenameFolder(dev.ProjectId, "Zasedeno", "test").Error!.Code);
        Assert.True(Directory.Exists(dev.ProjectFolder));
    }

    [Fact]
    public void Register_failure_reverts_rename()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        using (var c = e.Db.OpenConnection())
            c.Execute("CREATE TRIGGER TestFail BEFORE UPDATE OF RelativePath ON Projects BEGIN SELECT RAISE(ABORT, 'simulirana napaka baze'); END;");

        var r = Register(e).RenameFolder(dev.ProjectId, "Drugo_ime", "test");

        Assert.Equal("PROJECT_RENAME_FAILED", r.Error!.Code);
        Assert.True(File.Exists(dev.IpjFile)); // mapa in IPJ vrnjena
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(dev.ProjectFolder)!, "R20_0001-Drugo_ime")));
        Assert.Equal(1, AuditCount(e, "PROJECT_FOLDER_RENAME", "FAILED"));
    }

    [Fact]
    public void Missing_folder_is_reported()
    {
        using var e = new ProjectCreationTests.Env();
        var dev = CreateDev(e);
        Directory.Move(dev.ProjectFolder, dev.ProjectFolder + "_premaknjeno");
        Assert.Equal("PROJECT_FOLDER_MISSING", Register(e).PreviewRename(dev.ProjectId, "X").Errors.Single().Code);
    }
}
