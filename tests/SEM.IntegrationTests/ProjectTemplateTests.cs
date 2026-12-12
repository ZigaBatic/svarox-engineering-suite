using System.Text;
using Dapper;
using SEM.Core.Configuration;
using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects.Templates;
using SEM.Tests;

namespace SEM.IntegrationTests;

public class ProjectTemplateTests
{
    private static readonly NumberingRules Rules = new("{TypePrefix}{GroupCode}_{Seq:0000}",
        new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "R" }, "{ProjectNumber}-{Title}");

    internal const string Manifest = """
        {
          // komentar je dovoljen
          "Code": "SVAROX_PROJEKT",
          "Name": "Projektna predloga SVAROX",
          "Version": "1.0.0",
          "OnlyFor": { "Customer": [ "06_Porocila" ] },
          "Ipj": { "Development": "02_CAD/Project.ipj", "Customer": "02_CAD/Project.ipj" },
          "Rename": { "03_Podatki/01_Vhodni_podatki/Opis_projekta.docx": "{ProjectNumber}_Opis_projekta.docx" }
        }
        """;

    /// <summary>IPJ v obliki, kot ga zapiše Inventor (UTF-16, schemarevid 14).</summary>
    internal static string Ipj(params (string Type, string Name, string Path)[] paths)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-16\" standalone=\"no\" ?>\n<InventorProject schemarevid=\"14\">\n  <ProjectPaths>\n");
        foreach (var (type, name, path) in paths)
            sb.Append($"    <ProjectPath pathtype=\"{type}\">\n      <PathName>{name}</PathName>\n      <Path>{path}</Path>\n    </ProjectPath>\n");
        return sb.Append("  </ProjectPaths>\n</InventorProject>\n").ToString();
    }

    internal static void WriteIpj(TestFolder t, string name, string content) =>
        File.WriteAllText(t.Combine("02_Knjižnica", "06_Projektna_predloga", "02_CAD", name), content, Encoding.Unicode);

    internal static string TemplateDir(TestFolder t, params string[] parts) => t.Combine(["02_Knjižnica", "06_Projektna_predloga", .. parts]);

    internal static void CreateTemplate(TestFolder t, string? manifest = Manifest)
    {
        t.CreateSvaroxStructure();
        foreach (var d in new[] { "01_Projektno_vodenje", "02_CAD", "03_Podatki/01_Vhodni_podatki", "03_Podatki/02_Izhodni_podatki",
                     "04_Izracuni", "05_Kvaliteta", "06_Porocila/01_Draft", "06_Porocila/02_Released", "06_Porocila/99_Arhiv", "99_Arhiv",
                     "02_CAD/OldVersions" })
            Directory.CreateDirectory(TemplateDir(t, d));
        if (manifest is not null) File.WriteAllText(TemplateDir(t, "template.json"), manifest);
        File.WriteAllText(TemplateDir(t, "03_Podatki", "01_Vhodni_podatki", "Opis_projekta.docx"), "obrazec");
        File.WriteAllText(TemplateDir(t, "02_CAD", "OldVersions", "Project.0001.ipj"), "star");
        File.WriteAllText(TemplateDir(t, "Thumbs.db"), "x");
        WriteIpj(t, "Project.ipj", Ipj(("Workspace", "Workspace", ".")));
    }

    internal static PathResolver Paths(TestFolder t)
    {
        var defaults = ConfigurationLoader.ReadObject(Path.Combine(AppContext.BaseDirectory, "config", "default.json"))!;
        var keys = new Dictionary<string, string?>(new SemConfiguration(defaults, []).TopLevelStrings()) { [PathResolver.StorageRootKey] = t.Path };
        return new PathResolver(keys);
    }

    internal static SqliteDatabaseProvider NewDb(TestFolder t)
    {
        var db = new SqliteDatabaseProvider(t.Combine("Database", "sem.db"));
        new MigrationRunner(db, new EmbeddedMigrationSource(), t.Combine("Database", "Backup")).Migrate("test");
        return db;
    }

    private static TemplateInspection Inspect(TestFolder t, SqliteDatabaseProvider db)
    {
        using var c = db.OpenConnection();
        return new ProjectTemplateService(Paths(t)).Inspect(c);
    }

    private static IEnumerable<DiagnosticItem> Errors(TemplateInspection i) => i.Checks.Where(c => c.Severity == DiagnosticSeverity.Error);
    private static IEnumerable<DiagnosticItem> Warnings(TemplateInspection i) => i.Checks.Where(c => c.Severity == DiagnosticSeverity.Warning);

    [Fact]
    public void Valid_template_passes_and_is_not_yet_registered()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        var i = Inspect(t, NewDb(t));

        Assert.Empty(Errors(i));
        Assert.Empty(Warnings(i));
        Assert.Equal(TemplateRegistrationState.NotRegistered, i.State);
        Assert.True(i.CanCreateProjects);
        Assert.Single(i.Checks, c => c.Check == "IPJ Project.ipj" && c.Detail.StartsWith("Workspace = '.'")); // skupna IPJ preverjena enkrat
        Assert.DoesNotContain(i.Template!.Directories, d => d.Contains("OldVersions"));
        Assert.DoesNotContain(i.Template.Files, f => f.Contains("Thumbs.db") || f == "template.json");
    }

    [Fact]
    public void Copy_plan_for_development_project()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        var tpl = Inspect(t, NewDb(t)).Template!;
        var number = Rules.Format(ProjectKind.Development, "30", 1);
        var plan = tpl.BuildCopyPlan(ProjectKind.Development, number, "R30_0001-12_7_SIDEC_2026");

        Assert.DoesNotContain(plan, p => p.Source.StartsWith("06_Porocila"));
        Assert.Contains(plan, p => p is { IsDirectory: true, Target: "03_Podatki/02_Izhodni_podatki" });
        var files = plan.Where(p => !p.IsDirectory).ToDictionary(p => p.Source, p => p.Target);
        Assert.Equal(2, files.Count);
        Assert.Equal("02_CAD/R30_0001-12_7_SIDEC_2026.ipj", files["02_CAD/Project.ipj"]);
        Assert.Equal("03_Podatki/01_Vhodni_podatki/R30_0001_Opis_projekta.docx", files["03_Podatki/01_Vhodni_podatki/Opis_projekta.docx"]);
        // Mape pred datotekami, starš pred otrokom.
        Assert.True(plan.TakeWhile(p => p.IsDirectory).Count() == plan.Count(p => p.IsDirectory));
        Assert.True(plan.ToList().FindIndex(p => p.Target == "03_Podatki") < plan.ToList().FindIndex(p => p.Target == "03_Podatki/01_Vhodni_podatki"));
    }

    [Fact]
    public void Copy_plan_for_customer_project_includes_reports()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        var tpl = Inspect(t, NewDb(t)).Template!;
        var plan = tpl.BuildCopyPlan(ProjectKind.Customer, Rules.Format(ProjectKind.Customer, "30", 1), "30_0001-Zicna_tovarna");

        Assert.Contains(plan, p => p.Target == "06_Porocila/02_Released");
        Assert.Single(plan, p => p.Source == "02_CAD/Project.ipj");
        Assert.Contains(plan, p => p.Target == "02_CAD/30_0001-Zicna_tovarna.ipj" && p.Source == "02_CAD/Project.ipj");
    }

    [Fact]
    public void Registration_once_then_change_requires_new_version()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        var db = NewDb(t);
        var svc = new ProjectTemplateService(Paths(t));

        string Register()
        {
            using var c = db.OpenConnection();
            using var tx = c.BeginTransaction();
            var r = svc.EnsureRegistered(c, tx, "test");
            Assert.True(r.IsSuccess, r.ToString());
            tx.Commit();
            return r.Value.VersionId;
        }

        var first = Register();
        Assert.Equal(first, Register());
        Assert.Equal(TemplateRegistrationState.Registered, Inspect(t, db).State);
        using (var c = db.OpenConnection())
        {
            var row = c.QuerySingle<(string RootKey, string RelativePath, string Version)>(
                "SELECT RootKey, RelativePath, Version FROM ProjectTemplateVersions WHERE VersionID = @first", new { first });
            Assert.Equal(("ProjectTemplateRoot", "", "1.0.0"), row);
        }

        // OldVersions ne vpliva na vsoto.
        File.WriteAllText(TemplateDir(t, "02_CAD", "OldVersions", "Project.0002.ipj"), "še starejši");
        Assert.Equal(TemplateRegistrationState.Registered, Inspect(t, db).State);

        // Sprememba vsebine brez nove verzije = napaka, ustvarjanje ni mogoče.
        File.WriteAllText(TemplateDir(t, "03_Podatki", "01_Vhodni_podatki", "Opis_projekta.docx"), "nov obrazec");
        var changed = Inspect(t, db);
        Assert.Equal(TemplateRegistrationState.ChangedWithoutNewVersion, changed.State);
        Assert.False(changed.CanCreateProjects);
        using (var c = db.OpenConnection())
        using (var tx = c.BeginTransaction())
            Assert.Equal("TEMPLATE_UNUSABLE", svc.EnsureRegistered(c, tx, "test").Error!.Code);

        // Nova verzija = nov zapis.
        File.WriteAllText(TemplateDir(t, "template.json"), Manifest.Replace("1.0.0", "1.0.1"));
        Assert.Equal(TemplateRegistrationState.NotRegistered, Inspect(t, db).State);
        Assert.NotEqual(first, Register());
        using (var c = db.OpenConnection())
            Assert.Equal(2, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ProjectTemplateVersions"));
    }

    [Fact]
    public void Missing_manifest_is_error()
    {
        using var t = new TestFolder();
        CreateTemplate(t, manifest: null);
        var i = Inspect(t, NewDb(t));
        Assert.Null(i.Template);
        Assert.Contains(Errors(i), e => e.Check == "template.json");
        Assert.False(i.CanCreateProjects);
    }

    [Theory]
    [InlineData("\"Version\": \"1.0.0\"", "\"Version\": \"1.0\"")]                                  // napačna oblika verzije
    [InlineData("\"Version\": \"1.0.0\"", "\"Version\": \"1.0.0.0\"")]
    [InlineData("\"Customer\": [ \"06_Porocila\" ]", "\"Customer\": [ \"07_Ne_obstaja\" ]")]          // OnlyFor kaže na nič
    [InlineData("\"Development\": \"02_CAD/Project.ipj\"", "\"Razvoj\": \"02_CAD/Project.ipj\"")] // neznana vrsta
    [InlineData("\"Development\": \"02_CAD/Project.ipj\", ", "")]                                // IPJ za razvojne manjka
    [InlineData("Opis_projekta.docx\": \"{ProjectNumber}", "Ni_tega.docx\": \"{ProjectNumber}")]      // Rename izvor manjka
    [InlineData("\"{ProjectNumber}_Opis_projekta.docx\"", "\"mapa/{ProjectNumber}.docx\"")]          // Rename v drugo mapo
    [InlineData("\"Code\": \"SVAROX_PROJEKT\",", "\"Code\": \"SVAROX_PROJEKT\", \"Neznano\": 1,")]   // neznano polje
    [InlineData("\"Code\": \"SVAROX_PROJEKT\",", "\"Code\": ,")]                                     // neveljaven JSON
    public void Invalid_manifest_is_error(string find, string replace)
    {
        using var t = new TestFolder();
        Assert.Contains(find, Manifest);
        CreateTemplate(t, Manifest.Replace(find, replace));
        var i = Inspect(t, NewDb(t));
        Assert.NotEmpty(Errors(i));
        Assert.False(i.CanCreateProjects);
    }

    [Fact]
    public void Absolute_path_in_ipj_is_error()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        WriteIpj(t, "Project.ipj", Ipj(("Workspace", "Workspace", @"C:\Users\nekdo\Dropbox\01_Projekti")));
        var i = Inspect(t, NewDb(t));
        Assert.Contains(Errors(i), e => e.Check == "IPJ Project.ipj" && e.Detail.Contains("Absolutna pot"));
    }

    [Fact]
    public void Library_in_ipj_is_warning()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        WriteIpj(t, "Project.ipj", Ipj(("Workspace", "Workspace", "."), ("Library", "Master modeli", @"..\..\..\..\02_Knjižnica\01_Master_modeli")));
        var i = Inspect(t, NewDb(t));

        Assert.Empty(Errors(i));
        Assert.Contains(Warnings(i), w => w.Check == "IPJ Project.ipj" && w.Detail.Contains("Application Options"));
        Assert.True(i.CanCreateProjects); // opozorila ne preprečijo uporabe
    }

    [Fact]
    public void Separate_ipj_per_kind_is_still_supported()
    {
        using var t = new TestFolder();
        CreateTemplate(t, Manifest.Replace("\"Customer\": \"02_CAD/Project.ipj\"", "\"Customer\": \"02_CAD/Project_CUS.ipj\""));
        WriteIpj(t, "Project_CUS.ipj", Ipj(("Workspace", "Workspace", ".")));
        var i = Inspect(t, NewDb(t));
        Assert.Empty(Errors(i));
        var tpl = i.Template!;

        var cus = tpl.BuildCopyPlan(ProjectKind.Customer, Rules.Format(ProjectKind.Customer, "30", 1), "30_0001-X").Where(p => p.Target.EndsWith(".ipj")).ToList();
        var dev = tpl.BuildCopyPlan(ProjectKind.Development, Rules.Format(ProjectKind.Development, "30", 1), "R30_0001-X").Where(p => p.Target.EndsWith(".ipj")).ToList();
        Assert.Equal("02_CAD/Project_CUS.ipj", Assert.Single(cus).Source);
        Assert.Equal("02_CAD/Project.ipj", Assert.Single(dev).Source);
    }

    [Fact]
    public void Unreadable_ipj_is_error()
    {
        using var t = new TestFolder();
        CreateTemplate(t);
        File.WriteAllText(TemplateDir(t, "02_CAD", "Project.ipj"), "to ni xml");
        Assert.Contains(Errors(Inspect(t, NewDb(t))), e => e.Check == "IPJ Project.ipj");
    }

    [Fact]
    public void Ipj_reader_reads_real_inventor_layout()
    {
        using var t = new TestFolder();
        // Izsek obstoječega 30_12_7x99.ipj (UTF-16, prazni elementi, Content Center).
        var file = t.CreateFile("", "real.ipj");
        File.WriteAllText(file, """
            <?xml version="1.0" encoding="utf-16" standalone="no" ?>
            <InventorProject contentcenterguid="lzlqlvfqoau44kstvl2jo5twfa" schemarevid="14">
              <ProjectOptions><ProjectType>None</ProjectType><IncludedProject></IncludedProject></ProjectOptions>
              <ProjectPaths>
                <ProjectPath pathtype="Workspace">
                  <PathName>Workspace</PathName>
                  <Path>.</Path>
                </ProjectPath>
              </ProjectPaths>
              <FolderOptions><DesignDataFolder><UseStylesFolder>Yes</UseStylesFolder></DesignDataFolder></FolderOptions>
            </InventorProject>
            """, Encoding.Unicode);
        Assert.Equal([new IpjPath("Workspace", "Workspace", ".")], IpjInspector.ReadPaths(file));
    }
}
