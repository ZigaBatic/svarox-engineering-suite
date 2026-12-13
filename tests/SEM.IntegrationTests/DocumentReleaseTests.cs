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

        public ReleaseCadOutput Write(ReleaseCadJob job)
        {
            Job = job;
            File.Copy(job.SourceModel, job.TargetModel);
            var old = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(job.TargetModel)!, "OldVersions")).FullName;
            File.Copy(job.SourceModel, Path.Combine(old, Path.GetFileNameWithoutExtension(job.TargetModel) + ".0001.ipt"));
            if (job.SourceDrawing is not null) File.Copy(job.SourceDrawing, job.TargetDrawing!);
            after?.Invoke(job);
            return new("100 x 50 x 5");
        }

        public void MarkSuperseded(IReadOnlyList<SupersedeFile> files) => throw new InvalidOperationException("Prva izdaja nima starih datotek.");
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
        Assert.True(File.GetAttributes(r.TargetModel).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(r.TargetDrawing!).HasFlag(FileAttributes.ReadOnly));
        Assert.False(File.GetAttributes(x.Part).HasFlag(FileAttributes.ReadOnly));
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

/// <summary>Nova revizija in spremembe (04c, D17 FFF, D35).</summary>
public class DocumentRevisionTests
{
    private static readonly Dictionary<string, ChangeAnswer> AllNo =
        ChangeChecklist.Questions.ToDictionary(q => q.Code, _ => ChangeAnswer.No);

    private static ChangeInput Change(ChangeKind decision, Dictionary<string, ChangeAnswer>? answers = null, string? justification = null) =>
        new("Napaka na risbi", "Popravljena kota", answers ?? AllNo, decision, justification, "Porabi", null, null, "Izmera OK");

    private static ReleaseApproval Approval(string description = "Sprememba") => new("test", "Ž. Batič", "Ž. Batič", "J. Rak", description);

    /// <summary>Nadomestek Add-Ina; MarkSuperseded doda oznako v vsebino (kot bi Inventor spremenil iProperties) in simulira OldVersions.</summary>
    private sealed class Writer(Action<ReleaseCadJob>? after = null, bool failOnSupersede = false) : IReleaseCadWriter
    {
        public ReleaseCadJob? Job { get; private set; }
        public IReadOnlyList<SupersedeFile> Superseded { get; private set; } = [];

        public ReleaseCadOutput Write(ReleaseCadJob job)
        {
            Job = job;
            File.Copy(job.SourceModel, job.TargetModel);
            File.Copy(job.SourceDrawing!, job.TargetDrawing!);
            after?.Invoke(job);
            return new($"Ø{job.RevisionNumber}4,6 x 100");
        }

        public void MarkSuperseded(IReadOnlyList<SupersedeFile> files)
        {
            Superseded = files;
            foreach (var f in files)
            {
                File.AppendAllText(f.File, $"|superseded:{f.SupersededBy}");
                var old = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(f.File)!, "OldVersions")).FullName;
                File.WriteAllText(Path.Combine(old, Path.GetFileNameWithoutExtension(f.File) + ".0001" + Path.GetExtension(f.File)), "verzija");
                if (failOnSupersede) throw new InvalidOperationException("Inventor napaka pri označevanju");
            }
        }
    }

    private sealed class Ctx : IDisposable
    {
        public Ctx()
        {
            Project = Env.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Revizije"), "test").Value!;
            var projects = new ProjectOpenService(Paths(Env.T), Env.Db);
            var audit = new SqliteAuditTrail(Env.Db, () => null);
            Register = new DocumentRegisterService(Paths(Env.T), Env.Db, projects, audit);
            var defaults = ConfigurationLoader.ReadObject(Path.Combine(AppContext.BaseDirectory, "config", "default.json"))!;
            Release = new DocumentReleaseService(new SemConfiguration(defaults, []), Paths(Env.T), Env.Db, projects, audit);
            Part = Path.Combine(Project.ProjectFolder, "02_CAD", "Plosca.ipt");
            Drawing = Path.ChangeExtension(Part, ".idw");
            File.WriteAllText(Part, "model v1");
            File.WriteAllText(Drawing, "risba v1");
            RegisterPart();
            Assert.True(Release.Release(Release.Prepare(Snapshot(), []), Approval("Prva izdaja"), new Writer(), "test").IsSuccess);
        }

        public ProjectCreationTests.Env Env { get; } = new();
        public CreatedProject Project { get; }
        public DocumentRegisterService Register { get; }
        public DocumentReleaseService Release { get; }
        public string Part { get; }
        public string Drawing { get; }
        public string Library => Env.T.Combine("02_Knjižnica", "01_Master_modeli", "30");

        public S Snapshot() => new(Part, CadDocumentKind.Part, false, "[Primary]", ["[Primary]"], "Steel",
        [
            new(S.Summary, "Revision Number", "1"),
            new(S.Custom, "Description_SLO", "Plošča"),
            new(S.Custom, "Description_ENG", "Plate"),
            new(S.Custom, "Postopek_izdelave", "Machined"),
        ]);

        public DocumentRegisterReport RegisterPart() => Register.Register(Project.ProjectId, [new DocumentCapture(Snapshot(), [])], "test").Value!;

        /// <summary>Nova revizija → popravek → registracija → plan spremembe.</summary>
        public ReleasePlan Revise(string content)
        {
            Assert.True(Release.StartRevision("Plosca", "test").IsSuccess);
            File.WriteAllText(Part, content);
            File.WriteAllText(Drawing, "risba " + content);
            RegisterPart();
            return Release.Prepare(Snapshot(), []);
        }

        public long Counter(string scope) => Env.Scalar<long>("SELECT NextValue FROM ErpCounters WHERE Scope = @scope", new { scope });

        public void Dispose() => Env.Dispose();
    }

    [Fact]
    public void Released_part_needs_new_revision_before_change()
    {
        using var x = new Ctx();
        Assert.Contains(x.Release.Prepare(x.Snapshot(), []).Errors, e => e.Contains("Nova revizija"));
        Assert.Equal("NOT_DEVELOPMENT", x.Release.StartRevision("000001", "test").Error!.Code);

        Assert.Equal(2, x.Release.StartRevision("Plosca", "test").Value);
        Assert.Equal("ALREADY_DEVELOPMENT", x.Release.StartRevision("Plosca", "test").Error!.Code);
        var dev = x.Register.Documents().Single(d => d.DocumentNumber == "Plosca");
        Assert.Equal(("DEVELOPMENT", 2), (dev.StatusCode, dev.RevisionNumber));

        // Registracija: Revision Number iz CAD (1) ne prepiše revizije registra (2).
        var report = x.RegisterPart();
        Assert.Contains(report.Warnings, w => w.Contains("velja register"));
        Assert.Equal(2, x.Register.Documents().Single(d => d.DocumentNumber == "Plosca").RevisionNumber);

        var plan = x.Release.Prepare(x.Snapshot(), []);
        Assert.True(plan.IsChange && plan.CanRelease, string.Join("; ", plan.Errors));
        Assert.Equal("000001", plan.CurrentRelease!.DocumentNumber);
        Assert.Equal("CHANGE_MISSING", x.Release.Release(plan, Approval(), new Writer(), "test").Error!.Code);
        Assert.Equal("CHANGE_INVALID", x.Release.Release(plan, Approval(), new Writer(), "test",
            Change(ChangeKind.Interchangeable, AllNo.Where(a => a.Key != "D7").ToDictionary())).Error!.Code);
    }

    [Fact]
    public void Interchangeable_change_keeps_erp_number_and_archives_previous_revision()
    {
        using var x = new Ctx();
        var plan = x.Revise("model v2");
        var writer = new Writer();
        var r = x.Release.Release(plan, Approval(), writer, "test", Change(ChangeKind.Interchangeable)).Value!;

        Assert.Equal(("000001", 2, "SP-0001", (string?)null), (r.ErpNumber, r.RevisionNumber, r.ChangeNumber, writer.Job!.Supersedes));
        Assert.Equal(2, writer.Job.RevisionNumber);
        Assert.Equal("model v2", File.ReadAllText(Path.Combine(x.Library, "000001.ipt")));
        var archive = Path.Combine(x.Library, "_Revizije");
        Assert.Equal("model v1|superseded:000001 rev. 2", File.ReadAllText(Path.Combine(archive, "000001_R1.ipt")));
        Assert.Equal("risba v1|superseded:000001 rev. 2", File.ReadAllText(Path.Combine(archive, "000001_R1.idw")));
        var drawing = writer.Superseded.Single(f => f.File.EndsWith(".idw"));
        Assert.Equal((Path.Combine(x.Library, "000001.ipt"), Path.Combine(archive, "000001_R1.ipt")), (drawing.RetargetFrom, drawing.RetargetTo));
        var lib = Assert.Single(new LibraryService(Paths(x.Env.T), x.Env.Db).Items(includeSuperseded: true));
        Assert.Equal((2, "Ø24,6 x 100", Path.Combine(x.Library, "000001.ipt")), (lib.Row.RevisionNumber, lib.Row.Gabariti, lib.Model));
        Assert.Equal([1, 2], new LibraryService(Paths(x.Env.T), x.Env.Db).History(lib.Row.DocumentID).Select(h => h.RevisionNumber));
        Assert.Null(writer.Superseded.Single(f => f.File.EndsWith(".ipt")).RetargetFrom);
        Assert.False(Directory.Exists(Path.Combine(archive, "OldVersions")));
        Assert.Equal((2L, 2L), (x.Counter("ERP"), x.Counter("SP")));

        var erp = x.Register.Documents().Single(d => d.DocumentNumber == "000001");
        Assert.Equal((2, "RELEASED", false), (erp.RevisionNumber, erp.StatusCode, erp.LockedForNewUse));
        Assert.All(x.Register.Files(erp.RevisionID), f => Assert.Equal(DocumentIntegrity.Ok, x.Register.Check(f, out _)));
        var oldRev = erp.PreviousRevisionID!;
        Assert.Equal("SUPERSEDED", x.Env.Scalar<string>("SELECT s.Code FROM DocumentRevisions r JOIN RevisionStatuses s ON s.StatusID = r.StatusID WHERE RevisionID = @oldRev", new { oldRev }));
        Assert.All(x.Register.Files(oldRev), f =>
        {
            Assert.Contains("_Revizije", f.RelativePath);
            Assert.Equal(DocumentIntegrity.Ok, x.Register.Check(f, out _));
        });
        Assert.Equal("INTERCHANGEABLE/II", x.Env.Scalar<string>("SELECT Kind || '/' || ChangeClass FROM ChangeRecords WHERE ChangeNumber = 'SP-0001'"));
        Assert.Contains("\"Answer\":\"Ne\"", x.Env.Scalar<string>("SELECT AnswersJson FROM ChangeRecords"));
        Assert.Equal("RELEASED", x.Register.Documents().Single(d => d.DocumentNumber == "Plosca").StatusCode);
    }

    [Fact]
    public void Non_interchangeable_change_gets_new_erp_number_and_locks_previous()
    {
        using var x = new Ctx();
        var plan = x.Revise("model v2");
        var answers = new Dictionary<string, ChangeAnswer>(AllNo) { ["C3"] = ChangeAnswer.Yes };
        Assert.Equal(ChangeKind.NonInterchangeable, ChangeChecklist.Propose(answers));
        var writer = new Writer();
        var r = x.Release.Release(plan, Approval(), writer, "test", Change(ChangeKind.NonInterchangeable, answers)).Value!;

        Assert.Equal(("000002", 1, "000001"), (r.ErpNumber, r.RevisionNumber, writer.Job!.Supersedes));
        // Nadomeščena številka gre iz knjižnice v _Nadomesceni (D17), risba se preusmeri na premaknjeni model.
        var arch = Path.Combine(x.Library, "_Nadomesceni");
        Assert.False(File.Exists(Path.Combine(x.Library, "000001.ipt")) || File.Exists(Path.Combine(x.Library, "000001.idw")));
        Assert.Equal("model v1|superseded:000002", File.ReadAllText(Path.Combine(arch, "000001.ipt")));
        Assert.Equal("risba v1|superseded:000002", File.ReadAllText(Path.Combine(arch, "000001.idw")));
        var drawing = writer.Superseded.Single(f => f.File.EndsWith(".idw"));
        Assert.Equal((Path.Combine(x.Library, "000001.ipt"), Path.Combine(arch, "000001.ipt")), (drawing.RetargetFrom, drawing.RetargetTo));
        Assert.Equal("model v2", File.ReadAllText(Path.Combine(x.Library, "000002.ipt")));
        Assert.All(new[] { "000002.ipt", "000002.idw", "_Nadomesceni/000001.ipt", "_Nadomesceni/000001.idw" },
            f => Assert.True(File.GetAttributes(Path.Combine(x.Library, f)).HasFlag(FileAttributes.ReadOnly), f));
        Assert.False(Directory.Exists(Path.Combine(x.Library, "OldVersions")));
        Assert.False(Directory.Exists(Path.Combine(arch, "OldVersions")));
        Assert.False(Directory.Exists(Path.Combine(x.Library, "_Revizije")));

        var docs = x.Register.Documents();
        var old = docs.Single(d => d.DocumentNumber == "000001");
        Assert.Equal(("SUPERSEDED", true), (old.StatusCode, old.LockedForNewUse));
        Assert.All(x.Register.Files(old.RevisionID), f =>
        {
            Assert.Contains("_Nadomesceni", f.RelativePath);
            Assert.Equal(DocumentIntegrity.Ok, x.Register.Check(f, out _));
        });
        Assert.Equal(old.DocumentID, x.Env.Scalar<string>("SELECT SupersedesDocumentID FROM Documents WHERE DocumentNumber = '000002'"));
        Assert.Equal("NON_INTERCHANGEABLE/I", x.Env.Scalar<string>("SELECT Kind || '/' || ChangeClass FROM ChangeRecords"));

        // Knjižnica (04d-2): ponudi samo veljaven kos; nadomeščeni samo s stikalom, brez vstavljanja.
        var library = new LibraryService(Paths(x.Env.T), x.Env.Db);
        var item = Assert.Single(library.Items());
        Assert.Equal(("000002", "Ø14,6 x 100", "Steel", "Machined", "30", "000001"),
            (item.Row.ErpNumber, item.Row.Gabariti, item.Row.Material, item.Row.PostopekIzdelave, item.Group, item.Row.Supersedes));
        Assert.Equal((Path.Combine(x.Library, "000002.ipt"), Path.Combine(x.Library, "000002.idw")), (item.Model, item.Drawing));
        var all = library.Items(includeSuperseded: true);
        Assert.Equal(["000001", "000002"], all.Select(i => i.Row.ErpNumber));
        var superseded = all[0];
        Assert.Equal((false, "000002", Path.Combine(arch, "000001.ipt")), (superseded.IsValid, superseded.Row.SupersededBy, superseded.Model));
        Assert.True(library.Validate(Path.Combine(x.Library, "000002.ipt"), modelOnly: true).IsSuccess);
        Assert.False(library.Validate(Path.Combine(x.Library, "000002.idw"), modelOnly: true).IsSuccess);
        Assert.True(library.Validate(Path.Combine(x.Library, "000002.idw"), modelOnly: false).IsSuccess);
        Assert.Equal("NOT_IN_LIBRARY", library.Validate(Path.Combine(arch, "000001.ipt"), modelOnly: true).Error!.Code);
        Assert.Equal("NOT_IN_LIBRARY", library.Validate(x.Part, modelOnly: true).Error!.Code);

        // Naslednja sprememba gre na 000002 (veljavna izdaja).
        Assert.Equal("000002", x.Revise("model v3").CurrentRelease!.DocumentNumber);
    }

    [Fact]
    public void Decision_against_proposal_needs_justification()
    {
        using var x = new Ctx();
        var plan = x.Revise("model v2");
        var answers = new Dictionary<string, ChangeAnswer>(AllNo) { ["D11"] = ChangeAnswer.Unknown };
        Assert.Equal("CHANGE_INVALID", x.Release.Release(plan, Approval(), new Writer(), "test", Change(ChangeKind.Interchangeable, answers)).Error!.Code);
        var r = x.Release.Release(plan, Approval(), new Writer(), "test", Change(ChangeKind.Interchangeable, answers, "Preizkus ni potreben – samo kozmetika"));
        Assert.True(r.IsSuccess);
        Assert.Equal("INTERCHANGEABLE/NON_INTERCHANGEABLE", x.Env.Scalar<string>("SELECT Kind || '/' || ProposedKind FROM ChangeRecords"));
    }

    [Theory]
    [InlineData(ChangeKind.Interchangeable)]
    [InlineData(ChangeKind.NonInterchangeable)]
    public void Failure_while_marking_superseded_restores_old_files(ChangeKind kind)
    {
        using var x = new Ctx();
        var plan = x.Revise("model v2");
        var answers = kind == ChangeKind.Interchangeable ? AllNo : new Dictionary<string, ChangeAnswer>(AllNo) { ["C3"] = ChangeAnswer.Yes };
        var r = x.Release.Release(plan, Approval(), new Writer(failOnSupersede: true), "test", Change(kind, answers));

        Assert.Equal("RELEASE_FAILED", r.Error!.Code);
        Assert.Equal("model v1", File.ReadAllText(Path.Combine(x.Library, "000001.ipt")));
        Assert.Equal("risba v1", File.ReadAllText(Path.Combine(x.Library, "000001.idw")));
        Assert.False(File.Exists(Path.Combine(x.Library, "000002.ipt")));
        foreach (var a in new[] { "_Revizije", "_Nadomesceni" })
            Assert.False(Directory.Exists(Path.Combine(x.Library, a)), a);
        Assert.True(File.GetAttributes(Path.Combine(x.Library, "000001.ipt")).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal((2L, 1L), (x.Counter("ERP"), x.Counter("SP")));
        var erp = x.Register.Documents().Single(d => d.DocumentNumber == "000001");
        Assert.All(x.Register.Files(erp.RevisionID), f => Assert.Equal(DocumentIntegrity.Ok, x.Register.Check(f, out _)));
    }

    [Fact]
    public void Failed_interchangeable_release_restores_library()
    {
        using var x = new Ctx();
        var plan = x.Revise("model v2");
        var r = x.Release.Release(plan, Approval(), new Writer(_ => throw new InvalidOperationException("Inventor napaka")), "test",
            Change(ChangeKind.Interchangeable));

        Assert.Equal("RELEASE_FAILED", r.Error!.Code);
        Assert.Equal("model v1", File.ReadAllText(Path.Combine(x.Library, "000001.ipt")));
        Assert.Equal("risba v1", File.ReadAllText(Path.Combine(x.Library, "000001.idw")));
        Assert.False(File.Exists(Path.Combine(x.Library, "_Revizije", "000001_R1.ipt")));
        Assert.Equal((2L, 1L), (x.Counter("ERP"), x.Counter("SP")));
        var erp = x.Register.Documents().Single(d => d.DocumentNumber == "000001");
        Assert.Equal((1, "RELEASED"), (erp.RevisionNumber, erp.StatusCode));
        Assert.All(x.Register.Files(erp.RevisionID), f => Assert.Equal(DocumentIntegrity.Ok, x.Register.Check(f, out _)));
        Assert.True(x.Release.Prepare(x.Snapshot(), []).CanRelease);
    }
}
