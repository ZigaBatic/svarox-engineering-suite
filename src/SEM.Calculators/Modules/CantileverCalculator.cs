namespace SEM.Calculators.Modules;

/// <summary>
/// Nevtralni testni primer ogrodja (SRS 20, D38): upogib konzole s točkovno silo na koncu.
/// δ = F·L³ / (3·E·I), M = F·L, σ = M / W. Ni povezan z izdelki SVAROX.
/// </summary>
public sealed class CantileverCalculator : ICalculator
{
    public string Code => "NEUTRAL_CANTILEVER";
    public string Name => "Upogib konzole (testni primer)";
    public string Version => "1.0.0";
    public CalculatorProjectTypes ProjectTypes => CalculatorProjectTypes.Both;
    public string Description => "Nevtralni primer za preizkus ogrodja: konzola dolžine L s silo F na prostem koncu.";

    public IReadOnlyList<CalculatorField> Fields { get; } =
    [
        new("F", "Sila na koncu", "N", 100, "Obremenitev", Min: 0),
        new("L", "Dolžina konzole", "mm", 200, "Geometrija", Min: 0.001),
        new("I", "Vztrajnostni moment prereza", "mm⁴", 20000, "Geometrija", Min: 0.001),
        new("W", "Odpornostni moment prereza", "mm³", 2000, "Geometrija", Min: 0.001),
        new("E", "Modul elastičnosti", "MPa", 210000, "Material", Min: 0.001),
        new("SigmaAllow", "Dopustna napetost", "MPa", 160, "Material", Min: 0.001),
        new("DeflAllow", "Dopusten poves", "mm", 1, "Merila", Min: 0),
    ];

    public CalculationResult Calculate(IReadOnlyDictionary<string, double> x)
    {
        var errors = this.Validate(x);
        if (errors.Count > 0) return CalculationResult.Invalid([.. errors]);
        double f = x["F"], l = x["L"], i = x["I"], w = x["W"], e = x["E"];
        var deflection = f * Math.Pow(l, 3) / (3 * e * i);
        var moment = f * l;
        var stress = moment / w;
        return new(
            [
                new("Deflection", "Poves na koncu", deflection, "mm", "Rezultati", 4),
                new("Moment", "Upogibni moment v vpetju", moment, "N·mm", "Rezultati", 1),
                new("Stress", "Upogibna napetost", stress, "MPa", "Rezultati", 2),
            ],
            [
                new("DeflectionCheck", "Poves", deflection <= x["DeflAllow"], $"{deflection:0.####} mm ≤ {x["DeflAllow"]:0.####} mm"),
                new("StressCheck", "Napetost", stress <= x["SigmaAllow"], $"{stress:0.##} MPa ≤ {x["SigmaAllow"]:0.##} MPa"),
            ],
            []);
    }
}
