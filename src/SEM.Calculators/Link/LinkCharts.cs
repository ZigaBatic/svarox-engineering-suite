namespace SEM.Calculators.Link;

/// <summary>Način risanja serije: črta, črtkana črta, točke ali poln lik.</summary>
public enum ChartMark { Line, Dashed, Points, Fill }

public readonly record struct ChartPoint(double X, double Y);

/// <summary>Serija grafa. <see cref="Color"/> je indeks barve (0 = člen A / telo, 1 = smer −, 2 = smer +, 3.. dodatne).</summary>
public sealed record ChartSeries(string Name, IReadOnlyList<ChartPoint> Points, ChartMark Mark, int Color, bool Closed = false);

/// <summary>Graf kalkulatorja linka (merilo 1 : 1 v obeh oseh). <see cref="Note"/> = opomba (npr. ni rešitve).</summary>
public sealed record LinkChart(string Group, string Title, string XLabel, string YLabel, IReadOnlyList<ChartSeries> Series, string? Note = null);

/// <summary>
/// Grafi za preverjanje kalkulatorja linka (D39, sprememba 23. 12. 2026) – enaki kot v Excelu V8.38: geometrija
/// (XZ, YZ, prerezi XY), največji zasuk okoli Z/Y/X (člen A in zasukan člen B za smer − in +), sloti (fizični,
/// nevtralni efektivni, limiter pri vsaki smeri), ponovljeni členi FAN/BEND (krog in pivoti) ter TWIST (stranska
/// projekcija in čelni pogled). Vse iz rezultatov reševalnika.
/// </summary>
public static class LinkCharts
{
    public const string Geometry = "Geometrija";
    public const string Rotation = "Največji zasuk";
    public const string Slots = "Sloti";
    public const string Repeated = "Ponovljeni členi (FAN / BEND)";
    public const string Twist = "Zasuk TWIST";

    /// <summary>Največ pivotov v grafih ponovljenih členov.</summary>
    public const int MaxLinks = 360;

    public static IReadOnlyList<LinkChart> Build(LinkInput input, LinkResult result)
    {
        var charts = new List<LinkChart>();
        var b = input.Body;
        var xz = b.ProfileXZ().Select(p => new ChartPoint(p.X, p.Z)).ToList();
        var yz = b.ProfileYZ().Select(p => new ChartPoint(p.Y, p.Z)).ToList();
        DirectionSolution Dir(string code) => result.Directions.First(d => d.Direction.Code == code);
        KinematicResult Kin(string code) => result.Kinematics.First(k => k.Direction.Code == code);

        // Geometrija
        charts.Add(new(Geometry, "Profil XZ – stranski pogled", "X [mm]", "Z [mm]",
            [new("Telo", xz, ChartMark.Line, 0, true), .. ContactsXZ(input)]));
        charts.Add(new(Geometry, "Profil YZ – čelni pogled", "Y [mm]", "Z [mm]", [new("Telo", yz, ChartMark.Line, 0, true)]));
        var sections = new[] { ("Z_Bottom", b.ZBottom), ("Z_Taper_YZ", b.ZTaperYZ), ("Z_Taper_XZ", b.ZTaperXZ), ("Z_Top", b.ZTop) };
        charts.Add(new(Geometry, "Prerezi XY – od spodaj navzgor", "X [mm]", "Y [mm]",
            sections.Select((s, i) => new ChartSeries($"{s.Item1} = {s.Item2:0.###}",
                Rect(0, 0, 2 * b.HalfWidthXAt(s.Item2), 2 * b.HalfWidthYAt(s.Item2)), ChartMark.Line, i + 3, true)).ToList()));

        // Največji zasuk: člen A in člen B pri kotu smeri (pivot X = izbrani XB, Z = izbrani ZB)
        var rectXY = Rect(0, 0, b.WidthX, b.WidthY);
        charts.Add(RotationChart("Okoli Z (BEND) – pogled XY", "X [mm]", "Y [mm]", rectXY, Dir("Z-"), Dir("Z+"),
            (p, d, c, s) => new(d.PivotX!.Value + c * p.X - s * p.Y, s * p.X + c * p.Y)));
        charts.Add(RotationChart("Okoli Y (FAN) – pogled XZ", "X [mm]", "Z [mm]", xz, Dir("Y-"), Dir("Y+"),
            (p, d, c, s) => new(d.PivotX!.Value + c * p.X + s * p.Y, (d.PivotZ ?? 0) - s * p.X + c * p.Y)));
        charts.Add(RotationChart("Okoli X (TWIST) – pogled YZ", "Y [mm]", "Z [mm]", yz, Dir("X-"), Dir("X+"),
            (p, d, c, s) => new(c * p.X - s * p.Y, (d.PivotZ ?? 0) + s * p.X + c * p.Y)));

        // Sloti
        charts.AddRange(SlotCharts(input, result));

        // Ponovljeni členi: krog s središčem in pivoti n·kot (Solver_Adaptive GT:HW)
        foreach (var code in new[] { "Y-", "Y+" })
            charts.Add(RepeatedChart(Kin(code), "XZ", "X [mm]", "Z [mm]", k => (k.CenterX, k.CenterZ),
                (k, a) => new(k.CenterX!.Value * (1 - Math.Cos(a)) - k.CenterZ!.Value * Math.Sin(a),
                              k.CenterZ!.Value * (1 - Math.Cos(a)) + k.CenterX!.Value * Math.Sin(a))));
        foreach (var code in new[] { "Z-", "Z+" })
            charts.Add(RepeatedChart(Kin(code), "XY", "X [mm]", "Y [mm]", k => (k.CenterX, k.CenterY),
                (k, a) => new(k.CenterX!.Value * (1 - Math.Cos(a)) + k.CenterY!.Value * Math.Sin(a),
                              k.CenterY!.Value * (1 - Math.Cos(a)) - k.CenterX!.Value * Math.Sin(a))));

        // TWIST: stranska projekcija (X proti Y in Z) in čelni pogled YZ (Solver_Adaptive GD:GR)
        foreach (var code in new[] { "X-", "X+" })
            charts.AddRange(TwistCharts(Kin(code)));
        return charts;
    }

    private static List<ChartPoint> Rect(double cx, double cy, double w, double h) =>
        [new(cx - w / 2, cy - h / 2), new(cx + w / 2, cy - h / 2), new(cx + w / 2, cy + h / 2), new(cx - w / 2, cy + h / 2)];

    private static double Rad(double deg) => deg * Math.PI / 180;

    /// <summary>Kontakti v XZ na mestih aktivnih instanc: slot (obris), limiter (poln), V-slot (črta).</summary>
    private static IEnumerable<ChartSeries> ContactsXZ(LinkInput input)
    {
        var defs = input.Definitions.ToDictionary(d => d.Id);
        foreach (var i in input.Instances.Where(i => i.Active))
        {
            if (!defs.TryGetValue(i.DefinitionId, out var def)) continue;
            switch (def)
            {
                case SlotLimiterDefinition s:
                    yield return new($"{i.Name} slot", Rect(i.RefX + s.SlotOffsetX, i.RefZ + s.SlotOffsetZ, s.SlotX, s.SlotZ), ChartMark.Line, 1, true);
                    yield return new($"{i.Name} limiter", Rect(i.RefX + s.LimiterOffsetX, i.RefZ + s.LimiterOffsetZ, s.LimiterX, s.LimiterZ), ChartMark.Fill, 2, true);
                    break;
                case VSlotDefinition v:
                    yield return new($"{i.Name} V-slot",
                        [new(i.RefX + v.OuterX, i.RefZ + v.OuterZ), new(i.RefX + v.InnerX, i.RefZ + v.InnerZ)], ChartMark.Line, 4);
                    break;
            }
        }
    }

    private static LinkChart RotationChart(string title, string xl, string yl, List<ChartPoint> profile,
        DirectionSolution minus, DirectionSolution plus, Func<ChartPoint, DirectionSolution, double, double, ChartPoint> transform)
    {
        var series = new List<ChartSeries> { new("Člen A", profile, ChartMark.Line, 0, true) };
        var missing = new List<string>();
        foreach (var (d, color) in new[] { (minus, 1), (plus, 2) })
        {
            if (d.Angle is not { } angle || d.PivotX is null) { missing.Add(d.Direction.Label); continue; }
            double c = Math.Cos(Rad(angle)), s = Math.Sin(Rad(angle));
            series.Add(new($"Člen B {d.Direction.Label} {angle:0.###}°", profile.Select(p => transform(p, d, c, s)).ToList(), ChartMark.Line, color, true));
        }
        return new(Rotation, title, xl, yl, series, missing.Count > 0 ? $"Brez izvedljivega kota: {string.Join(", ", missing)}" : null);
    }

    /// <summary>
    /// Slot vsake aktivne instance slot limiterja: fizični slot, nevtralni efektivni slot (slot − limiter) in limiter
    /// člena B pri vsaki smeri (projicirana velikost, središče glede na središče slota; Slot_Effective V8.29).
    /// </summary>
    private static IEnumerable<LinkChart> SlotCharts(LinkInput input, LinkResult result)
    {
        var defs = input.Definitions.OfType<SlotLimiterDefinition>().ToDictionary(d => d.Id);
        foreach (var inst in input.Instances.Where(i => i.Active))
        {
            if (!defs.TryGetValue(inst.DefinitionId, out var s)) continue;
            int[] sides = inst.Placement switch { YPlacement.PlusY => [1], YPlacement.MinusY => [-1], _ => [1, -1] };
            double bh = inst.RefX + s.SlotOffsetX, bi = inst.RefZ + s.SlotOffsetZ;
            double bj = inst.RefX + s.LimiterOffsetX, bk = inst.RefZ + s.LimiterOffsetZ;
            double bl = (s.SlotX - s.LimiterX) / 2, bm = (s.SlotZ - s.LimiterZ) / 2;
            double bp = s.LimiterX / 2, bq = s.LimiterZ / 2, br = s.Thickness / 2;
            var series = new List<ChartSeries>
            {
                new("Fizični slot", Rect(0, 0, s.SlotX, s.SlotZ), ChartMark.Line, 0, true),
                new("Efektivni slot (nevtralno)", Rect(0, 0, 2 * bl, 2 * bm), ChartMark.Dashed, 0, true),
            };
            var color = 1;
            foreach (var d in result.Directions)
            {
                var c0 = color++;
                if (d.Angle is not { } angle || d.PivotX is not { } h) continue;
                double i = d.PivotZ ?? 0, a = Rad(angle), c = Math.Cos(a), sn = Math.Sin(a), sm = -sn;
                // pri kontaktu na obeh straneh se prikaže stran z najmanjšo zračnostjo (Slot_Effective I, AM)
                (double Clearance, int Side, List<ChartPoint> Rect)? best = null;
                foreach (var side in sides)
                {
                    double bg = side * Math.Max(0, input.Body.HalfWidthYAt(inst.RefZ) - s.DY);
                    double hx, hz, cx, cz;
                    switch (d.Direction.Axis)
                    {
                        case LinkAxis.X:
                            hx = bl; hz = bm + bq - (bq + Math.Abs(sn) * br) / c;
                            cx = bj; cz = (sn * bg + bk) / c;
                            break;
                        case LinkAxis.Y:
                            hx = bl + bp * (1 - Math.Abs(c)) - bq * Math.Abs(sm); hz = bm + bq * (1 - Math.Abs(c)) - bp * Math.Abs(sm);
                            cx = c * bj - sm * bk; cz = sm * bj + c * bk;
                            break;
                        default:
                            hx = bl + bp - (bp + Math.Abs(sn) * br) / c; hz = bm;
                            cx = (bj - sn * bg) / c; cz = bk;
                            break;
                    }
                    double rx = h + cx - bh, rz = i + cz - bi;
                    var clearance = Math.Min(hx - Math.Abs(rx), hz - Math.Abs(rz));
                    // limiter: projicirana velikost = fizični slot − efektivni slot te smeri
                    if (best is null || clearance < best.Value.Clearance - 1e-9)
                        best = (clearance, side, Rect(rx, rz, 2 * (bl + bp - hx), 2 * (bm + bq - hz)));
                }
                var label = $"Limiter {d.Direction.Label} {angle:0.###}°" + (sides.Length > 1 ? (best!.Value.Side > 0 ? " (Y+)" : " (Y−)") : "");
                series.Add(new(label, best!.Value.Rect, ChartMark.Line, c0 + 2, true));
            }
            yield return new(Slots, $"Slot {inst.Name} ({s.Id}) – od središča slota", "X [mm]", "Z [mm]", series);
        }
    }

    private static LinkChart RepeatedChart(KinematicResult k, string plane, string xl, string yl,
        Func<KinematicResult, (double? H, double? V)> center, Func<KinematicResult, double, ChartPoint> pivot)
    {
        var title = $"{k.Direction.Label} – ponovljeni členi, krog v {plane}";
        var (ch, cv) = center(k);
        if (k.Angle is not { } angle || k.Radius is not { } r || ch is null || cv is null || k.LinksPer180 is not { } n)
            return new(Repeated, title, xl, yl, [], "Ni izvedljivega kota ali je gibanje premočrtno (brez kroga).");
        var circle = Enumerable.Range(0, 73).Select(j => new ChartPoint(ch.Value + r * Math.Cos(Rad(j * 5)), cv.Value + r * Math.Sin(Rad(j * 5)))).ToList();
        var pivots = Enumerable.Range(0, Math.Min(n, MaxLinks) + 1).Select(j => pivot(k, j * Rad(angle))).ToList();
        return new(Repeated, title, xl, yl,
        [
            new($"Krog R = {r:0.###}", circle, ChartMark.Dashed, 0),
            new($"Pivoti ({n} členov / 180°)", pivots, ChartMark.Line, k.Direction.Code.EndsWith('-') ? 1 : 2),
            new("Središče", [new(ch.Value, cv.Value)], ChartMark.Points, 0),
        ], n > MaxLinks ? $"Prikazanih prvih {MaxLinks} členov." : null);
    }

    private static IEnumerable<LinkChart> TwistCharts(KinematicResult k)
    {
        var side = $"{k.Direction.Label} – stranska projekcija (merilo 1 : 1)";
        var end = $"{k.Direction.Label} – čelni pogled YZ";
        if (k.Angle is not { } angle || k.Radius is not { } r || k.CenterY is not { } cy || k.CenterZ is not { } cz
            || k.LinksPer360 is not { } n || k.DeltaX is not { } dx)
        {
            yield return new(Twist, side, "X [mm]", "Y, Z [mm]", [], "Ni izvedljivega kota.");
            yield return new(Twist, end, "Y [mm]", "Z [mm]", [], "Ni izvedljivega kota.");
            yield break;
        }
        var count = Math.Min(n, MaxLinks);
        var pts = Enumerable.Range(0, count + 1).Select(j =>
        {
            var a = j * Rad(angle);
            return (X: j * dx, Y: cy * (1 - Math.Cos(a)) + cz * Math.Sin(a), Z: cz * (1 - Math.Cos(a)) - cy * Math.Sin(a));
        }).ToList();
        var color = k.Direction.Code.EndsWith('-') ? 1 : 2;
        var note = n > MaxLinks ? $"Prikazanih prvih {MaxLinks} členov." : null;
        yield return new(Twist, side, "X [mm]", "Y, Z [mm]",
        [
            new("Pivot Y", pts.Select(p => new ChartPoint(p.X, p.Y)).ToList(), ChartMark.Line, color),
            new("Pivot Z", pts.Select(p => new ChartPoint(p.X, p.Z)).ToList(), ChartMark.Dashed, color),
        ], note);
        var circle = Enumerable.Range(0, 73).Select(j => new ChartPoint(cy + r * Math.Cos(Rad(j * 5)), cz + r * Math.Sin(Rad(j * 5)))).ToList();
        yield return new(Twist, end, "Y [mm]", "Z [mm]",
        [
            new($"Krog R = {r:0.###}", circle, ChartMark.Dashed, 0),
            new($"Pivoti ({n} členov / 360°)", pts.Select(p => new ChartPoint(p.Y, p.Z)).ToList(), ChartMark.Line, color),
            new("Os", [new(cy, cz)], ChartMark.Points, 0),
        ], note);
    }
}
