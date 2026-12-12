using SEM.Core.Diagnostics;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Projects.Documents;
using Xunit;
using static SEM.IntegrationTests.ProjectTemplateTests;
using S = SEM.Projects.Documents.CadDocumentSnapshot;

namespace SEM.IntegrationTests;

/// <summary>Pregled aktivnega dokumenta (03c): lokacija, iProperties predloge, D14 – brez Inventorja.</summary>
public class CadDocumentInspectorTests
{
    private static readonly string[] Required = ["Description_SLO", "Description_ENG", "Postopek_izdelave", "ERP_koda", "Gabariti", "Brez_risbe"];

    private static (ProjectCreationTests.Env Env, CreatedProject Project, CadDocumentInspector Inspector) Setup()
    {
        var e = new ProjectCreationTests.Env();
        var r = e.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Dokument test"), "test");
        Assert.True(r.IsSuccess, r.Error?.Message);
        var projects = new ProjectOpenService(Paths(e.T), new SqliteDatabaseProvider(e.Db.DatabaseFile, readOnly: true));
        return (e, r.Value!, new CadDocumentInspector(Paths(e.T), projects, Required));
    }

    private static S Part(string? file, string partNumber, string description = "Nosilec", string? slo = "Nosilec", bool allCustom = true)
    {
        var props = new List<CadProperty>
        {
            new(S.DesignTracking, "Part Number", partNumber),
            new(S.DesignTracking, "Description", description),
            new(S.Summary, "Revision Number", "1"),
        };
        foreach (var n in Required.Where(n => allCustom || n != "ERP_koda"))
            props.Add(new(S.Custom, n, n == "Description_SLO" ? slo : n == "Postopek_izdelave" ? "Machined" : ""));
        return new S(file, CadDocumentKind.Part, false, "[Primary]", ["[Primary]"], "Jeklo", props);
    }

    [Fact]
    public void Part_in_active_project_with_template_properties_is_ok()
    {
        var (e, p, inspector) = Setup();
        using var _ = e;
        var file = Path.Combine(p.ProjectFolder, "02_CAD", "R30_0001-01_01.ipt");

        var a = inspector.Analyze(Part(file, "R30_0001-01_01"), p.IpjFile);

        Assert.Equal(CadLocation.Project, a.Location);
        Assert.True(a.FromActiveProject);
        Assert.All(a.Checks, c => Assert.Equal(DiagnosticSeverity.Ok, c.Severity));
    }

    [Fact]
    public void Warns_about_missing_properties_d14_part_number_and_other_project()
    {
        var (e, p, inspector) = Setup();
        using var _ = e;
        var file = Path.Combine(p.ProjectFolder, "02_CAD", "R30_0001-01_01.ipt");

        var a = inspector.Analyze(Part(file, "Staro_ime", description: "Drugo", allCustom: false), activeIpj: null);

        Assert.Contains(a.Checks, c => c.Check == "Lokacija" && c.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(a.Checks, c => c.Check == "iProperties predloge" && c.Detail.Contains("ERP_koda"));
        Assert.Contains(a.Checks, c => c.Check == "Naziv (D14)");
        Assert.Contains(a.Checks, c => c.Check == "Part Number" && c.Detail.Contains("Staro_ime"));
    }

    [Fact]
    public void Library_templates_other_and_unsaved_locations()
    {
        var (e, _, inspector) = Setup();
        using var __ = e;

        Assert.Equal(CadLocation.Library, inspector.Locate(e.T.Combine("02_Knjižnica", "01_Master_modeli", "30_12_7x99", "000123.ipt")).Location);
        Assert.Equal(CadLocation.Templates, inspector.Locate(e.T.Combine("02_Knjižnica", "02_Templates", "Model_SVAROX.ipt")).Location);
        Assert.Equal(CadLocation.Other, inspector.Locate(@"C:\Drugje\kos.ipt").Location);
        Assert.Equal(CadLocation.Unsaved, inspector.Locate(null).Location);

        // Predloga: Part Number je po zasnovi prazen – brez opozorila.
        var t = inspector.Analyze(Part(e.T.Combine("02_Knjižnica", "02_Templates", "Model_SVAROX.ipt"), "", description: "", slo: ""), null);
        Assert.All(t.Checks, c => Assert.Equal(DiagnosticSeverity.Ok, c.Severity));
    }
}
