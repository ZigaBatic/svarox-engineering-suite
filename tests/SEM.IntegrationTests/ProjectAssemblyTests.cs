using SEM.Core.Configuration;
using SEM.Domain.Projects;
using SEM.Projects;
using SEM.Database;
using static SEM.IntegrationTests.ProjectTemplateTests;

namespace SEM.IntegrationTests;

/// <summary>Sestav projekta iz predloge (D36).</summary>
public class ProjectAssemblyTests
{
    internal const string AssemblyManifest = """
        {
          "Code": "SVAROX_PROJEKT",
          "Version": "1.1.0",
          "OnlyFor": { "Customer": [ "06_Porocila" ] },
          "Ipj": { "Development": "02_CAD/Project.ipj", "Customer": "02_CAD/Project.ipj" },
          "Rename": { "03_Podatki/01_Vhodni_podatki/Opis_projekta.docx": "{ProjectNumber}_Opis_projekta.docx" },
          "Assembly": {
            "Template": "Assembly_SVAROX.iam",
            "Folder": "02_CAD",
            "Main": { "Number": "00_00_00", "Description_SLO": "Glavni sestav", "Description_ENG": "Master assembly" },
            "Chute": {
              "Number": "{C}_00_00", "Description_SLO": "Chute {N}", "Description_ENG": "Chute {N}",
              "Children": [
                { "Number": "{C}_01_00", "Description_SLO": "Končni link – ammobox", "Description_ENG": "End link – ammo box side" },
                { "Number": "{C}_02_00", "Description_SLO": "Sredinski link", "Description_ENG": "Middle link" },
                { "Number": "{C}_03_00", "Description_SLO": "Končni link – orožje", "Description_ENG": "End link – weapon side" }
              ]
            }
          }
        }
        """;

    private sealed class Ctx : IDisposable
    {
        public Ctx(string? manifest = AssemblyManifest)
        {
            if (manifest is not null) File.WriteAllText(TemplateDir(Env.T, "template.json"), manifest);
            var defaults = ConfigurationLoader.ReadObject(Path.Combine(AppContext.BaseDirectory, "config", "default.json"))!;
            Projects = new ProjectOpenService(Paths(Env.T), Env.Db);
            Service = new ProjectAssemblyService(new SemConfiguration(defaults, []), Paths(Env.T), Projects, new SqliteAuditTrail(Env.Db, () => null));
        }

        public ProjectCreationTests.Env Env { get; } = new();
        public ProjectOpenService Projects { get; }
        public ProjectAssemblyService Service { get; }

        public string Create(ProjectKind kind, string group) =>
            Env.Service().Create(kind == ProjectKind.Development
                ? new ProjectCreationRequest(kind, group, Title: "Sestav")
                : new ProjectCreationRequest(kind, group, NewCustomer: new NewCustomer("Stranka", "Slovenija", "Kontakt")), "test").Value!.ProjectId;

        public void Dispose() => Env.Dispose();
    }

    /// <summary>Nadomestek Add-Ina: zapiše datoteke v danem vrstnem redu.</summary>
    private sealed class Writer(int failAfter = int.MaxValue) : IAssemblyCadWriter
    {
        public List<AssemblyNode> Created { get; } = [];

        public void Create(string templateFile, IReadOnlyList<AssemblyNode> bottomUp)
        {
            Assert.True(File.Exists(templateFile));
            foreach (var n in bottomUp)
            {
                if (Created.Count == failAfter) throw new InvalidOperationException("Inventor napaka");
                Assert.All(n.Children, c => Assert.True(File.Exists(c.File), "podsestav mora obstajati pred nadrejenim"));
                File.WriteAllText(n.File, n.PartNumber);
                Created.Add(n);
            }
        }
    }

    [Fact]
    public void Development_project_gets_master_one_chute_and_three_links()
    {
        using var x = new Ctx();
        var id = x.Create(ProjectKind.Development, "30");
        var plan = x.Service.Prepare(id)!;
        Assert.True(plan.CanCreate, string.Join("; ", plan.Errors));
        Assert.Equal(1, plan.Chutes);
        Assert.Equal(["R30_0001-01_01_00", "R30_0001-01_02_00", "R30_0001-01_03_00", "R30_0001-01_00_00", "R30_0001-00_00_00"],
            plan.BottomUp.Select(n => n.PartNumber));
        var chute = plan.Main!.Children.Single();
        Assert.Equal(("Chute 1", "Chute 1"), (chute.DescriptionSlo, chute.DescriptionEng));
        Assert.Equal("Sredinski link", chute.Children[1].DescriptionSlo);

        var folder = x.Projects.ProjectFolder(x.Projects.Projects(true).Single())!;
        Assert.Equal(Path.Combine(folder, "02_CAD", "R30_0001-00_00_00.iam"), plan.Main.File);
        Assert.Equal(plan.Main.File, x.Service.MainAssemblyFile(plan.Project));

        var r = x.Service.Create(plan, new Writer(), "test");
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.All(plan.BottomUp, n => Assert.True(File.Exists(n.File)));
        Assert.Equal(1, x.Env.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'PROJECT_ASSEMBLY_CREATE' AND Result = 'OK'"));

        // Ponovno: nič se ne prepiše.
        var again = x.Service.Prepare(id)!;
        Assert.False(again.CanCreate);
        Assert.Contains(again.Errors, e => e.Contains("že obstaja"));
        Assert.Equal("ASSEMBLY_BLOCKED", x.Service.Create(again, new Writer(), "test").Error!.Code);
    }

    [Fact]
    public void Dual_feed_development_project_gets_two_chutes()
    {
        using var x = new Ctx();
        var plan = x.Service.Prepare(x.Create(ProjectKind.Development, "70"))!;
        Assert.Equal(2, plan.Chutes);
        Assert.Equal(["R70_0001-01_00_00", "R70_0001-02_00_00"], plan.Main!.Children.Select(c => c.PartNumber));
        Assert.Equal("R70_0001-02_03_00", plan.Main.Children[1].Children[2].PartNumber);
        Assert.Equal(9, plan.BottomUp.Count);
    }

    [Fact]
    public void Customer_project_uses_entered_number_of_chutes()
    {
        using var x = new Ctx();
        var id = x.Create(ProjectKind.Customer, "30");
        Assert.Equal(1, x.Service.Prepare(id)!.Chutes);
        var plan = x.Service.Prepare(id, chutes: 3)!;
        Assert.Equal(["30_0001-01_00_00", "30_0001-02_00_00", "30_0001-03_00_00"], plan.Main!.Children.Select(c => c.PartNumber));
        Assert.False(x.Service.Prepare(id, chutes: 0)!.CanCreate);
    }

    [Fact]
    public void Failure_removes_created_files()
    {
        using var x = new Ctx();
        var plan = x.Service.Prepare(x.Create(ProjectKind.Development, "30"))!;
        var r = x.Service.Create(plan, new Writer(failAfter: 3), "test");
        Assert.Equal("ASSEMBLY_FAILED", r.Error!.Code);
        Assert.All(plan.BottomUp, n => Assert.False(File.Exists(n.File)));
        Assert.Equal(1, x.Env.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'PROJECT_ASSEMBLY_CREATE' AND Result = 'FAILED'"));
    }

    [Fact]
    public void Template_without_assembly_section_is_reported()
    {
        using var x = new Ctx(manifest: null);
        var plan = x.Service.Prepare(x.Create(ProjectKind.Development, "30"))!;
        Assert.False(plan.CanCreate);
        Assert.Contains(plan.Errors, e => e.Contains("Assembly"));
        Assert.Null(x.Service.MainAssemblyFile(plan.Project));
    }

    [Fact]
    public void Invalid_assembly_numbers_make_template_unusable()
    {
        using var t = new SEM.Tests.TestFolder();
        CreateTemplate(t, AssemblyManifest.Replace("\"{C}_02_00\"", "\"{C}_2_00\""));
        var template = SEM.Projects.Templates.ProjectTemplate.Load(TemplateDir(t), out var checks)!;
        Assert.False(template.IsUsable);
        Assert.Contains(checks, c => c.Check == "Assembly" && c.Detail.Contains("{C}_2_00"));
    }
}
