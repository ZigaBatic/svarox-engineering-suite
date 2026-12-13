using System.Globalization;

namespace SEM.Calculators;

/// <summary>Vhodno polje kalkulatorja (številska vrednost v navedeni enoti).</summary>
public sealed record CalculatorField(string Key, string Label, string Unit, double Default, string Section = "", double? Min = null, double? Max = null);

/// <summary>Izračunana vrednost.</summary>
public sealed record ResultValue(string Key, string Label, double Value, string Unit, string Section = "", int Decimals = 3)
{
    public string Text => double.IsFinite(Value) ? Value.ToString("N" + Decimals, CultureInfo.CurrentCulture) : "–";
}

/// <summary>Preverjanje (PASS/FAIL) z obrazložitvijo.</summary>
public sealed record ResultCheck(string Key, string Label, bool Pass, string Detail);

public sealed record CalculationResult(IReadOnlyList<ResultValue> Values, IReadOnlyList<ResultCheck> Checks, IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
    public bool AllPass => IsValid && Checks.All(c => c.Pass);

    public static CalculationResult Invalid(params string[] errors) => new([], [], errors);
}

/// <summary>Vrste projektov, v katerih se kalkulator uporablja (D37).</summary>
[Flags]
public enum CalculatorProjectTypes
{
    Development = 1,
    Customer = 2,
    Both = Development | Customer,
}

/// <summary>Kalkulator v registru (koda, verzija, vrsta projekta). Vhodi so lahko seznam števil ali strukturiran dokument.</summary>
public interface ICalculatorInfo
{
    string Code { get; }
    string Name { get; }
    /// <summary>Verzija računske logike – ob spremembi izračuna se poveča; stari rezultati ostanejo (SRS 20).</summary>
    string Version { get; }
    CalculatorProjectTypes ProjectTypes { get; }
    string Description { get; }
}

/// <summary>
/// Računski modul s številskimi vhodi (SRS 20: splošno ogrodje ločeno od specializirane logike). Izračun je čista
/// funkcija vhodov: brez baze, datotek in CAD-a, zato je preverljiv s testi (referenčni primeri).
/// </summary>
public interface ICalculator : ICalculatorInfo
{
    IReadOnlyList<CalculatorField> Fields { get; }
    CalculationResult Calculate(IReadOnlyDictionary<string, double> inputs);
}

public static class CalculatorExtensions
{
    /// <summary>Privzeti vhodi.</summary>
    public static Dictionary<string, double> Defaults(this ICalculator c) => c.Fields.ToDictionary(f => f.Key, f => f.Default);

    /// <summary>Preveri, da so vsi vhodi prisotni, končni in v mejah; manjkajočih ne dopolni (vrednosti se ne izmišljajo).</summary>
    public static List<string> Validate(this ICalculator c, IReadOnlyDictionary<string, double> inputs)
    {
        var errors = new List<string>();
        foreach (var f in c.Fields)
        {
            if (!inputs.TryGetValue(f.Key, out var v)) { errors.Add($"Manjka vhod: {f.Label}."); continue; }
            if (!double.IsFinite(v)) errors.Add($"{f.Label}: vrednost ni število.");
            else if (f.Min is { } min && v < min) errors.Add($"{f.Label}: najmanj {min.ToString(CultureInfo.CurrentCulture)} {f.Unit}.");
            else if (f.Max is { } max && v > max) errors.Add($"{f.Label}: največ {max.ToString(CultureInfo.CurrentCulture)} {f.Unit}.");
        }
        foreach (var k in inputs.Keys.Where(k => c.Fields.All(f => f.Key != k)))
            errors.Add($"Neznan vhod: {k}.");
        return errors;
    }

    public static bool AppliesTo(this ICalculatorInfo c, string projectTypeCode) => projectTypeCode switch
    {
        "DEV" => c.ProjectTypes.HasFlag(CalculatorProjectTypes.Development),
        "CUS" => c.ProjectTypes.HasFlag(CalculatorProjectTypes.Customer),
        _ => false,
    };

    public static string TypeCodes(this CalculatorProjectTypes t) =>
        string.Join(",", new[] { (CalculatorProjectTypes.Development, "DEV"), (CalculatorProjectTypes.Customer, "CUS") }
            .Where(x => t.HasFlag(x.Item1)).Select(x => x.Item2));
}
