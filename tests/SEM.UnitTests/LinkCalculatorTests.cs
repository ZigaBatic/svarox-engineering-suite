using System.Globalization;
using System.Text.Json;
using SEM.Calculators.Link;

namespace SEM.UnitTests;

/// <summary>
/// Kalkulator linka (05b, D38) proti Excelu V8.38: vhodi v LinkReference/cases, Excelovi rezultati v LinkReference/expected
/// (ustvari jih tools/Export-LinkReference.ps1 na kopiji delovnega zvezka). Dogovorjena meja je 0,01° / 0,01 mm;
/// test zahteva strožje ujemanje (1e-9 relativno), da odkrije tudi napačno vejo, ki bi po naključju padla v mejo.
/// </summary>
public class LinkCalculatorTests
{
    private const double Tolerance = 1e-9;
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "LinkReference");

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(Root, "cases"), "*.json").Order())
            data.Add(Path.GetFileNameWithoutExtension(f));
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Matches_excel_reference(string name)
    {
        var doc = LinkInputDocument.Parse(File.ReadAllText(Path.Combine(Root, "cases", name + ".json")));
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "expected", name + ".json")));
        var e = expected.RootElement;
        Assert.StartsWith("iLogic Export — V8.38", e.GetProperty("Workbook").GetString());

        var r = LinkCalculation.Run(doc.ToInput());
        var errors = new List<string>();

        var solver = Rows(e, "Solver");
        var selection = Rows(e, "Selection");
        for (int n = 0; n < 6; n++)
        {
            var d = r.Directions[n];
            var p = $"{d.Direction.Code} Solver";
            Text(errors, p + " smer", solver[n][0], d.Direction.Label);
            Num(errors, p + " slot inner", solver[n][1], d.SlotInner);
            Num(errors, p + " slot outer", solver[n][2], d.SlotOuter);
            Num(errors, p + " overall inner", solver[n][3], d.OverallInner);
            Num(errors, p + " overall outer", solver[n][4], d.OverallOuter);
            Text(errors, p + " limiter", solver[n][5], d.OuterLimiter);
            Text(errors, p + " neutral", solver[n][6], d.Neutral);
            double?[] sel = [d.XbMin, d.XbMax, d.ZbMin, d.ZbMax, d.PivotX, d.PivotZ];
            for (int c = 0; c < 6; c++) Num(errors, $"{d.Direction.Code} izbor AS:AX[{c}]", selection[n][c], sel[c]);
        }

        var kin = Rows(e, "Kinematics");
        for (int n = 0; n < 6; n++)
        {
            var k = r.Kinematics[n];
            var p = $"{k.Direction.Code} Kinematika";
            Text(errors, p + " smer", kin[n][0], k.Direction.Label);
            Text(errors, p + " limiter", kin[n][16], k.OuterLimiter);
            Text(errors, p + " neutral", kin[n][17], k.Neutral);
            if (IsBlank(kin[n][2]))
            {
                // Smer brez izvedljivega kota: Excel izpiše konstante (npr. ΔY = 0, Check Y = W/2); C# namerno vrne prazno.
                if (k.Angle is not null || k.Radius is not null || k.CheckY is not null) errors.Add($"{p}: Excel brez kota, C# ima vrednosti");
                continue;
            }
            Text(errors, p + " gibanje", kin[n][1], k.Motion);
            double?[] values = [k.Angle, k.Radius, k.DeltaX, k.DeltaY, k.DeltaZ, k.AxialAdvance, k.Chord, k.CenterX, k.CenterY, k.CenterZ, k.PitchPer360,
                k.LinksPer90, k.LinksPer180, k.LinksPer360];
            for (int c = 0; c < values.Length; c++) Num(errors, $"{p} stolpec {(char)('C' + c)}", kin[n][2 + c], values[c]);
            double?[] tail = [k.CentralAngleFromChord, k.AngleCheck, k.CheckX, k.CheckY, k.CheckZ];
            for (int c = 0; c < tail.Length; c++) Num(errors, $"{p} stolpec {(char)('S' + c)}", kin[n][18 + c], tail[c]);
        }

        var m9 = Rows(e, "M9");
        foreach (var (col, m) in new[] { (0, r.FanTip), (1, r.FanButt) })
        {
            var p = col == 0 ? "M9 TIP" : "M9 BUTT";
            double?[] values = [m.ChuteAngle, m.ChuteRadius, m.AmmoMaxAngle, m.AmmoMinRadius, m.EquivalentAngle, m.AngleMargin, m.Ratio, m.RadiusReserve];
            for (int row = 0; row < values.Length; row++) Num(errors, $"{p} vrstica {32 + row}", m9[row][col], values[row]);
            Text(errors, p + " rezultat", m9[8][col], m.Result);
        }

        var ex = Rows(e, "ILogicExport");
        for (int n = 0; n < 6; n++)
        {
            var x = r.ILogicExport[n];
            var p = $"{x.Direction} iLogic";
            Text(errors, p + " A", ex[n][0], x.Direction);
            if (IsBlank(ex[n][4]))
            {
                // Brez kota: v Excelu so stolpci N, P, R, X konstante ali posledica primerjave »« > 0; C# vrne prazno.
                Num(errors, p + " E", ex[n][4], x.AngleDeg);
                if (x.Steps is not null || x.M9Max is not null || x.Status != "") errors.Add($"{p}: Excel brez kota, C# ima vrednosti");
                continue;
            }
            Text(errors, p + " B", ex[n][1], x.ModelState);
            Text(errors, p + " C", ex[n][2], x.Type);
            Text(errors, p + " D", ex[n][3], x.Axis);
            Num(errors, p + " E", ex[n][4], x.AngleDeg);
            Text(errors, p + " F", ex[n][5], x.Plane1);
            Num(errors, p + " G", ex[n][6], x.Plane1Offset);
            Text(errors, p + " H", ex[n][7], x.Plane2);
            Num(errors, p + " I", ex[n][8], x.Plane2Offset);
            double?[] values = [x.Steps, x.PatternCount, x.TotalAngle, x.DeltaX, x.DeltaY, x.DeltaZ, x.AxialShift, x.CheckX, x.CheckY, x.CheckZ, x.Radius];
            for (int c = 0; c < values.Length; c++) Num(errors, $"{p} {(char)('J' + c)}", ex[n][9 + c], values[c]);
            Text(errors, p + " U", ex[n][20], x.Status);
            Num(errors, p + " V", ex[n][21], x.M9Angle);
            Num(errors, p + " W", ex[n][22], x.M9Count);
            Num(errors, p + " X", ex[n][23], x.M9Max);
            Text(errors, p + " Y", ex[n][24], x.M9Status);
        }

        var geometry = Rows(e, "Geometry")
            .Where(row => row[0].ValueKind == JsonValueKind.String && row[1].ValueKind == JsonValueKind.Number)
            .ToDictionary(row => row[0].GetString()!, row => row[1].GetDouble());
        Assert.Equal(geometry.Keys.Order(), r.Geometry.Select(g => g.Name).Order());
        foreach (var g in r.Geometry)
            if (!Close(geometry[g.Name], g.Value)) errors.Add($"Geometrija {g.Name}: Excel {geometry[g.Name]:R}, C# {g.Value:R}");

        Assert.True(errors.Count == 0, $"{name}: {errors.Count} razlik{Environment.NewLine}" + string.Join(Environment.NewLine, errors.Take(40)));
    }

    private static JsonElement[][] Rows(JsonElement root, string name) =>
        root.GetProperty(name).EnumerateArray().Select(r => r.EnumerateArray().ToArray()).ToArray();

    private static bool IsBlank(JsonElement v) =>
        v.ValueKind == JsonValueKind.Null || (v.ValueKind == JsonValueKind.String && v.GetString() is "" or "#ERR");

    private static bool Close(double a, double b) => Math.Abs(a - b) <= Tolerance * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

    private static void Num(List<string> errors, string what, JsonElement expected, double? actual)
    {
        if (IsBlank(expected))
        {
            if (actual is not null) errors.Add($"{what}: Excel prazno/napaka, C# {actual.Value.ToString("R", CultureInfo.InvariantCulture)}");
            return;
        }
        if (expected.ValueKind != JsonValueKind.Number) { errors.Add($"{what}: Excel »{expected}« ni število"); return; }
        var x = expected.GetDouble();
        if (actual is not { } a) errors.Add($"{what}: Excel {x.ToString("R", CultureInfo.InvariantCulture)}, C# prazno");
        else if (!Close(x, a)) errors.Add($"{what}: Excel {x.ToString("R", CultureInfo.InvariantCulture)}, C# {a.ToString("R", CultureInfo.InvariantCulture)}");
    }

    private static void Text(List<string> errors, string what, JsonElement expected, string actual)
    {
        var x = IsBlank(expected) ? "" : expected.ToString();
        if (x != actual) errors.Add($"{what}: Excel »{x}«, C# »{actual}«");
    }
}
