using Dapper;
using SEM.Core.Configuration;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Projects.Documents;
using Xunit;
using static SEM.IntegrationTests.ProjectTemplateTests;
using S = SEM.Projects.Documents.CadDocumentSnapshot;

namespace SEM.IntegrationTests;

/// <summary>Izdaja kosa v knjižnico (04b, D15/D16/D18/D32).</summary>
public class DocumentReleaseTests
{
    private sealed class Ctx : IDisposable
    {
        public Ctx()
        {
            Project = Env.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Izdaja"), "test").Value!;
            var projects = new ProjectOpenService(Paths(Env.T), Env.Db);
            var audit = new SqliteAuditTrail(Env.Db, () => null);
            Register = new DocumentRegisterService(Paths(Env.T), Env.Db, projects, audit);
            var defaults = ConfigurationLoader.ReadObject(Path.Combine(AppContext.BaseDirectory, "config", "default.json"))!;
            Release = new DocumentReleaseService(new SemConfiguration(defaults, []), Paths(Env.T), Env.Db, projects, audit);
            Part = Cad("Plosca.ipt", "model");
            Drawing = Cad("Plosca.idw", "risba");
            Register.Register(Project.ProjectId, [new DocumentCapture(Snapshot(), [])], "test");
        }

        public ProjectCreationTests.Env Env { get; } = new();
        public CreatedProject Project { get; }
        public DocumentRegisterService Register { get; }
        public DocumentReleaseService Release { get; }
        public string Part { get; }
        public string Drawing { get; }
        public string Library => Env.T.Combine("02_Knjižnica", "01_Master_modeli", "30");

        public string Cad(string name, string content)
        {
            var f = Path.Combine(Project.ProjectFolder, "02_CAD", name);
            File.WriteAllText(f, content);
            return f;
        }

        public S Snapshot(bool dirty = false, string? material = "Steel", string? process = "Machined") =>
            new(Part, CadDocumentKind.Part, dirty, "[Primary]", ["[Primary]"], material,
            [
                new(S.DesignTracking, "Part Number", "Plosca"),
                new(S.Custom, "Description_SLO", "Plošča"),
                new(S.Custom, "Description_ENG", "Plate"),
                new(S.Custom, "Postopek_izdelave", process),
            ]);

        public long Counter() => Env.Scalar<long>("SELECT NextValue FROM ErpCounters WHERE Scope = 'ERP'");

        public void Dispose() => Env.Dispose();
    }

    private static ReleaseApproval Approval(string description = "Izdaja") => new("test", "Test Potrjevalec", "Test Izdajatelj", "J. Rak", description);

    /// <summary>Nadomestek Add-Ina: kopira datoteki (Inventor bi nastavil še iProperties).</summary>
    private sealed class CopyWriter(Action<ReleaseCadJob>? after = null) : IReleaseCadWriter
    {
        public ReleaseCadJob? Job { get; private set; }

        public void Write(ReleaseCadJob job)
        {
            Job = job;
            File.Copy(job.SourceModel, job.TargetModel);
            var old = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(job.TargetModel)!, "OldVersions")).FullName;
            File.Copy(job.SourceModel, Path.Combine(old, Path.GetFileNameWithoutExtension(job.TargetModel) + ".0001.ipt"));
            if (job.SourceDrawing is not null) File.Copy(job.SourceDrawing, job.TargetDrawing!);
            after?.Invoke(job);
        }
    }

    [Fact]
    public void Release_copies_to_library_with_erp_number_and_locks_development_document()
    {
        using var x = new Ctx();
        var plan = x.Release.Prepare(x.Snapshot(), []);
        Assert.True(plan.CanRelease, string.Join("; ", plan.Errors));
        Assert.Equal("000001", plan.NextErp);
        Assert.Empty(plan.Warnings);

        var writer = new CopyWriter();
        var r = x.Release.Release(plan, Approval("Prva izdaja"), writer, "test").Value!;

        Assert.Equal("000001", r.ErpNumber);
        Assert.Equal(Path.Combine(x.Library, "000001.ipt"), r.TargetModel);
        Assert.Equal(Path.Combine(x.Library, "000001.idw"), r.TargetDrawing);
        Assert.Equal(("Plosca", x.Drawing), (writer.Job!.DevelopmentNumber, writer.Job.SourceDrawing));
        Assert.Equal(("Test Izdajatelj", "Test Potrjevalec", "J. Rak"), (writer.Job.CheckedBy, writer.Job.EngApprovedBy, writer.Job.MfgApprovedBy));
        Assert.False(Directory.Exists(Path.Combine(x.Library, "OldVersions")));
        Assert.Equal(["J. Rak"], x.Release.ManufacturingApprovers());
        Assert.True(File.Exists(r.TargetModel) && File.Exists(r.TargetDrawing));
        Assert.Equal("model", File.ReadAllText(x.Part));
        Assert.Equal(2, x.Counter());

        var docs = x.Register.Documents();
        var erp = Assert.Single(docs, d => d.DocumentNumber == "000001");
        Assert.Equal(("000001", "Plosca", "RELEASED", 1, "Plošča"), (erp.ErpNumber, erp.DevelopmentNumber, erp.StatusCode, erp.RevisionNumber, erp.Description_SLO));
        Assert.Equal(["000001.idw", "000001.ipt"], x.Register.Files(erp.RevisionID).Select(f => f.FileName));
        Assert.All(x.Register.Files(erp.RevisionID), f => Assert.Equal(DocumentIntegrity.Ok, x.Register.Check(f, out _)));
        Assert.Equal("RELEASED", docs.Single(d => d.DocumentNumber == "Plosca").StatusCode);

        var (approved, released, change) = QueryRevision(x, erp.RevisionID);
        Assert.Equal(("test/J. Rak", "test", "Prva izdaja"), (approved, released, change));
        Assert.Equal(1, x.Env.Scalar<int>("SELECT COUNT(*) FROM ProjectDocumentLinks WHERE LinkType = 'RELEASED_FROM'"));
        Assert.Equal(1, x.Env.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'DOCUMENT_RELEASE' AND Result = 'OK'"));

        var again = x.Release.Prepare(x.Snapshot(), []);
        Assert.Contains(again.Errors, e => e.Contains("izdan kot 000001"));
    }

    private static (string, string, string) QueryRevision(Ctx x, string revisionId)
    {
        using var c = x.Env.Db.OpenConnection();
        return c.QuerySingle<(string, string, string)>("SELECT ApprovedBy || '/' || MfgApprovedBy, ReleasedBy, ChangeDescription FROM DocumentRevisions WHERE RevisionID = @revisionId", new { revisionId });
    }

    [Fact]
    public void Prepare_reports_missing_data_and_changes_after_registration()
    {
        using var x = new Ctx();
        var plan = x.Release.Prepare(x.Snapshot(dirty: true, material: "Generic", process: " "), [@"C:\ne\obstaja.ipt"]);
        Assert.False(plan.CanRelease);
        Assert.Contains(plan.Errors, e => e.Contains("neshranjene"));
        Assert.Contains(plan.Errors, e => e.Contains("Material"));
        Assert.Contains(plan.Errors, e => e.Contains("Postopek_izdelave"));
        Assert.Contains(plan.Errors, e => e.Contains("Manjkajoča referenca"));

        File.WriteAllText(x.Part, "spremenjen");
        Assert.Contains(x.Release.Prepare(x.Snapshot(), []).Errors, e => e.Contains("spremenjen po registraciji"));
        Assert.Equal("RELEASE_BLOCKED", x.Release.Release(x.Release.Prepare(x.Snapshot(), []), Approval(), new CopyWriter(), "test").Error!.Code);
        Assert.Equal(1, x.Counter());
    }

    [Fact]
    public void Failed_cad_write_removes_library_files_and_keeps_erp_number()
    {
        using var x = new Ctx();
        var plan = x.Release.Prepare(x.Snapshot(), []);
        var r = x.Release.Release(plan, Approval(), new CopyWriter(_ => throw new InvalidOperationException("Inventor napaka")), "test");

        Assert.Equal("RELEASE_FAILED", r.Error!.Code);
        Assert.False(File.Exists(Path.Combine(x.Library, "000001.ipt")));
        Assert.False(File.Exists(Path.Combine(x.Library, "000001.idw")));
        Assert.Equal(1, x.Counter());
        Assert.False(Directory.Exists(Path.Combine(x.Library, "OldVersions")));
        Assert.Equal("DEVELOPMENT", x.Register.Documents().Single().StatusCode);
        Assert.Equal(1, x.Env.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'DOCUMENT_RELEASE' AND Result = 'FAILED'"));
        Assert.True(x.Release.Prepare(x.Snapshot(), []).CanRelease);
    }

    [Fact]
    public void Changed_development_file_during_release_is_rolled_back()
    {
        using var x = new Ctx();
        var plan = x.Release.Prepare(x.Snapshot(), []);
        var r = x.Release.Release(plan, Approval(), new CopyWriter(j => File.WriteAllText(j.SourceDrawing!, "pokvarjena")), "test");

        Assert.Equal("RELEASE_FAILED", r.Error!.Code);
        Assert.Contains("se je med izdajo spremenila", r.Error.Message);
        Assert.False(File.Exists(Path.Combine(x.Library, "000001.ipt")));
        Assert.Equal(1, x.Counter());
    }

    [Fact]
    public void Drawing_is_required()
    {
        using var x = new Ctx();
        File.Delete(x.Drawing);
        x.Register.Register(x.Project.ProjectId, [new DocumentCapture(x.Snapshot(), [])], "test");
        var plan = x.Release.Prepare(x.Snapshot(), []);
        Assert.False(plan.CanRelease);
        Assert.Contains(plan.Errors, e => e.Contains("risba je za izdajo obvezna"));
    }

    [Fact]
    public void Approver_and_description_are_required()
    {
        using var x = new Ctx();
        var plan = x.Release.Prepare(x.Snapshot(), []);
        Assert.Equal("APPROVER_MISSING", x.Release.Release(plan, Approval() with { Approver = "" }, new CopyWriter(), "test").Error!.Code);
        Assert.Equal("MFG_APPROVER_MISSING", x.Release.Release(plan, Approval() with { MfgApprover = " " }, new CopyWriter(), "test").Error!.Code);
        Assert.Equal("USER_NAME_MISSING", x.Release.Release(plan, Approval() with { ReleasedByName = "" }, new CopyWriter(), "test").Error!.Code);
        Assert.Equal("DESCRIPTION_MISSING", x.Release.Release(plan, Approval(" "), new CopyWriter(), "test").Error!.Code);
        Assert.Equal(1, x.Counter());
    }
}
