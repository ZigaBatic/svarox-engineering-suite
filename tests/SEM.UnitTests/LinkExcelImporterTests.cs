using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using SEM.Calculators.Link;

namespace SEM.UnitTests;

/// <summary>Uvoz vhodov linka iz Excela (D39) na majhnem delovnem zvezku z enako razporeditvijo celic kot V8.38.</summary>
public class LinkExcelImporterTests
{
    private static readonly string Cases = Path.Combine(AppContext.BaseDirectory, "LinkReference", "cases");

    [Fact]
    public void Imports_all_inputs_including_added_definition_rows()
    {
        var source = LinkInputDocument.Parse(File.ReadAllText(Path.Combine(Cases, "N04_enostranski.json")));
        // Dodatna vrstica definicije (Excel omogoča dodajanje limiterjev) in instanca nanjo.
        source.SlotLimiters.Add(new SlotLimiterDefinition("SL03", "Slot Limiter", 9, 4, 7, 0.2, 0.5, 2.8, -3, 0.1, 6, 0.5));
        source.Instances.Add(new ContactInstance(false, "Dodatni limiter", "SL03", 0.5, YPlacement.Both, -20));

        using var xlsx = Workbook(source, "iLogic Export — V8.38 (test)");
        var r = LinkExcelImporter.Read(xlsx);
        Assert.Empty(r.Errors);
        Assert.Empty(r.Warnings);
        var doc = r.Document!;
        Assert.Equal("Uvoz iz Excela V8.38", doc.Description);
        Assert.Equal(source.Body, doc.Body);
        Assert.Equal(source.SlotLimiters, doc.SlotLimiters);
        Assert.Equal(source.VSlots, doc.VSlots);
        Assert.Equal(source.Instances, doc.Instances);
        Assert.Equal(source.Settings, doc.Settings);
        Assert.Equal(source.M9, doc.M9);
        Assert.Equal(source.TargetAngle, doc.TargetAngle);
        Assert.Equal(source.BodyClearance, doc.BodyClearance);

        var a = LinkCalculation.Run(source.ToInput());
        var b = LinkCalculation.Run(doc.ToInput());
        Assert.Equal(a.Directions.Select(d => d.Angle), b.Directions.Select(d => d.Angle));
        Assert.Contains(b.Geometry, g => g.Name == "SL03_Slot_X" && g.Value == 9);
    }

    [Fact]
    public void Missing_values_are_errors_and_other_versions_warn()
    {
        var source = LinkInputDocument.Parse(File.ReadAllText(Path.Combine(Cases, "N01_osnovni.json")));
        using var xlsx = Workbook(source, "iLogic Export — V8.40", blankCell: ("Geometry_3D", "E5"));
        var r = LinkExcelImporter.Read(xlsx);
        Assert.Null(r.Document);
        Assert.Contains(r.Errors, e => e.Contains("Geometry_3D!E5"));
        Assert.Contains(r.Warnings, w => w.Contains("ni V8.38"));
    }

    // ── Sestavljanje delovnega zvezka (samo celice, ki jih bere uvoz) ──────────────────────────────

    private static MemoryStream Workbook(LinkInputDocument d, string version, (string Sheet, string Cell)? blankCell = null)
    {
        var sheets = new Dictionary<string, Dictionary<string, object>>
        {
            ["Geometry_3D"] = new(), ["Calculator"] = new(), ["Solver_Adaptive"] = new(), ["iLogic_Export"] = new(),
        };
        var g = sheets["Geometry_3D"];
        g["A1"] = "3D Link Geometry — V8.24";
        (string, string, double)[] body =
        [
            ("A3", "Body height Z", d.Body.HeightZ), ("A4", "Body width X", d.Body.WidthX), ("A5", "Top taper height XZ", d.Body.TopTaperHeightXZ),
            ("A6", "Top width X", d.Body.TopWidthX), ("A7", "Bottom Z", d.Body.BottomZ),
        ];
        foreach (var (cell, label, value) in body) { g[cell] = label; g["B" + cell[1..]] = value; }
        g["D3"] = "Body width Y"; g["E3"] = d.Body.WidthY;
        g["D5"] = "Top width Y"; g["E5"] = d.Body.TopWidthY;
        g["D6"] = "Taper YZ start"; g["E6"] = d.Body.TaperYZStart;

        var c = sheets["Calculator"];
        int row = 2;
        c["A" + row] = "Definition ID"; row++;
        c["A" + row] = LinkInputDocument.BodyId; c["B" + row] = "Body-Body"; c["C" + row] = "Body-Body"; c["D" + row] = d.BodyClearance; row += 2;
        c["A" + row] = "Definition ID"; row++;
        foreach (var s in d.SlotLimiters)
        {
            c["A" + row] = s.Id; c["B" + row] = s.Name; c["C" + row] = "Slot Limiter";
            double[] v = [s.SlotX, s.SlotZ, s.SlotOffsetX, s.SlotOffsetZ, s.LimiterX, s.LimiterZ, s.LimiterOffsetX, s.LimiterOffsetZ];
            for (int n = 0; n < v.Length; n++) c[(char)('D' + n) + row.ToString(CultureInfo.InvariantCulture)] = v[n];
            c["L" + row] = 0; c["M" + row] = s.DY; c["N" + row] = "opomba"; c["O" + row] = s.Thickness;
            row++;
        }
        row++;
        c["A" + row] = "Definition ID"; row++;
        foreach (var v in d.VSlots)
        {
            c["A" + row] = v.Id; c["B" + row] = v.Name; c["C" + row] = "V-Slot";
            c["D" + row] = v.OuterX; c["E" + row] = v.OuterZ; c["F" + row] = v.InnerDistance; c["G" + row] = v.InnerX; c["H" + row] = v.InnerZ;
            c["I" + row] = v.Clearance; c["J" + row] = "Outer point ↔ Inner point"; c["L" + row] = v.DY; c["O" + row] = v.Thickness;
            row++;
        }
        row += 2;
        c["A" + row] = "Kontakti — active contact instances"; row++;
        c["A" + row] = "Active"; c["B" + row] = "Contact name"; row++;
        foreach (var i in d.Instances)
        {
            c["A" + row] = i.Active ? "Y" : "N"; c["B" + row] = i.Name; c["C" + row] = i.DefinitionId; c["E" + row] = i.RefX;
            c["F" + row] = i.Placement switch { YPlacement.PlusY => "+Y", YPlacement.MinusY => "−Y", _ => "Both" };
            c["H" + row] = i.RefZ;
            row++;
        }
        c["A" + (row + 1)] = "Prazna vrstica";
        row += 4;
        c["A" + row] = "12.7 mm M9 ammunition compatibility — Y fan check";
        (string, double)[] m9 =
        [
            ("Ammo pitch (center-to-center)", d.M9.Pitch), ("FAN TIP max angle", d.M9.FanTipMax), ("FAN BUTT max angle", d.M9.FanButtMax),
            ("M9 pitch line X (link frame)", d.M9.PitchLineX), ("M9 pitch line Y (link frame)", 0), ("M9 pitch line Z (link frame)", d.M9.PitchLineZ),
        ];
        foreach (var (label, value) in m9) { row++; c["A" + row] = label; c["C" + row] = value; }

        var s2 = sheets["Solver_Adaptive"];
        s2["A3"] = "XY search min [deg]";
        var st = d.Settings;
        s2["B3"] = st.XySearchMin; s2["B4"] = st.XySearchMax; s2["B5"] = st.ZSearchMin; s2["B6"] = st.ZSearchMax; s2["B7"] = st.CoarseSegments;
        s2["B8"] = 14; s2["B9"] = st.Strategy == PivotStrategy.MaximumFeasibleExtension ? "Maximum feasible extension" : "Nominal clamped";
        s2["B10"] = st.NominalPivotX;
        sheets["iLogic_Export"]["A1"] = version;
        sheets["iLogic_Export"]["B2"] = d.TargetAngle;
        if (blankCell is { } blank) sheets[blank.Sheet].Remove(blank.Cell);

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            var names = sheets.Keys.ToList();
            Entry("xl/workbook.xml",
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>" +
                string.Concat(names.Select((n, i) => $"<sheet name=\"{n}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            Entry("xl/_rels/workbook.xml.rels",
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                string.Concat(names.Select((n, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) + "</Relationships>");
            for (int i = 0; i < names.Count; i++)
            {
                var sb = new StringBuilder("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row>");
                foreach (var (cell, value) in sheets[names[i]])
                    sb.Append(value is string text
                        ? $"<c r=\"{cell}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(text)}</t></is></c>"
                        : $"<c r=\"{cell}\"><v>{Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)}</v></c>");
                sb.Append("</row></sheetData></worksheet>");
                Entry($"xl/worksheets/sheet{i + 1}.xml", sb.ToString());
            }
        }
        ms.Position = 0;
        return ms;
    }
}
