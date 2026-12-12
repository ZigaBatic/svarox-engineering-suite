using System.Text.Json.Nodes;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Tests;

namespace SEM.UnitTests;

public class ConfigurationTests
{
    private static string DefaultConfig => Path.Combine(AppContext.BaseDirectory, "config", "default.json");

    [Fact]
    public void Default_config_has_no_user_path()
    {
        using var t = new TestFolder();
        var cfg = new ConfigurationLoader(DefaultConfig, new SemLocations(t.Combine("local"))).Load();
        Assert.Null(cfg.StorageRoot); // SRS: uporabniških poti ne kopiraj slepo
        Assert.Equal("{TypePrefix}{GroupCode}_{Seq:0000}", cfg.GetString("Numbering.ProjectNumberPattern"));
        Assert.Equal("R", cfg.GetString("Numbering.TypePrefix.Development"));
    }

    [Fact]
    public void Layers_merge_in_order_user_machine_central_default()
    {
        using var t = new TestFolder();
        t.CreateSvaroxStructure();
        var loc = new SemLocations(t.Combine("local"));
        t.CreateFile($$"""{ "StorageRoot": {{JsonValue.Create(t.Path).ToJsonString()}}, "InventorVersion": "machine" }""", "local", "Configuration", "machine.json");
        t.CreateFile("""{ "InventorVersion": "user" }""", "local", "Configuration", "user.json");
        t.CreateFile("""{ "InventorVersion": "central", "Company": { "Ncage": "TEST1" }, "LogRetentionDays": 60 }""",
            "02_Knjižnica", "08_Engineering_Manager", "02_Configuration", "central.json");

        var cfg = new ConfigurationLoader(DefaultConfig, loc).Load();

        Assert.Equal("user", cfg.GetString("InventorVersion"));
        Assert.Equal("TEST1", cfg.GetString("Company.Ncage"));       // iz centralne plasti
        Assert.Equal(60, cfg.LogRetentionDays);
        Assert.Equal("R", cfg.GetString("Numbering.TypePrefix.Development")); // globoko združevanje ohrani privzeto
        Assert.True(cfg.Sources.Single(s => s.Layer == ConfigLayer.Central).Loaded);
    }

    [Fact]
    public void Invalid_json_is_reported_with_file_name()
    {
        using var t = new TestFolder();
        var loc = new SemLocations(t.Combine("local"));
        t.CreateFile("{ to ni json", "local", "Configuration", "user.json");
        var ex = Assert.Throws<ConfigurationException>(() => new ConfigurationLoader(DefaultConfig, loc).Load());
        Assert.Contains("user.json", ex.Message);
    }

    [Fact]
    public void Store_backs_up_before_overwrite_and_keeps_other_keys()
    {
        using var t = new TestFolder();
        var loc = new SemLocations(t.Combine("local"));
        var store = new ConfigurationStore(loc);

        Assert.Null(store.SetMachineValue("StorageRoot", JsonValue.Create("C:\\A")));     // prej ni datoteke
        store.SetMachineValue("InventorVersion", JsonValue.Create("2027"));
        var backup = store.SetMachineValue("StorageRoot", JsonValue.Create("C:\\Š B"));

        Assert.NotNull(backup);
        Assert.True(File.Exists(backup));
        var saved = ConfigurationLoader.ReadObject(loc.MachineConfigFile)!;
        Assert.Equal("C:\\Š B", saved["StorageRoot"]!.GetValue<string>());
        Assert.Equal("2027", saved["InventorVersion"]!.GetValue<string>());
        Assert.Contains("Š B", File.ReadAllText(loc.MachineConfigFile)); // šumniki berljivi, ne \u0160
        Assert.False(File.Exists(loc.MachineConfigFile + ".tmp"));
    }
}

public class PathResolverTests
{
    private static PathResolver Resolver(string storageRoot, Dictionary<string, string?>? extra = null)
    {
        var keys = new Dictionary<string, string?>
        {
            ["StorageRoot"] = storageRoot,
            ["ProjectsRoot"] = "01_Projekti",
            ["DevelopmentProjectsRoot"] = "{ProjectsRoot}\\01_Razvojni projekti\\{GroupFolder}",
            ["LibraryRoot"] = "02_Knjižnica",
            ["MasterModelsRoot"] = "{LibraryRoot}\\01_Master_modeli",
            ["LogsRoot"] = "%TESTLOCAL%\\Logs",
        };
        foreach (var (k, v) in extra ?? []) keys[k] = v;
        return new PathResolver(keys, name => name == "TESTLOCAL" ? Path.Combine(Path.GetTempPath(), "sem local") : null);
    }

    [Fact]
    public void Resolves_nested_keys_relative_to_storage_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "01_Svarox Defence");
        var r = Resolver(root);
        Assert.Equal(Path.Combine(root, "02_Knjižnica", "01_Master_modeli"), r.ResolveKey("MasterModelsRoot"));
    }

    [Fact]
    public void Expands_environment_variables_to_absolute_path()
    {
        var r = Resolver(Path.GetTempPath());
        Assert.Equal(Path.Combine(Path.GetTempPath(), "sem local", "Logs"), r.ResolveKey("LogsRoot"));
    }

    [Fact]
    public void Runtime_variables_fill_project_placeholders()
    {
        var root = Path.Combine(Path.GetTempPath(), "S");
        var r = Resolver(root);
        var p = r.ResolveKey("DevelopmentProjectsRoot", new Dictionary<string, string> { ["GroupFolder"] = "30_12_7x99" });
        Assert.Equal(Path.Combine(root, "01_Projekti", "01_Razvojni projekti", "30_12_7x99"), p);
        Assert.Throws<PathResolutionException>(() => r.ResolveKey("DevelopmentProjectsRoot"));
    }

    [Fact]
    public void Missing_storage_root_gives_clear_error()
    {
        var ex = Assert.Throws<PathResolutionException>(() => Resolver(null!).ResolveKey("MasterModelsRoot"));
        Assert.Contains("StorageRoot", ex.Message);
    }

    [Fact]
    public void Cycle_is_detected()
    {
        var r = Resolver(Path.GetTempPath(), new() { ["ARoot"] = "{BRoot}", ["BRoot"] = "{ARoot}" });
        Assert.Throws<PathResolutionException>(() => r.ResolveKey("ARoot"));
    }

    [Fact]
    public void Relativize_picks_most_specific_root_and_round_trips()
    {
        var root = Path.Combine(Path.GetTempPath(), "01_Svarox Defence");
        var r = Resolver(root);
        var file = Path.Combine(root, "02_Knjižnica", "01_Master_modeli", "30", "000123.ipt");

        var rel = r.Relativize(file);

        Assert.NotNull(rel);
        Assert.Equal("MasterModelsRoot", rel.Value.RootKey);
        Assert.Equal("30/000123.ipt", rel.Value.RelativePath);
        Assert.Equal(file, r.Resolve(rel.Value.RootKey, rel.Value.RelativePath));
    }

    [Fact]
    public void Relativize_returns_null_outside_known_roots()
    {
        var r = Resolver(Path.Combine(Path.GetTempPath(), "S"));
        Assert.Null(r.Relativize(Path.Combine(Path.GetTempPath(), "drugje", "x.ipt")));
    }

    [Fact]
    public void Prefix_of_folder_name_is_not_treated_as_parent()
    {
        var root = Path.Combine(Path.GetTempPath(), "S");
        Assert.False(PathResolver.IsSameOrUnder(Path.Combine(root, "01_Projekti_stari"), Path.Combine(root, "01_Projekti")));
    }

    [Fact]
    public void Moving_storage_root_changes_only_absolute_paths()
    {
        // Premik osnovne lokacije: isti zapis v bazi (RootKey + RelativePath) kaže na novo mesto.
        var oldRoot = Path.Combine(Path.GetTempPath(), "Dropbox", "01_Svarox Defence");
        var newRoot = Path.Combine(Path.GetTempPath(), "Strežnik", "SVAROX");
        var stored = Resolver(oldRoot).Relativize(Path.Combine(oldRoot, "02_Knjižnica", "01_Master_modeli", "30", "000001.ipt"))!.Value;

        var moved = Resolver(newRoot).Resolve(stored.RootKey, stored.RelativePath);

        Assert.Equal(Path.Combine(newRoot, "02_Knjižnica", "01_Master_modeli", "30", "000001.ipt"), moved);
    }
}

public class StartupValidatorTests
{
    private static string DefaultConfig => Path.Combine(AppContext.BaseDirectory, "config", "default.json");

    [Fact]
    public void Reports_missing_storage_root_as_error_without_creating_anything()
    {
        using var t = new TestFolder();
        var cfg = new ConfigurationLoader(DefaultConfig, new SemLocations(t.Combine("local"))).Load();
        var items = new StartupValidator(cfg, new PathResolver(cfg)).Run();
        Assert.Single(items);
        Assert.Equal(DiagnosticSeverity.Error, items[0].Severity);
        Assert.False(Directory.Exists(t.Combine("local")));
    }

    [Fact]
    public void Complete_structure_has_no_errors()
    {
        using var t = new TestFolder();
        t.CreateSvaroxStructure();
        var loc = new SemLocations(t.Combine("local"));
        new ConfigurationStore(loc).SetMachineValue("StorageRoot", JsonValue.Create(t.Path));
        var cfg = new ConfigurationLoader(DefaultConfig, loc).Load();

        var items = new StartupValidator(cfg, new PathResolver(cfg)).Run();

        Assert.DoesNotContain(items, i => i.Severity == DiagnosticSeverity.Error);
        Assert.Contains(items, i => i.Check == "SVAROX_Materials.adsklib" && i.Severity == DiagnosticSeverity.Ok);
        Assert.Contains(items, i => i.Check == "CalculatorRoot" && i.Severity == DiagnosticSeverity.Warning); // še ne obstaja
    }

    [Fact]
    public void Missing_template_is_error()
    {
        using var t = new TestFolder();
        t.CreateSvaroxStructure();
        File.Delete(t.Combine("02_Knjižnica", "02_Templates", "Drawing_SVAROX.idw"));
        var loc = new SemLocations(t.Combine("local"));
        new ConfigurationStore(loc).SetMachineValue("StorageRoot", JsonValue.Create(t.Path));
        var cfg = new ConfigurationLoader(DefaultConfig, loc).Load();

        var items = new StartupValidator(cfg, new PathResolver(cfg)).Run();

        Assert.Contains(items, i => i.Check == "Drawing_SVAROX.idw" && i.Severity == DiagnosticSeverity.Error);
    }
}

public class ResultTests
{
    [Fact]
    public void Failure_carries_code_and_message()
    {
        var r = Result.Failure<int>("X", "sporočilo");
        Assert.True(r.IsFailure);
        Assert.Equal("X: sporočilo", r.ToString());
    }
}
