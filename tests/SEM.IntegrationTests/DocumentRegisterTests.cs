using Dapper;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Projects.Documents;
using Xunit;
using static SEM.IntegrationTests.ProjectTemplateTests;
using S = SEM.Projects.Documents.CadDocumentSnapshot;

namespace SEM.IntegrationTests;

/// <summary>Register dokumentov (04a): samo baza, CAD datoteke ostanejo nespremenjene.</summary>
public class DocumentRegisterTests
{
    private sealed class Ctx : IDisposable
    {
        public Ctx()
        {
            Project = Env.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Dokumenti"), "test").Value!;
            Projects = new ProjectOpenService(Paths(Env.T), Env.Db);
            Service = new DocumentRegisterService(Paths(Env.T), Env.Db, Projects, new SqliteAuditTrail(Env.Db, () => null));
        }

        public ProjectCreationTests.Env Env { get; } = new();
        public CreatedProject Project { get; }
        public ProjectOpenService Projects { get; }
        public DocumentRegisterService Service { get; }

        public string Cad(string name, string content = "x")
        {
            var f = Path.Combine(Project.ProjectFolder, "02_CAD", name);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, content);
            return f;
        }

        public void Dispose() => Env.Dispose();
    }

    private static DocumentCapture Capture(string file, string partNumber, string rev = "1", string slo = "Nosilec", params string[] refs) =>
        new(new S(file, file.EndsWith(".iam") ? CadDocumentKind.Assembly : CadDocumentKind.Part, false, "[Primary]", ["[Primary]", "Faza_1"], null,
            [
                new(S.DesignTracking, "Part Number", partNumber),
                new(S.Summary, "Revision Number", rev),
                new(S.Custom, "Description_SLO", slo),
                new(S.Custom, "Description_ENG", "Bracket"),
            ]), refs);

    [Fact]
    public void Registers_parts_assembly_drawing_and_references_without_changing_files()
    {
        using var x = new Ctx();
        var part = x.Cad("R30_0001-01_01.ipt", "kos");
        var drawing = x.Cad("R30_0001-01_01.idw", "risba");
        var asm = x.Cad("R30_0001-01.iam", "sestav");
        var before = DocumentRegisterService.Sha256(part);

        var r = x.Service.Register(x.Project.ProjectId,
            [Capture(asm, "R30_0001-01", refs: [part, @"C:\Drugje\vijak.ipt"]), Capture(part, "R30_0001-01_01", rev: "2")], "test").Value!;

        Assert.Equal(2, r.Added.Count);
        Assert.Empty(r.Skipped);
        Assert.Equal(before, DocumentRegisterService.Sha256(part));

        var docs = x.Service.Documents(x.Project.ProjectId);
        var p = Assert.Single(docs, d => d.DocumentNumber == "R30_0001-01_01");
        Assert.Equal(("IPT", 2, "DEVELOPMENT", "Nosilec"), (p.TypeCode, p.RevisionNumber, p.StatusCode, p.Description_SLO));
        Assert.Equal(["R30_0001-01_01.idw", "R30_0001-01_01.ipt"], x.Service.Files(p.RevisionID).Select(f => f.FileName));
        Assert.Equal(["[Primary]", "Faza_1"], x.Service.ModelStates(p.RevisionID));

        using var c = x.Env.Db.OpenConnection();
        var refs = c.Query<(string Child, long Resolved, string? ChildRev)>(
            "SELECT ChildDocumentNumber, IsResolved, ChildRevisionID FROM DocumentReferences ORDER BY ChildDocumentNumber").ToList();
        Assert.Equal(("R30_0001-01_01", 1L, p.RevisionID), refs[0]);
        Assert.Equal(("vijak", 0L, (string?)null), refs[1]);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'DOCUMENTS_REGISTER'"));
    }

    [Fact]
    public void Second_registration_updates_and_detects_changed_file()
    {
        using var x = new Ctx();
        var part = x.Cad("kos.ipt", "v1");
        x.Service.Register(x.Project.ProjectId, [Capture(part, "kos")], "test");

        var row = x.Service.Documents().Single();
        var file = x.Service.Files(row.RevisionID).Single();
        Assert.Equal(DocumentIntegrity.Ok, x.Service.Check(file, out _));
        File.WriteAllText(part, "v2");
        Assert.Equal(DocumentIntegrity.Changed, x.Service.Check(file, out _));

        var r = x.Service.Register(x.Project.ProjectId, [Capture(part, "drugo_ime", slo: "Nov opis")], "test").Value!;
        Assert.Single(r.Updated);
        Assert.Contains(r.Warnings, w => w.Contains("drugo_ime"));
        var updated = x.Service.Documents().Single();
        Assert.Equal("Nov opis", updated.Description_SLO);
        Assert.Equal(DocumentIntegrity.Ok, x.Service.Check(x.Service.Files(updated.RevisionID).Single(), out _));

        File.Delete(part);
        Assert.Equal(DocumentIntegrity.Missing, x.Service.Check(x.Service.Files(updated.RevisionID).Single(), out _));
    }

    [Fact]
    public void Same_number_elsewhere_drawings_and_files_outside_project_are_skipped()
    {
        using var x = new Ctx();
        var a = x.Cad("kos.ipt");
        var b = x.Cad(Path.Combine("Podmapa", "kos.ipt"));
        var drawing = x.Cad("risba.idw");

        var r = x.Service.Register(x.Project.ProjectId,
            [Capture(a, "kos"), Capture(b, "kos"), Capture(drawing, "risba"), Capture(@"C:\Drugje\tuj.ipt", "tuj")], "test").Value!;

        Assert.Single(r.Added);
        Assert.Contains(r.Skipped, s => s.File == b && s.Result.Contains("že registrirana"));
        Assert.Contains(r.Skipped, s => s.Number == "risba" && s.Result.Contains("ni model"));
        Assert.Contains(r.Skipped, s => s.Number == "tuj" && s.Result.Contains("ni v mapi projekta"));
    }

    [Fact]
    public void Unknown_project_is_an_error()
    {
        using var x = new Ctx();
        Assert.Equal("PROJECT_UNKNOWN", x.Service.Register("ni", [], "test").Error!.Code);
    }
}
