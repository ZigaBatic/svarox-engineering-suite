namespace SEM.Calculators.Link;

/// <summary>Kinematični rezultat smeri (Calculator vrstice 48–53, stolpci A–W). null = v Excelu prazno ali napaka.</summary>
public sealed record KinematicResult(
    LinkDirection Direction, string Motion, double? Angle, double? Radius,
    double? DeltaX, double? DeltaY, double? DeltaZ, double? AxialAdvance, double? Chord,
    double? CenterX, double? CenterY, double? CenterZ, double? PitchPer360,
    int? LinksPer90, int? LinksPer180, int? LinksPer360,
    string OuterLimiter, string Neutral, double? CentralAngleFromChord, double? AngleCheck,
    double? CheckX, double? CheckY, double? CheckZ);

/// <summary>M9 primerjava za FAN (Calculator H31:L41). Tip = stolpec K, Butt = stolpec L.</summary>
public sealed record M9Column(string ChuteDirection, double? ChuteAngle, double? ChuteRadius, double AmmoMaxAngle,
    double? AmmoMinRadius, double? EquivalentAngle, double? AngleMargin, double? Ratio, double? RadiusReserve, string Result);

/// <summary>Vrstica iLogic_Export (A5:Y10).</summary>
public sealed record ILogicExportRow(string Direction, string ModelState, string Type, string Axis, double? AngleDeg,
    string Plane1, double? Plane1Offset, string Plane2, double? Plane2Offset, int? Steps, int? PatternCount, double? TotalAngle,
    double? DeltaX, double? DeltaY, double? DeltaZ, double? AxialShift, double? CheckX, double? CheckY, double? CheckZ,
    double? Radius, string Status, double? M9Angle, int? M9Count, double? M9Max, string M9Status);

/// <summary>Parameter za CAD (iLogic_Geometry A:E) – pravilo Geometrija_v_clen ga zapiše v link.</summary>
public sealed record GeometryParameter(string Name, double Value, string Unit, string Source, string Description);

public sealed record LinkResult(
    IReadOnlyList<DirectionSolution> Directions,
    IReadOnlyList<KinematicResult> Kinematics,
    M9Column FanTip, M9Column FanButt,
    IReadOnlyList<ILogicExportRow> ILogicExport,
    IReadOnlyList<GeometryParameter> Geometry);

/// <summary>Izračun linka: reševalnik + izpeljani rezultati (Calculator, iLogic_Export, iLogic_Geometry V8.38).</summary>
public static class LinkCalculation
{
    public static LinkResult Run(LinkInput input)
    {
        var solver = new LinkSolver(input);
        var dirs = solver.SolveAll();
        var kin = dirs.Select(d => Kinematics(d, input.Body)).ToList();
        var (tip, butt) = M9(kin[2], kin[3], input.M9);
        var export = kin.Select(k => Export(k, input)).ToList();
        return new(dirs, kin, tip, butt, export, Geometry(input));
    }

    private static double Rad(double deg) => deg * Math.PI / 180;
    private static double Deg(double rad) => rad * 180 / Math.PI;

    /// <summary>ROUND(x + 0.499999999, 0) – Excel zaokroži polovice stran od nič.</summary>
    private static int? Links(double perTurn, double? angle) =>
        angle is { } a && a != 0 ? (int)Math.Round(perTurn / Math.Abs(a) + 0.499999999, MidpointRounding.AwayFromZero) : null;

    private static double? Finite(double v) => double.IsFinite(v) ? v : null;

    public static KinematicResult Kinematics(DirectionSolution d, LinkBody body)
    {
        var dir = d.Direction;
        if (d.Angle is not { } c)
            return new(dir, MotionLabel(dir, null, null, null), null, null, null, null, null, null, null, null, null, null, null,
                null, null, null, d.OuterLimiter, d.Neutral, null, null, null, null, null);
        double e = d.PivotX ?? 0, g = d.PivotZ ?? 0, f = 0;
        double half = Rad(c) / 2;
        double w2 = body.WidthY / 2, top = body.ZTop;
        double? h, i, j, k, l, m, ux, uy, uz;
        switch (dir.Axis)
        {
            case LinkAxis.X:
                h = e; i = Math.Sqrt(f * f + g * g); j = 0;
                k = Finite(f / 2 - g / (2 * Math.Tan(half)));
                l = Finite(g / 2 + f / (2 * Math.Tan(half)));
                m = Finite(Math.Abs(h.Value) * 360 / Math.Abs(c));
                ux = e + 0; uy = f + Math.Cos(Rad(c)) * w2 - Math.Sin(Rad(c)) * top; uz = g + Math.Sin(Rad(c)) * w2 + Math.Cos(Rad(c)) * top;
                break;
            case LinkAxis.Y:
                h = 0; i = Math.Sqrt(e * e + g * g);
                j = Finite(e / 2 - g / (2 * -Math.Tan(half))); k = 0;
                l = Finite(g / 2 + e / (2 * -Math.Tan(half)));
                m = null;
                ux = e + Math.Cos(Rad(c)) * 0 + Math.Sin(Rad(c)) * top; uy = f + w2; uz = g - Math.Sin(Rad(c)) * 0 + Math.Cos(Rad(c)) * top;
                break;
            default:
                h = g; i = Math.Sqrt(e * e + f * f);
                j = Finite(e / 2 - f / (2 * Math.Tan(half)));
                k = Finite(f / 2 + e / (2 * Math.Tan(half))); l = 0;
                m = Math.Abs(h.Value) < 0.000001 ? null : Finite(Math.Abs(h.Value) * 360 / Math.Abs(c));
                ux = e + Math.Cos(Rad(c)) * 0 - Math.Sin(Rad(c)) * w2; uy = f + Math.Sin(Rad(c)) * 0 + Math.Cos(Rad(c)) * w2; uz = g + top;
                break;
        }
        double? radius = Finite(i.Value / (2 * Math.Sin(Math.Abs(Rad(c)) / 2)));
        double? central = radius is { } r ? Finite(Math.Sign(c) * Deg(2 * Math.Asin(Math.Min(1, i.Value / (2 * r))))) : null;
        return new(dir, MotionLabel(dir, j, k, l), c, radius, e, f, g, h, i, j, k, l, m,
            Links(90, c), Links(180, c), Links(360, c), d.OuterLimiter, d.Neutral, central, central - c, ux, uy, uz);
    }

    private static string MotionLabel(LinkDirection dir, double? j, double? k, double? l) => dir.Axis switch
    {
        LinkAxis.X => "Twist / helix around X",
        LinkAxis.Y => l is > 0 ? "Fan in XZ — tips converge (centre +Z)" : "Fan in XZ — butts converge (centre −Z)",
        _ => "Bend in XY (centre " + (k is > 0 ? "+Y" : "−Y") + ")",
    };

    /// <summary>M9 (Calculator K31:L41): vrstica žleba se izbere po predznaku središča FAN TIP (L50).</summary>
    public static (M9Column Tip, M9Column Butt) M9(KinematicResult yMinus, KinematicResult yPlus, M9Reference m9)
    {
        bool minusIsTip = yMinus.CenterZ is > 0;
        var tipRow = minusIsTip ? yMinus : yPlus;
        var buttRow = minusIsTip ? yPlus : yMinus;
        return (Column(tipRow, m9.FanTipMax, m9), Column(buttRow, m9.FanButtMax, m9));
    }

    private static M9Column Column(KinematicResult row, double maxAngle, M9Reference m9)
    {
        if (!(m9.Pitch > 0 && maxAngle > 0)) // brez strelivnega člena (ni v Excelu – tam so vrednosti vedno vpisane)
            return new(row.Direction.Label, row.Angle is { } a0 ? Math.Abs(a0) : null, null, maxAngle, null, null, null, null, null, "");
        double? angle = row.Angle is { } a ? Math.Abs(a) : null;
        double? radius = row.CenterX is { } cx && row.CenterZ is { } cz
            ? Math.Sqrt(Math.Pow(cx - m9.PitchLineX, 2) + Math.Pow(cz - m9.PitchLineZ, 2)) : null;
        double? minRadius = Finite(m9.Pitch / (2 * Math.Sin(Rad(maxAngle) / 2)));
        double? equivalent = radius is { } r ? Finite(Deg(2 * Math.Asin(Math.Min(1, m9.Pitch / (2 * r))))) : null;
        double? ratio = minRadius is { } mr && radius is { } r2 ? Finite(mr / r2) : null;
        string result;
        if (radius is not { } rr) result = "";
        else
        {
            var limit = m9.Pitch / (2 * Math.Sin(Rad(maxAngle) / 2));
            result = rr < limit ? "PASS" : Math.Abs(rr - limit) < 0.000001 ? "LIMIT" : "FAIL";
        }
        return new(row.Direction.Label, angle, radius, maxAngle, minRadius, equivalent, equivalent - maxAngle, ratio, ratio - 1, result);
    }

    public static ILogicExportRow Export(KinematicResult k, LinkInput input)
    {
        var dir = k.Direction;
        var (state, type) = dir.Code switch
        {
            "X-" or "X+" => ("", "TWIST"),
            "Y-" => ("FAN TIP", "FAN TIP"),
            "Y+" => ("FAN BUTT", "FAN BUTT"),
            "Z-" => ("BEND Z-", "BEND"),
            _ => ("BEND Z+", "BEND"),
        };
        var (p1, o1, p2, o2) = dir.Axis switch
        {
            LinkAxis.X => ("XZ", k.CenterY, "XY", k.CenterZ),
            LinkAxis.Y => ("YZ", k.CenterX, "XY", k.CenterZ),
            _ => ("YZ", k.CenterX, "XZ", k.CenterY),
        };
        double? e = k.Angle;
        int? steps = e is { } a ? (Math.Abs(a) < 0.000001 ? 0 : (int)Math.Ceiling(Math.Round(input.TargetAngle / Math.Abs(a), 12))) : null;
        // ROUNDUP(x,0): navzgor stran od nič; Round(…,12) prepreči napako zaokroževanja pri celih kvocientih.
        double? axial = dir.Axis switch { LinkAxis.X => k.DeltaX, LinkAxis.Y => k.DeltaY, _ => k.DeltaZ };
        string status = axial is { } ax && Math.Abs(ax) < 0.001 ? "OK – vzorec" : "Vijačnica – uporabi matriko";
        double? m9Angle = null, m9Max = null; int? m9Count = null; string m9Status = "";
        if (input.M9.Pitch > 0 && type.StartsWith("FAN", StringComparison.Ordinal) && e is { } ang && o1 is { } g5 && o2 is { } i5)
        {
            var dist = Math.Sqrt(Math.Pow(g5 - input.M9.PitchLineX, 2) + Math.Pow(i5 - input.M9.PitchLineZ, 2));
            m9Angle = Math.Sign(ang) * Deg(2 * Math.Asin(Math.Min(1, input.M9.Pitch / (2 * dist))));
            var total = steps!.Value * ang;
            m9Count = (int)Math.Floor(Math.Abs(total) / Math.Abs(m9Angle.Value)) + 1;
            m9Max = i5 > 0 ? input.M9.FanTipMax : input.M9.FanButtMax;
            m9Status = Math.Abs(Math.Abs(m9Angle.Value) - m9Max.Value) < 0.000001 ? "LIMIT" : Math.Abs(m9Angle.Value) > m9Max ? "PASS" : "FAIL";
        }
        return new(dir.Code, state, type, dir.Axis.ToString(), e, p1, o1, p2, o2, steps, steps + 1, steps * e,
            k.DeltaX, k.DeltaY, k.DeltaZ, axial, k.CheckX, k.CheckY, k.CheckZ, k.Radius, e is null ? "" : status,
            m9Angle, m9Count, m9Max, m9Status);
    }

    /// <summary>Parametri za CAD (iLogic_Geometry V8.38): telo, debelina, slot limiterji in V-sloti po definicijah.</summary>
    public static IReadOnlyList<GeometryParameter> Geometry(LinkInput input)
    {
        var b = input.Body;
        var list = new List<GeometryParameter>
        {
            new("Body_H_Z", b.HeightZ, "mm", "Geometry_3D!B3", "Celotna višina telesa v Z (informativno)"),
            new("Body_W_X", b.WidthX, "mm", "Geometry_3D!B4", "Širina telesa v X (pod zožitvijo)"),
            new("Body_W_Y", b.WidthY, "mm", "Geometry_3D!E3", "Širina telesa v Y (pod zožitvijo)"),
            new("Top_W_X", b.TopWidthX, "mm", "Geometry_3D!B6", "Širina na vrhu v X"),
            new("Top_W_Y", b.TopWidthY, "mm", "Geometry_3D!E5", "Širina na vrhu v Y"),
            new("Top_Taper_H_XZ", b.TopTaperHeightXZ, "mm", "Geometry_3D!B5", "Višina zožitve v XZ od vrha navzdol (informativno)"),
            new("Z_Bottom", b.ZBottom, "mm", "Geometry_3D!B7", "Z spodnjega roba"),
            new("Z_Taper_YZ", b.ZTaperYZ, "mm", "Geometry_3D!E6", "Z začetka zožitve v YZ"),
            new("Z_Taper_XZ", b.ZTaperXZ, "mm", "Geometry_3D!H4", "Z začetka zožitve v XZ (= Z_Top − Top_Taper_H_XZ)"),
            new("Z_Top", b.ZTop, "mm", "Geometry_3D!H6", "Z vrha (= Z_Bottom + Body_H_Z)"),
        };
        var thicknessSource = input.Definitions.OfType<SlotLimiterDefinition>().FirstOrDefault(d => d.Id == "SL01")
            ?? input.Definitions.OfType<SlotLimiterDefinition>().FirstOrDefault();
        if (thicknessSource is not null)
            list.Add(new("Thickness", thicknessSource.Thickness, "mm", $"Calculator!O ({thicknessSource.Id})", "Debelina pločevine — enako ime kot parameter Thickness v delih"));
        foreach (var def in input.Definitions)
        {
            var inst = input.Instances.FirstOrDefault(i => i.DefinitionId == def.Id);
            switch (def)
            {
                case SlotLimiterDefinition s:
                    Add(s.Id, "Slot_X", s.SlotX, "D", "Dolžina slota v X");
                    Add(s.Id, "Slot_Z", s.SlotZ, "E", "Višina slota v Z");
                    Add(s.Id, "Slot_Off_X", s.SlotOffsetX, "F", "Odmik središča slota v X");
                    Add(s.Id, "Slot_Off_Z", s.SlotOffsetZ, "G", "Odmik središča slota v Z (lokalno)");
                    Add(s.Id, "Lim_X", s.LimiterX, "H", "Limiter (jeziček) v X");
                    Add(s.Id, "Lim_Z", s.LimiterZ, "I", "Limiter (jeziček) v Z");
                    Add(s.Id, "Lim_Off_X", s.LimiterOffsetX, "J", "Odmik limiterja v X");
                    Add(s.Id, "Lim_Off_Z", s.LimiterOffsetZ, "K", "Odmik limiterja v Z (lokalno)");
                    Add(s.Id, "dY", s.DY, "M", "Razdalja od zunanjega roba v Y");
                    AddInstance(s.Id, inst);
                    break;
                case VSlotDefinition v:
                    Add(v.Id, "Outer_X", v.OuterX, "D", "Zunanja točka X (lokalno)");
                    Add(v.Id, "Outer_Z", v.OuterZ, "E", "Zunanja točka Z (lokalno)");
                    Add(v.Id, "Inner_Dist", v.InnerDistance, "F", "Notranja razdalja");
                    Add(v.Id, "Inner_X", v.InnerX, "G", "Notranja točka X (lokalno)");
                    Add(v.Id, "Inner_Z", v.InnerZ, "H", "Notranja točka Z (lokalno)");
                    Add(v.Id, "dY", v.DY, "L", "Razdalja od zunanjega roba v Y");
                    AddInstance(v.Id, inst);
                    break;
            }
        }
        return list;

        void Add(string id, string name, double value, string col, string description) =>
            list.Add(new($"{id}_{name}", value, "mm", $"Calculator!{col} ({id})", description));
        void AddInstance(string id, ContactInstance? inst)
        {
            // Excel: INDEX/MATCH na instancah – brez instance #N/A; tu se parameter izpusti (vrednosti se ne izmišljajo).
            if (inst is null) return;
            list.Add(new($"{id}_Ref_X", inst.RefX, "mm", $"Calculator!E (instanca {id})", "Referenčni X instance"));
            list.Add(new($"{id}_Ref_Z", inst.RefZ, "mm", $"Calculator!H (instanca {id})", "Referenčni Z instance"));
        }
    }
}
