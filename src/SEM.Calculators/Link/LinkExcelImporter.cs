using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace SEM.Calculators.Link;

public sealed record LinkImportResult(LinkInputDocument? Document, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, string? WorkbookVersion);

/// <summary>
/// Uvoz vhodov iz Excela generic_3D_link_geometry.xlsx (D39): datoteka se samo bere (ZIP/XML, brez Excela), uporabijo se
/// shranjene vrednosti celic. Definicije in instance kontaktov se poiščejo po glavah tabel, zato so dodane vrstice podprte.
/// Manjkajoče vrednosti se ne dopolnijo – javijo se kot napaka.
/// </summary>
public static class LinkExcelImporter
{
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static LinkImportResult Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Read(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            return new(null, [$"Datoteke ni mogoče prebrati: {ex.Message}"], [], null);
        }
    }

    public static LinkImportResult Read(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var sheets = Sheets(zip);
        var errors = new List<string>();
        var warnings = new List<string>();
        foreach (var name in new[] { "Geometry_3D", "Calculator", "Solver_Adaptive" })
            if (!sheets.ContainsKey(name)) errors.Add($"Manjka list {name}.");
        if (errors.Count > 0) return new(null, errors, warnings, null);

        var g = sheets["Geometry_3D"];
        var calc = sheets["Calculator"];
        var solver = sheets["Solver_Adaptive"];
        sheets.TryGetValue("iLogic_Export", out var export);
        var version = export?.Text("A1") ?? g.Text("A1");
        if (version is null || !version.Contains("V8.38", StringComparison.Ordinal))
            warnings.Add($"Delovni zvezek ni V8.38 (»{version}«). Kalkulator je preverjen samo z V8.38 – preveri rezultate.");

        double Need(Sheet s, string cell, string label)
        {
            if (s.Number(cell) is { } v) return v;
            errors.Add($"{s.Name}!{cell} ({label}): ni število.");
            return 0;
        }
        double ByLabel(Sheet s, string labelStart, string valueColumn)
        {
            var row = s.FindRow("A", t => t.StartsWith(labelStart, StringComparison.OrdinalIgnoreCase));
            if (row is null) { errors.Add($"{s.Name}: ni vrstice »{labelStart}«."); return 0; }
            return Need(s, valueColumn + row, labelStart);
        }

        var body = new LinkBody(
            ByLabel(g, "Body height Z", "B"), ByLabel(g, "Body width X", "B"), ByLabel(g, "Top taper height XZ", "B"),
            ByLabel(g, "Top width X", "B"), ByLabel(g, "Bottom Z", "B"),
            Need(g, "E3", "Body width Y"), Need(g, "E5", "Top width Y"), Need(g, "E6", "Taper YZ start"));
        foreach (var (cell, label) in new[] { ("D3", "Body width Y"), ("D5", "Top width Y"), ("D6", "Taper YZ start") })
            if (g.Text(cell) != label) warnings.Add($"Geometry_3D!{cell}: pričakovana oznaka »{label}«, najdeno »{g.Text(cell)}«.");

        var shortVersion = version is null ? "" : System.Text.RegularExpressions.Regex.Match(version, @"V\d+(\.\d+)*").Value;
        var doc = new LinkInputDocument { Body = body, Description = $"Uvoz iz Excela {shortVersion}".Trim() };

        // Definicije: vrstice za glavami »Definition ID«, do prazne vrstice; vrsta iz stolpca C.
        var instancesHeader = calc.FindRow("A", t => t == "Active");
        int lastDefinitionRow = (instancesHeader ?? 200) - 1;
        bool bodyFound = false;
        for (int row = 1; row <= lastDefinitionRow; row++)
        {
            var id = calc.Text("A" + row);
            var type = calc.Text("C" + row);
            if (string.IsNullOrWhiteSpace(id) || id == "Definition ID" || type is null) continue;
            var name = calc.Text("B" + row) ?? type;
            double N(string col, string label) => Need(calc, col + row, $"{id} {label}");
            switch (type)
            {
                case "Body-Body":
                    if (!bodyFound) doc.BodyClearance = N("D", "Local clearance");
                    else warnings.Add($"Definicija {id}: dodatna Body-Body definicija se ne uporablja (Excel uporablja samo prvo).");
                    bodyFound = true;
                    break;
                case "Slot Limiter":
                    doc.SlotLimiters.Add(new SlotLimiterDefinition(id, name, N("D", "Slot X"), N("E", "Slot Z"), N("F", "Slot offset X"), N("G", "Slot offset Z"),
                        N("H", "Limiter X"), N("I", "Limiter Z"), N("J", "Limiter offset X"), N("K", "Limiter offset Z"), N("M", "dY"), N("O", "Thickness")));
                    break;
                case "V-Slot":
                    doc.VSlots.Add(new VSlotDefinition(id, name, N("D", "Outer X"), N("E", "Outer Z"), N("F", "Inner distance"), N("G", "Inner X"),
                        N("H", "Inner Z"), N("I", "Local clearance"), N("L", "dY"), N("O", "Thickness")));
                    break;
                default:
                    warnings.Add($"Definicija {id}: neznana vrsta »{type}« – preskočena.");
                    break;
            }
        }
        if (!bodyFound) errors.Add("Calculator: ni definicije Body-Body.");

        // Instance: vrstice pod glavo »Active«, dokler stolpec A vsebuje Y/N ali je prazen.
        if (instancesHeader is not { } header) errors.Add("Calculator: ni tabele instanc (glava »Active«).");
        else
            for (int row = header + 1; row < header + 200; row++)
            {
                var active = calc.Text("A" + row);
                if (active is not (null or "" or "Y" or "N")) break;
                var def = calc.Text("C" + row);
                if (string.IsNullOrWhiteSpace(def)) continue;
                var placement = (calc.Text("F" + row) ?? "Both").Replace('−', '-') switch
                {
                    "+Y" => YPlacement.PlusY,
                    "-Y" => YPlacement.MinusY,
                    "Both" or "" => YPlacement.Both,
                    var other => Unknown(other, row),
                };
                doc.Instances.Add(new ContactInstance(active == "Y", calc.Text("B" + row) ?? def, def,
                    calc.Number("E" + row) ?? 0, placement, calc.Number("H" + row) ?? 0));
            }

        YPlacement Unknown(string value, int row)
        {
            errors.Add($"Calculator!F{row}: neznana postavitev »{value}«.");
            return YPlacement.Both;
        }

        var strategy = solver.Text("B9");
        doc.Settings = new SolverSettings(
            Need(solver, "B3", "XY search min"), Need(solver, "B4", "XY search max"),
            Need(solver, "B5", "Z search min"), Need(solver, "B6", "Z search max"), Need(solver, "B7", "Coarse scan segments"),
            strategy == "Maximum feasible extension" ? PivotStrategy.MaximumFeasibleExtension : PivotStrategy.NominalClamped,
            Need(solver, "B10", "Nominal B pivot X"));
        if (solver.Text("A3") != "XY search min [deg]") warnings.Add($"Solver_Adaptive!A3: pričakovana oznaka »XY search min [deg]«.");

        doc.M9 = new M9Reference(
            ByLabel(calc, "Ammo pitch", "C"), ByLabel(calc, "FAN TIP max angle", "C"), ByLabel(calc, "FAN BUTT max angle", "C"),
            ByLabel(calc, "M9 pitch line X", "C"), ByLabel(calc, "M9 pitch line Z", "C"));
        doc.TargetAngle = export?.Number("B2") ?? 90;
        if (export?.Number("B2") is null) warnings.Add("iLogic_Export!B2 (ciljni kot) ni število – uporabljeno 90°.");

        var ids = doc.SlotLimiters.Select(x => x.Id).Concat(doc.VSlots.Select(x => x.Id)).Append(LinkInputDocument.BodyId).ToList();
        foreach (var dup in ids.GroupBy(x => x).Where(x => x.Count() > 1)) errors.Add($"Definicija {dup.Key} je podvojena.");
        foreach (var i in doc.Instances.Where(i => !ids.Contains(i.DefinitionId)))
            warnings.Add($"Instanca »{i.Name}«: definicija {i.DefinitionId} ne obstaja.");

        return errors.Count > 0 ? new(null, errors, warnings, version) : new(doc, errors, warnings, version);
    }

    private sealed class Sheet(string name, Dictionary<string, string> cells)
    {
        public string Name { get; } = name;
        public string? Text(string cell) => cells.TryGetValue(cell, out var v) ? v : null;
        public double? Number(string cell) =>
            cells.TryGetValue(cell, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

        public int? FindRow(string column, Func<string, bool> match)
        {
            int? best = null;
            foreach (var (cell, value) in cells)
            {
                if (!cell.StartsWith(column, StringComparison.Ordinal) || cell.Length <= column.Length || !char.IsDigit(cell[column.Length])) continue;
                if (!match(value)) continue;
                var row = int.Parse(cell[column.Length..], CultureInfo.InvariantCulture);
                if (best is null || row < best) best = row;
            }
            return best;
        }
    }

    private static Dictionary<string, Sheet> Sheets(ZipArchive zip)
    {
        XDocument Load(string entry)
        {
            var e = zip.GetEntry(entry) ?? throw new InvalidDataException($"Manjka del {entry}.");
            using var s = e.Open();
            return XDocument.Load(s);
        }
        var shared = zip.GetEntry("xl/sharedStrings.xml") is null ? [] :
            Load("xl/sharedStrings.xml").Root!.Elements(M + "si").Select(si => string.Concat(si.Descendants(M + "t").Select(t => t.Value))).ToList();
        var rels = Load("xl/_rels/workbook.xml.rels").Root!.Elements(P + "Relationship")
            .ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);
        var result = new Dictionary<string, Sheet>(StringComparer.Ordinal);
        foreach (var s in Load("xl/workbook.xml").Root!.Element(M + "sheets")!.Elements(M + "sheet"))
        {
            var target = rels[(string)s.Attribute(R + "id")!];
            var entry = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in Load(entry).Descendants(M + "c"))
            {
                var r = (string?)c.Attribute("r");
                if (r is null) continue;
                var t = (string?)c.Attribute("t");
                string? value = t switch
                {
                    "s" => c.Element(M + "v") is { } v && int.TryParse(v.Value, out var i) && i < shared.Count ? shared[i] : null,
                    "inlineStr" => string.Concat(c.Descendants(M + "t").Select(x => x.Value)),
                    "e" => null, // napaka (#N/A …)
                    _ => c.Element(M + "v")?.Value,
                };
                if (value is not null) cells[r] = value;
            }
            result[(string)s.Attribute("name")!] = new Sheet((string)s.Attribute("name")!, cells);
        }
        return result;
    }
}
