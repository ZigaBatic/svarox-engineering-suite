using SEM.Calculators;
using SEM.Calculators.Modules;

namespace SEM.UnitTests;

public class CalculatorTests
{
    [Fact]
    public void Cantilever_matches_hand_calculation()
    {
        var calc = new CantileverCalculator();
        var r = calc.Calculate(calc.Defaults());
        Assert.True(r.IsValid);
        // δ = 100·200³ / (3·210000·20000) = 0,0634920… mm; M = 20000 N·mm; σ = 10 MPa
        Assert.Equal(0.063492063, r.Values.Single(v => v.Key == "Deflection").Value, 8);
        Assert.Equal(20000, r.Values.Single(v => v.Key == "Moment").Value, 9);
        Assert.Equal(10, r.Values.Single(v => v.Key == "Stress").Value, 9);
        Assert.True(r.AllPass);

        var heavy = calc.Defaults();
        heavy["F"] = 2000;
        var r2 = calc.Calculate(heavy);
        Assert.False(r2.AllPass);
        Assert.False(r2.Checks.Single(c => c.Key == "DeflectionCheck").Pass);
    }

    [Fact]
    public void Missing_or_invalid_inputs_are_rejected_not_filled_in()
    {
        var calc = new CantileverCalculator();
        var inputs = calc.Defaults();
        inputs.Remove("E");
        inputs["L"] = -5;
        inputs["X"] = 1;
        var r = calc.Calculate(inputs);
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains("Modul elastičnosti"));
        Assert.Contains(r.Errors, e => e.Contains("Dolžina konzole"));
        Assert.Contains(r.Errors, e => e.Contains("Neznan vhod: X"));
        Assert.Empty(r.Values);
    }

    [Fact]
    public void Project_type_filter()
    {
        Assert.Equal("DEV,CUS", CalculatorProjectTypes.Both.TypeCodes());
        Assert.True(new CantileverCalculator().AppliesTo("CUS"));
        Assert.False(new CantileverCalculator().AppliesTo("XYZ"));
    }
}
