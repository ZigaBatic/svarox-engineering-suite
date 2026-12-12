using SEM.Core;
using SEM.Core.Configuration;
using SEM.Domain.Projects;
using SEM.Tests;

namespace SEM.UnitTests;

public class FolderNameSanitizerTests
{
    [Theory]
    [InlineData("Žična tovarna d.o.o.", "Zicna_tovarna_doo")]          // primer iz D25
    [InlineData("ČŠŽ čšž Ćć Đđ", "CSZ_csz_Cc_Dd")]
    [InlineData("12_7 SIDEC 2026", "12_7_SIDEC_2026")]
    [InlineData("  Chute  -  M2  ", "Chute_M2")]                     // presledki in vezaj → en '_'
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "abcdefghij")]             // prepovedani znaki
    [InlineData("Société Générale", "Societe_Generale")]             // ostali diakritiki
    [InlineData("Müller & Söhne GmbH.", "Muller_Sohne_GmbH")]
    [InlineData("___x___", "x")]
    [InlineData("Ölwerk 3", "Olwerk_3")]
    public void Sanitize_follows_D25(string input, string expected)
    {
        var r = FolderNameSanitizer.Sanitize(input);
        Assert.True(r.IsSuccess, r.ToString());
        Assert.Equal(expected, r.Value);
        Assert.True(FolderNameSanitizer.IsValid(r.Value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("中文")]
    public void Sanitize_rejects_empty_result(string? input)
    {
        var r = FolderNameSanitizer.Sanitize(input);
        Assert.True(r.IsFailure);
    }

    [Fact]
    public void Sanitize_truncates_without_trailing_underscore()
    {
        var r = FolderNameSanitizer.Sanitize("Abcdefghi jklmnop", maxLength: 10);
        Assert.Equal("Abcdefghi", r.Value); // »Abcdefghi_« → brez '_' na koncu
        Assert.Equal("Abcdefghij", FolderNameSanitizer.Sanitize("Abcdefghijklmnop", 10).Value);
    }

    [Theory]
    [InlineData("Zicna_tovarna", true)]
    [InlineData("Zicna tovarna", false)]
    [InlineData("_x", false)]
    [InlineData("a__b", false)]
    [InlineData("Žica", false)]
    [InlineData("", false)]
    public void IsValid_checks_manual_entry(string value, bool expected) =>
        Assert.Equal(expected, FolderNameSanitizer.IsValid(value));
}

public class NumberingRulesTests
{
    private static NumberingRules Default()
    {
        using var t = new TestFolder();
        var cfg = new ConfigurationLoader(Path.Combine(AppContext.BaseDirectory, "config", "default.json"), new SemLocations(t.Combine("local"))).Load();
        return NumberingRules.FromConfiguration(cfg);
    }

    [Fact]
    public void Default_config_gives_D1_numbers()
    {
        var rules = Default();
        Assert.Equal("30_0001", rules.Format(ProjectKind.Customer, "30", 1).Value);
        Assert.Equal("R30_0001", rules.Format(ProjectKind.Development, "30", 1).Value);
        Assert.Equal("R10_0123", rules.Format(ProjectKind.Development, "10", 123).Value);
        Assert.Equal("80_12345", rules.Format(ProjectKind.Customer, "80", 12345).Value); // prekoračitev 4 mest ne odreže
        Assert.Equal(40, rules.FolderTitleMaxLength);
    }

    [Theory]
    [InlineData("30_0001", ProjectKind.Customer, "30", 1)]
    [InlineData("R30_0001", ProjectKind.Development, "30", 1)]
    [InlineData(" R70_0042 ", ProjectKind.Development, "70", 42)]
    [InlineData("10_10000", ProjectKind.Customer, "10", 10000)]
    public void Parse_roundtrip(string text, ProjectKind kind, string group, int seq)
    {
        var r = Default().Parse(text);
        Assert.True(r.IsSuccess, r.ToString());
        Assert.Equal(new ProjectNumber(kind, group, seq, text.Trim()), r.Value);
    }

    [Theory]
    [InlineData("30-0001")]     // SRS predlog, ne velja (D1, O-9)
    [InlineData("R30-0001")]
    [InlineData("X30_0001")]
    [InlineData("30_001")]
    [InlineData("30_0000")]
    [InlineData("30_0001-Nammo")]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_rejects_invalid(string? text) => Assert.True(Default().Parse(text).IsFailure);

    [Fact]
    public void Folder_name_uses_dash_and_D25()
    {
        var rules = Default();
        Assert.Equal("30_0001-Zicna_tovarna_doo", rules.FolderName(rules.Format(ProjectKind.Customer, "30", 1), "Žična tovarna d.o.o.").Value);
        Assert.Equal("R30_0001-12_7_SIDEC_2026", rules.FolderName(rules.Format(ProjectKind.Development, "30", 1), "12_7 SIDEC 2026").Value);
        Assert.True(rules.FolderName(rules.Format(ProjectKind.Customer, "30", 1), " . ").IsFailure);
    }

    [Fact]
    public void Pattern_is_configurable()
    {
        var rules = new NumberingRules("P{TypePrefix}{GroupCode}.{Seq:000}",
            new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "K", [ProjectKind.Development] = "D" }, "{Title} ({ProjectNumber})");
        var n = rules.Format(ProjectKind.Customer, "20", 7);
        Assert.Equal("PK20.007", n.Value);
        Assert.Equal(n, rules.Parse("PK20.007").Value);
        Assert.Equal("Test (PK20.007)", rules.FolderName(n, "Test").Value);
    }

    [Theory]
    [InlineData("{TypePrefix}{GroupCode}_{Seq}")]          // brez formata
    [InlineData("{TypePrefix}{GroupCode}_{Seq:00x0}")]
    [InlineData("{TypePrefix}_{Seq:0000}")]               // brez skupine
    [InlineData("{GroupCode}_{Seq:0000}")]                // brez predpone
    [InlineData("{TypePrefix}{GroupCode}_{Seq:00}{Seq:00}")]
    [InlineData("{TypePrefix}{GroupCode}_{Year}_{Seq:0000}")]
    public void Invalid_pattern_is_configuration_error(string pattern) =>
        Assert.Throws<ConfigurationException>(() => new NumberingRules(pattern,
            new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "R" }, "{ProjectNumber}-{Title}"));

    [Fact]
    public void Equal_prefixes_are_rejected() =>
        Assert.Throws<ConfigurationException>(() => new NumberingRules("{TypePrefix}{GroupCode}_{Seq:0000}",
            new Dictionary<ProjectKind, string> { [ProjectKind.Customer] = "", [ProjectKind.Development] = "" }, "{ProjectNumber}-{Title}"));
}
