using System.Text.RegularExpressions;

namespace SEM.Calculators.Link;

/// <summary>Ime parametra, ki ga kalkulator linka pozna v modelu (D40).</summary>
public sealed record LinkParameterName(string Name, string Description);

/// <summary>Kota (parameter) modela z vrednostjo v mm.</summary>
public sealed record ModelDimension(string Name, double ValueMm);

/// <summary>
/// Imena parametrov standardnega ogrodja linka (D40) – enaka kot iLogic_Geometry V8.38: telo, debelina,
/// slot limiterji <c>SLnn_*</c> in V-sloti <c>VSnn_*</c> (nn = 01..09). Pomočnik za poimenovanje (05b-2a)
/// predlaga imena kot po vrednostih iz izračuna in preveri preimenovanja.
/// </summary>
public static partial class LinkParameterNames
{
    public const int MaxContacts = 9;

    private static readonly (string Name, string Description)[] BodyNames =
    [
        ("Body_H_Z", "Celotna višina telesa v Z"),
        ("Body_W_X", "Širina telesa v X (pod zožitvijo)"),
        ("Body_W_Y", "Širina telesa v Y (pod zožitvijo)"),
        ("Top_W_X", "Širina na vrhu v X"),
        ("Top_W_Y", "Širina na vrhu v Y"),
        ("Top_Taper_H_XZ", "Višina zožitve v XZ od vrha navzdol"),
        ("Z_Bottom", "Z spodnjega roba"),
        ("Z_Taper_YZ", "Z začetka zožitve v YZ"),
        ("Z_Taper_XZ", "Z začetka zožitve v XZ"),
        ("Z_Top", "Z vrha"),
        ("Thickness", "Debelina pločevine"),
    ];

    private static readonly (string Suffix, string Description)[] SlotSuffixes =
    [
        ("Slot_X", "dolžina slota v X"), ("Slot_Z", "višina slota v Z"),
        ("Slot_Off_X", "odmik središča slota v X"), ("Slot_Off_Z", "odmik središča slota v Z"),
        ("Lim_X", "limiter v X"), ("Lim_Z", "limiter v Z"),
        ("Lim_Off_X", "odmik limiterja v X"), ("Lim_Off_Z", "odmik limiterja v Z"),
        ("dY", "razdalja od zunanjega roba v Y"), ("Ref_X", "referenca X v KS člena"), ("Ref_Z", "referenca Z v KS člena"),
    ];

    private static readonly (string Suffix, string Description)[] VSlotSuffixes =
    [
        ("Outer_X", "zunanja točka X"), ("Outer_Z", "zunanja točka Z"), ("Inner_Dist", "notranja razdalja"),
        ("Inner_X", "notranja točka X"), ("Inner_Z", "notranja točka Z"),
        ("dY", "razdalja od zunanjega roba v Y"), ("Ref_X", "referenca X v KS člena"), ("Ref_Z", "referenca Z v KS člena"),
    ];

    public static IReadOnlyList<LinkParameterName> All { get; } = Build();

    private static readonly HashSet<string> Known = new(All.Select(n => n.Name), StringComparer.Ordinal);

    private static List<LinkParameterName> Build()
    {
        var list = BodyNames.Select(b => new LinkParameterName(b.Name, b.Description)).ToList();
        for (var i = 1; i <= MaxContacts; i++)
            list.AddRange(SlotSuffixes.Select(s => new LinkParameterName($"SL{i:00}_{s.Suffix}", $"Slot limiter SL{i:00} – {s.Description}")));
        for (var i = 1; i <= MaxContacts; i++)
            list.AddRange(VSlotSuffixes.Select(s => new LinkParameterName($"VS{i:00}_{s.Suffix}", $"V-slot VS{i:00} – {s.Description}")));
        return list;
    }

    public static bool IsKnown(string name) => Known.Contains(name);

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    /// <summary>
    /// Predlogi imen po vrednostih: kota dobi ime parametra iz izračuna, če se absolutni vrednosti ujemata (tol. 1e-6 mm)
    /// in je ime za to vrednost eno samo. Pri <paramref name="oneToOne"/> mora biti tudi kota z isto vrednostjo ena sama;
    /// sicer (povezovanje, D40) lahko več kot dobi isto ime (npr. simetrični meri). Vrednosti 0 se ne predlagajo.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Suggest(IEnumerable<ModelDimension> model,
        IEnumerable<GeometryParameter> reference, IEnumerable<string> taken, bool oneToOne = true, double tolerance = 1e-6)
    {
        var used = new HashSet<string>(taken, StringComparer.Ordinal);
        var refs = reference.Where(r => IsKnown(r.Name) && !used.Contains(r.Name) && Math.Abs(r.Value) > 1e-9).ToList();
        var tentative = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in model)
        {
            if (Math.Abs(d.ValueMm) <= 1e-9 || IsKnown(d.Name)) continue;
            var hits = refs.Where(r => Math.Abs(Math.Abs(d.ValueMm) - Math.Abs(r.Value)) <= tolerance).ToList();
            if (hits.Count == 1) tentative[d.Name] = hits[0].Name;
        }
        if (!oneToOne) return tentative;
        var counts = tentative.Values.GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        return tentative.Where(t => counts[t.Value] == 1).ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
    }

    [GeneratedRegex(@"^\s*[-+]?(\d+([.,]\d*)?|[.,]\d+)([eE][-+]?\d+)?\s*(mm|cm|m|in|ft)?\s*$")]
    private static partial Regex ConstantExpression();

    /// <summary>Izraz kote je samo število (z enoto) – taka kota se sme povezati s parametrom.</summary>
    public static bool IsConstantExpression(string expression) => ConstantExpression().IsMatch(expression);

    /// <summary>
    /// Napake povezav kot s parametri (D40): ime iz seznama, ne sme biti ime kote, kota mora imeti konstanten izraz,
    /// obstoječi uporabniški parameter mora imeti enako vrednost, kote z istim imenom morajo imeti enako vrednost.
    /// </summary>
    public static IReadOnlyList<string> ValidateLinks(IReadOnlyList<DimensionLink> links,
        IReadOnlyDictionary<string, double> userParametersMm, IEnumerable<string> modelParameterNames, double tolerance = 1e-6)
    {
        var errors = new List<string>();
        var model = new HashSet<string>(modelParameterNames, StringComparer.OrdinalIgnoreCase);
        foreach (var l in links)
        {
            if (!Identifier().IsMatch(l.Target)) errors.Add($"{l.Dimension}: »{l.Target}« ni veljavno ime parametra.");
            else if (!IsKnown(l.Target)) errors.Add($"{l.Dimension}: »{l.Target}« ni ime iz seznama kalkulatorja (D40).");
            else if (model.Contains(l.Target)) errors.Add($"{l.Dimension}: »{l.Target}« je že ime kote v modelu.");
            else if (!IsConstantExpression(l.Expression))
                errors.Add($"{l.Dimension}: kota ima izraz »{l.Expression}« – povezati se sme samo kota s številsko vrednostjo.");
            else if (userParametersMm.TryGetValue(l.Target, out var existing) && Math.Abs(existing - l.ValueMm) > tolerance)
                errors.Add($"{l.Dimension}: parameter {l.Target} že obstaja z vrednostjo {existing:0.####} mm, kota ima {l.ValueMm:0.####} mm.");
        }
        foreach (var g in links.GroupBy(l => l.Target, StringComparer.Ordinal))
            if (g.Max(x => x.ValueMm) - g.Min(x => x.ValueMm) > tolerance)
                errors.Add($"{g.Key}: povezane kote imajo različne vrednosti ({string.Join(", ", g.Select(x => $"{x.Dimension} = {x.ValueMm:0.####}"))}).");
        return errors;
    }
}

/// <summary>Povezava kote (modelnega parametra) z imenom parametra kalkulatorja.</summary>
public sealed record DimensionLink(string Dimension, double ValueMm, string Expression, string Target);
