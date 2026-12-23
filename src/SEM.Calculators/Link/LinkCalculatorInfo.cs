using System.Globalization;

namespace SEM.Calculators.Link;

/// <summary>Kalkulator geometrije linka (05b, D37–D39) – prenos Excela generic_3D_link_geometry.xlsx V8.38.</summary>
public sealed class LinkCalculatorInfo : ICalculatorInfo
{
    public const string CalculatorCode = "LINK_3D";
    public string Code => CalculatorCode;
    public string Name => "Geometrija linka 3D";
    /// <summary>1.0.0 = računsko enako Excelu V8.38 (referenčni primeri v testih).</summary>
    public string Version => "1.0.0";
    public CalculatorProjectTypes ProjectTypes => CalculatorProjectTypes.Development;
    public string Description => "Koti členov v 6 smereh (TWIST, FAN, BEND) iz kontaktov slot limiter, V-slot in Body-Body; primerjava s strelivnim členom; parametri za CAD; grafi za preverjanje. Izhodišče Excel V8.38 (vhodi se lahko uvozijo iz Excela).";

    /// <summary>Rezultat za zapis izračuna: ključne vrednosti, preverjanja in parametri za CAD.</summary>
    public static StoredResult ToStored(LinkResult r)
    {
        var values = new List<ResultValue>();
        void Add(string key, string label, double? v, string unit, string section, int decimals)
        {
            if (v is { } x && double.IsFinite(x)) values.Add(new(key, label, x, unit, section, decimals));
        }
        foreach (var k in r.Kinematics)
        {
            var c = k.Direction.Code;
            var l = k.Direction.Label;
            Add(c + ".Angle", $"{l} – kot/člen", k.Angle, "°", "Smeri", 4);
            Add(c + ".Radius", $"{l} – polmer", k.Radius, "mm", "Smeri", 3);
            Add(c + ".PivotX", $"{l} – ΔX (vrtišče)", k.DeltaX, "mm", "Smeri", 3);
            Add(c + ".PivotZ", $"{l} – ΔZ (vrtišče)", k.DeltaZ, "mm", "Smeri", 3);
            Add(c + ".Links90", $"{l} – členov / 90°", k.LinksPer90, "", "Smeri", 0);
        }
        foreach (var (name, m) in new[] { ("TIP", r.FanTip), ("BUTT", r.FanButt) })
        {
            Add($"M9.{name}.ChuteRadius", $"FAN {name} – polmer žleba", m.ChuteRadius, "mm", "Strelivni člen", 3);
            Add($"M9.{name}.AmmoMinRadius", $"FAN {name} – min. polmer traku", m.AmmoMinRadius, "mm", "Strelivni člen", 3);
            Add($"M9.{name}.Ratio", $"FAN {name} – razmerje", m.Ratio, "", "Strelivni člen", 4);
        }
        foreach (var g in r.Geometry)
            Add("CAD." + g.Name, g.Name, g.Value, g.Unit, "Parametri za CAD", 4);

        var checks = new List<ResultCheck>();
        foreach (var d in r.Directions)
            checks.Add(new(d.Direction.Code + ".Neutral", d.Direction.Label + " – nevtralna lega", d.Neutral == "FEASIBLE",
                d.Neutral + (d.Angle is { } a ? $"; kot {a.ToString("0.####", CultureInfo.CurrentCulture)}°, omejitev: {d.OuterLimiter}" : $"; {d.OuterLimiter}")));
        foreach (var (name, m) in new[] { ("TIP", r.FanTip), ("BUTT", r.FanButt) })
            if (m.Result != "")
                checks.Add(new($"M9.{name}", $"FAN {name} – žleb ožji od traku", m.Result == "PASS",
                    $"{m.Result}: R žleba {Fmt(m.ChuteRadius)} mm, R traku min {Fmt(m.AmmoMinRadius)} mm"));
        return new(values, checks);
    }

    private static string Fmt(double? v) => v is { } x ? x.ToString("0.###", CultureInfo.CurrentCulture) : "–";
}
