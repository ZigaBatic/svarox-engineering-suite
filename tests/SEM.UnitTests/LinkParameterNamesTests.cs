using SEM.Calculators.Link;
using Xunit;

namespace SEM.UnitTests;

/// <summary>Pomočnik za poimenovanje kot linka (05b-2a, D40) – nevtralne vrednosti.</summary>
public class LinkParameterNamesTests
{
    private static GeometryParameter P(string name, double v) => new(name, v, "mm", "", "");

    [Fact]
    public void Seznam_vsebuje_telo_in_kontakte_do_09()
    {
        Assert.True(LinkParameterNames.IsKnown("Body_H_Z"));
        Assert.True(LinkParameterNames.IsKnown("Thickness"));
        Assert.True(LinkParameterNames.IsKnown("SL09_Lim_Off_Z"));
        Assert.True(LinkParameterNames.IsKnown("VS01_Inner_Dist"));
        Assert.False(LinkParameterNames.IsKnown("SL10_Slot_X"));
        Assert.False(LinkParameterNames.IsKnown("VS01_Slot_X"));
        Assert.Equal(11 + 9 * 11 + 9 * 8, LinkParameterNames.All.Count);
    }

    [Fact]
    public void Predlog_samo_ob_enoličnem_ujemanju()
    {
        var model = new[]
        {
            new ModelDimension("d1", 42.5),   // enolično → Body_H_Z
            new ModelDimension("d2", -13.25), // absolutna vrednost → VS01_Outer_X
            new ModelDimension("d3", 6),      // dve imeni z 6 → brez predloga
            new ModelDimension("d4", 0),      // 0 → brez predloga
            new ModelDimension("d5", 7.75),   // dve koti z isto vrednostjo → brez predloga
            new ModelDimension("d6", 7.75),
            new ModelDimension("d7", 3.3),    // ime že uporabljeno v modelu → brez predloga
            new ModelDimension("d8", 8.311),  // brez ujemanja (8.3)
        };
        var reference = new[]
        {
            P("Body_H_Z", 42.5), P("VS01_Outer_X", 13.25), P("SL01_dY", 6), P("VS01_dY", 6),
            P("SL01_Ref_X", 0), P("Top_W_X", 7.75), P("SL01_Lim_Z", 3.3), P("VS01_Inner_Dist", 8.3), P("Neznano", 99),
        };
        var s = LinkParameterNames.Suggest(model, reference, taken: ["SL01_Lim_Z"]);
        Assert.Equal(2, s.Count);
        Assert.Equal("Body_H_Z", s["d1"]);
        Assert.Equal("VS01_Outer_X", s["d2"]);
    }

    [Fact]
    public void Povezovanje_dovoli_isto_ime_za_vec_kot()
    {
        var model = new[] { new ModelDimension("d5", 7.75), new ModelDimension("d6", -7.75), new ModelDimension("d3", 6) };
        var reference = new[] { P("Top_W_X", 7.75), P("SL01_dY", 6), P("VS01_dY", 6) };
        var s = LinkParameterNames.Suggest(model, reference, taken: [], oneToOne: false);
        Assert.Equal(2, s.Count);
        Assert.Equal("Top_W_X", s["d5"]);
        Assert.Equal("Top_W_X", s["d6"]);
    }

    [Theory]
    [InlineData("17.5 mm", true)]
    [InlineData("0,000 mm", true)]
    [InlineData("-55", true)]
    [InlineData("1.5e1 mm", true)]
    [InlineData("d5 * 2", false)]
    [InlineData("SL01_Ref_Z", false)]
    [InlineData("10 deg", false)]
    public void Konstanten_izraz(string expression, bool constant) =>
        Assert.Equal(constant, LinkParameterNames.IsConstantExpression(expression));

    [Fact]
    public void Preverjanje_povezav()
    {
        var user = new Dictionary<string, double> { ["Thickness"] = 0.5 };
        var errors = LinkParameterNames.ValidateLinks(
        [
            new("d1", 42.5, "42.5 mm", "Body_H_Z"),      // OK
            new("d2", 0.5, "0.5 mm", "Thickness"),       // OK – obstoječi z enako vrednostjo
            new("d3", 0.6, "0.6 mm", "Thickness"),       // drugačna vrednost od obstoječega + skupina
            new("d4", 5, "d1 / 2", "Top_W_X"),           // izraz
            new("d5", 5, "5 mm", "Poljubno"),            // ni v seznamu
            new("d6", 5, "5 mm", "Z_Top"),
            new("d7", 6, "6 mm", "Z_Top"),               // različni vrednosti v skupini
            new("d8", 1, "1 mm", "Body_W_X"),            // ime je že kota v modelu
        ], user, ["d1", "d2", "Body_W_X"]);
        Assert.Contains(errors, e => e.StartsWith("d3:"));
        Assert.Contains(errors, e => e.StartsWith("d4:"));
        Assert.Contains(errors, e => e.StartsWith("d5:"));
        Assert.Contains(errors, e => e.StartsWith("d8:"));
        Assert.Contains(errors, e => e.StartsWith("Z_Top:"));
        Assert.Contains(errors, e => e.StartsWith("Thickness:"));
        Assert.DoesNotContain(errors, e => e.StartsWith("d1:") || e.StartsWith("d2:"));
        Assert.Empty(LinkParameterNames.ValidateLinks([new("d1", 3, "3 mm", "Z_Top"), new("d9", 3, "3,0 mm", "Z_Top")], user, ["d1", "d9"]));
    }

    [Fact]
    public void Shema_vsebuje_kote_za_vse_parametre_iz_izracuna()
    {
        var doc = LinkInputDocument.Example();
        var schematic = LinkSchematic.Build(doc);
        var geometry = LinkCalculation.Geometry(doc.ToInput());
        var names = schematic.Dimensions.Select(d => d.Parameter).ToHashSet();
        Assert.All(geometry, g => Assert.Contains(g.Name, names));
        Assert.All(schematic.Dimensions, d => Assert.True(LinkParameterNames.IsKnown(d.Parameter), d.Parameter));
        // položaji od izhodišča člena: Ref_Z SL02 od 0 do -45, Z_Bottom od 0
        var refZ = schematic.Dimensions.Single(d => d.Parameter == "SL02_Ref_Z");
        Assert.Equal((0.0, -45.0), (refZ.A.V, refZ.B.V));
        Assert.Equal(DimensionDirection.Vertical, refZ.Direction);
        Assert.True(refZ.Overview);
        var zb = schematic.Dimensions.Single(d => d.Parameter == "Z_Bottom");
        Assert.Equal((0.0, -65.0), (zb.A.V, zb.B.V));
        // izmerjena razdalja kote = |vrednost| (razen mer brez geometrije)
        foreach (var d in schematic.Dimensions.Where(d => !d.TextOnly))
        {
            var measured = d.Direction == DimensionDirection.Horizontal ? d.B.H - d.A.H : d.B.V - d.A.V;
            Assert.True(Math.Abs(Math.Abs(measured) - Math.Abs(d.Value)) < 1e-9, $"{d.Parameter}: {measured} ≠ {d.Value}");
        }
        // vrednost kote = parameter iz izračuna
        foreach (var g in geometry) Assert.Equal(g.Value, schematic.Dimensions.First(d => d.Parameter == g.Name).Value);
    }
}
