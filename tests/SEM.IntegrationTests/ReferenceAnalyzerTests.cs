using SEM.Core.Diagnostics;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Projects.Documents;
using Xunit;
using static SEM.IntegrationTests.ProjectTemplateTests;

namespace SEM.IntegrationTests;

/// <summary>Pregled referenc (03d): razvrstitev po izvoru in manjkajoče reference – brez Inventorja.</summary>
public class ReferenceAnalyzerTests
{
    [Fact]
    public void Classifies_references_by_origin()
    {
        using var e = new ProjectCreationTests.Env();
        var a = e.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Aktivni"), "test").Value!;
        var b = e.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Drugi"), "test").Value!;
        var projects = new ProjectOpenService(Paths(e.T), new SqliteDatabaseProvider(e.Db.DatabaseFile, readOnly: true));
        var cc = Path.Combine(e.T.Path, "CC");
        var analyzer = new ReferenceAnalyzer(new CadDocumentInspector(Paths(e.T), projects, []), projects, cc);

        ReferencedFile F(string path, bool missing = false, bool content = false) => new(path, missing, content, null, 1);
        var files = new[]
        {
            F(Path.Combine(a.ProjectFolder, "02_CAD", "kos.ipt")),
            F(Path.Combine(b.ProjectFolder, "02_CAD", "tuj.ipt")),
            F(e.T.Combine("02_Knjižnica", "01_Master_modeli", "30_12_7x99", "000123.ipt")),
            F(Path.Combine(cc, "en", "vijak.ipt")),
            F(@"C:\Drugje\vijak2.ipt", content: true),
            F(@"C:\Drugje\kos.ipt"),
            F(Path.Combine(a.ProjectFolder, "02_CAD", "izgubljen.ipt"), missing: true),
        };

        var r = analyzer.Analyze(files, a.IpjFile);

        Assert.Equal(1, r.Count(ReferenceOrigin.ActiveProject));
        Assert.Equal(1, r.Count(ReferenceOrigin.OtherProject));
        Assert.Equal(1, r.Count(ReferenceOrigin.Library));
        Assert.Equal(2, r.Count(ReferenceOrigin.ContentCenter));
        Assert.Equal(1, r.Count(ReferenceOrigin.Other));
        Assert.Equal(1, r.Count(ReferenceOrigin.Missing));
        Assert.Contains(r.Checks, c => c.Severity == DiagnosticSeverity.Error && c.Detail.EndsWith("izgubljen.ipt"));
        Assert.Contains(r.Checks, c => c.Check == "Drug projekt" && c.Detail.Contains(b.Number.ToString()));
        Assert.Contains(r.Checks, c => c.Check == "Drugje");
    }

    [Fact]
    public void Clean_assembly_is_ok()
    {
        using var e = new ProjectCreationTests.Env();
        var a = e.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Aktivni"), "test").Value!;
        var projects = new ProjectOpenService(Paths(e.T), new SqliteDatabaseProvider(e.Db.DatabaseFile, readOnly: true));
        var analyzer = new ReferenceAnalyzer(new CadDocumentInspector(Paths(e.T), projects, []), projects, null);

        var r = analyzer.Analyze([new(Path.Combine(a.ProjectFolder, "02_CAD", "kos.ipt"), false, false, "kos", 4)], a.IpjFile);

        Assert.Single(r.Checks, c => c.Severity == DiagnosticSeverity.Ok);
    }
}
