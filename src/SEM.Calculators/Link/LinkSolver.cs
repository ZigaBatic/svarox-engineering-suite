namespace SEM.Calculators.Link;

public enum LinkAxis { X, Y, Z }

/// <summary>Ena od šestih smeri (Solver_Adaptive D3:D8).</summary>
public sealed record LinkDirection(string Code, string Label, LinkAxis Axis, int Sign)
{
    public static readonly IReadOnlyList<LinkDirection> All =
    [
        new("X-", "TWIST (X−)", LinkAxis.X, -1),
        new("X+", "TWIST (X+)", LinkAxis.X, 1),
        new("Y-", "FAN TIP (Y−)", LinkAxis.Y, -1),
        new("Y+", "FAN BUTT (Y+)", LinkAxis.Y, 1),
        new("Z-", "BEND (Z−)", LinkAxis.Z, -1),
        new("Z+", "BEND (Z+)", LinkAxis.Z, 1),
    ];
}

/// <summary>Izvedljivost pri enem kotu (ena vrstica Solver_Adaptive, stolpci D–O).</summary>
public readonly record struct Feasibility(double XMin, double XMax, double ZMin, double ZMax, double PivotX, double PivotZ,
    bool SlotOk, double BodySeparation, bool BodyOk)
{
    public bool Ok => SlotOk && BodyOk;
    public string Reason => Ok ? "OK" : !SlotOk ? LinkSolver.SlotReason : LinkSolver.BodyReason;
}

/// <summary>Rezultat smeri (Solver_Adaptive E:J in AQ:AX).</summary>
public sealed record DirectionSolution(
    LinkDirection Direction,
    double? SlotInner, double? SlotOuter, double? OverallInner, double? OverallOuter,
    string OuterLimiter, string Neutral,
    double? XbMin, double? XbMax, double? ZbMin, double? ZbMax, double? PivotX, double? PivotZ)
{
    /// <summary>Kot na člen = skupni izvedljivi zunanji kot (AQ).</summary>
    public double? Angle => OverallOuter;
    public double? BodyBoundary => OuterLimiter == LinkSolver.BodyReason ? OverallOuter : null;
}

/// <summary>
/// Prilagodljivi reševalnik (Solver_Adaptive V8.24 v delovnem zvezku V8.38): za vsako smer grobo iskanje kota
/// v 33 točkah, nato bisekcija vstopa in izstopa za slot (samo slot/V-slot) in za skupno izvedljivost (+ Body-Body).
/// Formule so prenesene ena-na-ena, vključno z mejnimi vrednostmi ±1e9 in toleranco 1e-6.
/// </summary>
public sealed class LinkSolver
{
    public const string SlotReason = "Slot Limiter / V-Slot";
    public const string BodyReason = "Body-Body";
    private const double Big = 1_000_000_000;

    /// <summary>Vrstica kontakta na eni strani (Solver_Adaptive AZ:BV, vrstice 3–22).</summary>
    private readonly record struct ContactRow(bool SlActive, bool VsActive,
        double BG, double BH, double BI, double BJ, double BK, double BL, double BM, double BP, double BQ, double BR,
        double BT, double BU, double BV);

    private readonly LinkInput _in;
    private readonly ContactRow[] _rows;
    private readonly bool _bodyActive;
    private readonly double _clearance;
    private readonly (double X, double Z)[] _profile;

    public LinkSolver(LinkInput input)
    {
        _in = input;
        _profile = input.Body.ProfileXZ();
        var defs = new Dictionary<string, ContactDefinition>(StringComparer.Ordinal);
        foreach (var d in input.Definitions) defs.TryAdd(d.Id, d); // MATCH vrne prvo ujemanje
        var rows = new List<ContactRow>();
        foreach (var inst in input.Instances)
        {
            defs.TryGetValue(inst.DefinitionId, out var def);
            foreach (var side in new[] { 1, -1 })
                rows.Add(Row(inst, def, side, input.Body));
        }
        _rows = [.. rows];
        _bodyActive = input.Instances.Any(i => i.Active && defs.TryGetValue(i.DefinitionId, out var d) && d.Kind == ContactKind.Body);
        // Excel: N(Calculator!$D$3) – zračnost prve definicije (Body-Body).
        _clearance = input.Definitions.FirstOrDefault() is BodyContactDefinition b ? b.Clearance : 0;
    }

    /// <summary>
    /// Excel bere stolpce definicije z INDEX ne glede na vrsto (Solver_Adaptive BH:BV); za slot limiter so pomembni
    /// BH–BR, za V-slot BT–BV, BG za obe. Neuporabljena polja so tu 0 – na rezultat ne vplivajo.
    /// </summary>
    private static ContactRow Row(ContactInstance inst, ContactDefinition? def, int side, LinkBody body)
    {
        bool sideOk = inst.Placement == YPlacement.Both || (side == 1 ? inst.Placement == YPlacement.PlusY : inst.Placement == YPlacement.MinusY);
        double refX = inst.RefX, refZ = inst.RefZ;
        double dY = def switch { SlotLimiterDefinition sl => sl.DY, VSlotDefinition vs => vs.DY, _ => 0 };
        double bg = side * Math.Max(0, body.HalfWidthYAt(refZ) - dY);
        return def switch
        {
            SlotLimiterDefinition sl => new ContactRow(inst.Active && sideOk, false, bg,
                BH: refX + sl.SlotOffsetX, BI: refZ + sl.SlotOffsetZ, BJ: refX + sl.LimiterOffsetX, BK: refZ + sl.LimiterOffsetZ,
                BL: (sl.SlotX - sl.LimiterX) / 2, BM: (sl.SlotZ - sl.LimiterZ) / 2, BP: sl.LimiterX / 2, BQ: sl.LimiterZ / 2,
                BR: sl.Thickness / 2, BT: 0, BU: 0, BV: 0),
            VSlotDefinition vs => new ContactRow(false, inst.Active && sideOk, bg,
                BH: 0, BI: 0, BJ: 0, BK: 0, BL: 0, BM: 0, BP: 0, BQ: 0, BR: 0,
                BT: refX + vs.OuterX, BU: refX + vs.InnerX, BV: refZ + vs.InnerZ),
            _ => new ContactRow(false, false, bg, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
        };
    }

    /// <summary>Izvedljivost pri kotu (stopinje) za os – ena vrstica Solver_Adaptive (D–O).</summary>
    public Feasibility Evaluate(LinkAxis axis, double angleDeg)
    {
        var a = angleDeg * Math.PI / 180; // RADIANS()
        double c = Math.Cos(a), sn = Math.Sin(a), s = -sn;
        double d = -Big, e = Big, f = -Big, g = Big;
        foreach (var r in _rows)
        {
            if (r.VsActive)
                d = Math.Max(d, axis switch
                {
                    LinkAxis.X => r.BT - r.BU,
                    LinkAxis.Y => r.BT - (c * r.BU - s * r.BV),
                    _ => r.BT - (c * r.BU - sn * r.BG),
                });
            if (!r.SlActive) continue;
            switch (axis)
            {
                case LinkAxis.X:
                {
                    var hz = r.BM + r.BQ - (r.BQ + Math.Abs(sn) * r.BR) / c;
                    var cz = (sn * r.BG + r.BK) / c;
                    d = Math.Max(d, r.BH - r.BL - r.BJ);
                    e = Math.Min(e, r.BH + r.BL - r.BJ);
                    f = Math.Max(f, r.BI - hz - cz);
                    g = Math.Min(g, r.BI + hz - cz);
                    break;
                }
                case LinkAxis.Y:
                {
                    var hx = r.BL + r.BP * (1 - Math.Abs(c)) - r.BQ * Math.Abs(s);
                    var cx = c * r.BJ - s * r.BK;
                    var hz = r.BM + r.BQ * (1 - Math.Abs(c)) - r.BP * Math.Abs(s);
                    var cz = s * r.BJ + c * r.BK;
                    d = Math.Max(d, r.BH - hx - cx);
                    e = Math.Min(e, r.BH + hx - cx);
                    f = Math.Max(f, r.BI - hz - cz);
                    g = Math.Min(g, r.BI + hz - cz);
                    break;
                }
                default:
                {
                    var hx = r.BL + r.BP - (r.BP + Math.Abs(sn) * r.BR) / c;
                    var cx = (r.BJ - sn * r.BG) / c;
                    d = Math.Max(d, r.BH - hx - cx);
                    e = Math.Min(e, r.BH + hx - cx);
                    f = Math.Max(f, r.BI - r.BM - r.BK);
                    g = Math.Min(g, r.BI + r.BM - r.BK);
                    break;
                }
            }
        }
        double h = PivotX(d, e);
        double i = Math.Max(f, Math.Min(g, 0));
        bool k = d <= e && f <= g;
        double l = Big;
        bool m = true;
        if (_bodyActive)
        {
            l = axis switch
            {
                LinkAxis.X => h - _in.Body.WidthX,
                LinkAxis.Y => SeparationXZ(h, i, c, sn),
                _ => SeparationZ(h, c, sn),
            };
            m = l >= _clearance - 0.000001;
        }
        return new Feasibility(d, e, f, g, h, i, k, l, m);
    }

    private double PivotX(double min, double max) =>
        _in.Settings.Strategy == PivotStrategy.MaximumFeasibleExtension ? max : Math.Max(min, Math.Min(max, _in.Settings.NominalPivotX));

    /// <summary>FAN: 2D ločilne osi med profilom XZ člena A in zavrtenim/premaknjenim členom B (Solver_Adaptive P:AY).</summary>
    private double SeparationXZ(double h, double i, double c, double sn)
    {
        var p = _profile;
        double s = -sn;
        Span<(double X, double Z)> b = stackalloc (double, double)[6];
        for (int n = 0; n < 6; n++)
            b[n] = (h + c * p[n].X - s * p[n].Z, i + s * p[n].X + c * p[n].Z);
        // Robovi P1P2, P2P3, P3P4, P5P6 – najprej normale člena A, nato zavrtene normale člena B.
        int[][] edges = [[0, 1], [1, 2], [2, 3], [4, 5]];
        double best = double.NegativeInfinity;
        foreach (var rotated in new[] { false, true })
            foreach (var ed in edges)
            {
                double dx = p[ed[1]].X - p[ed[0]].X, dz = p[ed[1]].Z - p[ed[0]].Z;
                double nx, nz;
                if (!rotated)
                {
                    var len = Math.Max(Math.Sqrt(dx * dx + dz * dz), 0.000000000001);
                    nx = -dz / len; nz = dx / len;
                }
                else
                {
                    double rx = c * dx - s * dz, rz = s * dx + c * dz;
                    var len = Math.Max(Math.Sqrt(rx * rx + rz * rz), 0.000000000001);
                    nx = -rz / len; nz = rx / len;
                }
                double minA = double.PositiveInfinity, maxA = double.NegativeInfinity, minB = double.PositiveInfinity, maxB = double.NegativeInfinity;
                for (int n = 0; n < 6; n++)
                {
                    var pa = p[n].X * nx + p[n].Z * nz;
                    var pb = b[n].X * nx + b[n].Z * nz;
                    minA = Math.Min(minA, pa); maxA = Math.Max(maxA, pa);
                    minB = Math.Min(minB, pb); maxB = Math.Max(maxB, pb);
                }
                best = Math.Max(best, Math.Max(minB - maxA, minA - maxB));
            }
        return best;
    }

    /// <summary>BEND: analitična ločitev kvadrov B4 × E3 v ravnini XY (Solver_Adaptive L, smer Z).</summary>
    private double SeparationZ(double h, double c, double sn)
    {
        double hx = _in.Body.WidthX / 2, hy = _in.Body.WidthY / 2;
        double ac = Math.Abs(c), asn = Math.Abs(sn);
        return Math.Max(
            Math.Max(Math.Abs(h) - (hx + hx * ac + hy * asn), Math.Abs(0.0) - (hy + hx * asn + hy * ac)),
            Math.Max(Math.Abs(h * c + 0 * sn) - (hx * ac + hy * asn + hx), Math.Abs(-h * sn + 0 * c) - (hx * asn + hy * ac + hy)));
    }

    public DirectionSolution Solve(LinkDirection dir)
    {
        var st = _in.Settings;
        double bound = dir.Axis switch
        {
            LinkAxis.Z => Math.Abs(dir.Sign < 0 ? st.ZSearchMin : st.ZSearchMax),
            _ => Math.Abs(dir.Sign < 0 ? st.XySearchMin : st.XySearchMax),
        };
        int s = dir.Sign;
        var angles = new double[SolverSettings.CoarseRows];
        var coarse = new Feasibility[SolverSettings.CoarseRows];
        for (int n = 0; n < angles.Length; n++)
        {
            angles[n] = s * bound * n / st.CoarseSegments;
            coarse[n] = Evaluate(dir.Axis, angles[n]);
        }
        int bp = FirstTrue(coarse, f => f.SlotOk);
        int bq = FirstExit(coarse, f => f.SlotOk);
        int br = FirstTrue(coarse, f => f.Ok);
        int bs = FirstExit(coarse, f => f.Ok);
        double last = angles[^1];

        double? Entry(int first, Func<Feasibility, bool> ok)
        {
            if (first == 0) return null;
            if (first == 1) return 0;
            double lo = Math.Abs(angles[first - 2]), hi = Math.Abs(angles[first - 1]);
            for (int n = 0; n < SolverSettings.BisectionEvaluations; n++)
            {
                var mid = s * (lo + hi) / 2;
                if (ok(Evaluate(dir.Axis, mid))) hi = Math.Abs(mid); else lo = Math.Abs(mid);
            }
            return s * hi;
        }
        double? Exit(int first, int exit, Func<Feasibility, bool> ok)
        {
            if (first == 0) return null;
            if (exit == 0) return last;
            double lo = Math.Abs(angles[exit - 2]), hi = Math.Abs(angles[exit - 1]);
            for (int n = 0; n < SolverSettings.BisectionEvaluations; n++)
            {
                var mid = s * (lo + hi) / 2;
                if (ok(Evaluate(dir.Axis, mid))) lo = Math.Abs(mid); else hi = Math.Abs(mid);
            }
            return s * lo;
        }

        var slotInner = Entry(bp, f => f.SlotOk);
        var slotOuter = Exit(bp, bq, f => f.SlotOk);
        var overallInner = Entry(br, f => f.Ok);
        var overallOuter = Exit(br, bs, f => f.Ok);
        var limiter = br == 0 ? "No feasible interval" : bs == 0 ? "Search bound" : coarse[bs - 1].Reason;
        var neutral = coarse[0].Ok ? "FEASIBLE" : !coarse[0].SlotOk ? "NEUTRAL SLOT INFEASIBLE" : "NEUTRAL BODY CONTACT";

        if (overallOuter is not { } angle)
            return new(dir, slotInner, slotOuter, overallInner, null, limiter, neutral, null, null, null, null, null, null);
        var at = Evaluate(dir.Axis, angle); // AS:AX pri končnem kotu
        return new(dir, slotInner, slotOuter, overallInner, overallOuter, limiter, neutral,
            at.XMin, at.XMax, at.ZMin, at.ZMax, at.PivotX, at.PivotZ);
    }

    public IReadOnlyList<DirectionSolution> SolveAll() => LinkDirection.All.Select(Solve).ToList();

    /// <summary>MATCH(TRUE, range, 0) – 1-based, 0 = ni.</summary>
    private static int FirstTrue(Feasibility[] rows, Func<Feasibility, bool> ok)
    {
        for (int n = 0; n < rows.Length; n++) if (ok(rows[n])) return n + 1;
        return 0;
    }

    /// <summary>Prva neizvedljiva vrstica po prvi izvedljivi (stolpca BZ/CA).</summary>
    private static int FirstExit(Feasibility[] rows, Func<Feasibility, bool> ok)
    {
        bool seen = false;
        for (int n = 0; n < rows.Length; n++)
        {
            if (ok(rows[n])) seen = true;
            else if (seen) return n + 1;
        }
        return 0;
    }
}
