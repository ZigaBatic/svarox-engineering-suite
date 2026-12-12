using System.Xml;
using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using System.Xml.Linq;

namespace SEM.Projects.Templates;

/// <summary>Pot iz IPJ (element ProjectPaths/ProjectPath): vrsta (Workspace, Library …), ime in pot.</summary>
public sealed record IpjPath(string PathType, string Name, string Path);

/// <summary>
/// Branje IPJ (samo branje, brez Inventorja) za preverjanje predloge.
/// Format IPJ (XML, običajno UTF-16) ni uradno dokumentiran; zanašamo se samo na element
/// InventorProject/ProjectPaths/ProjectPath z atributom pathtype in podelementoma PathName, Path,
/// kot ga vsebuje obstoječi IPJ (30_12_7x99.ipj, schemarevid 14). Uradna validacija prek API v fazi 03.
/// </summary>
public static class IpjInspector
{
    public static IReadOnlyList<IpjPath> ReadPaths(string ipjFile)
    {
        XDocument doc;
        try
        {
            using var stream = File.OpenRead(ipjFile);
            doc = XDocument.Load(stream); // kodiranje iz XML deklaracije / BOM
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"IPJ ni berljiv XML: {ipjFile} ({ex.Message})", ex);
        }
        if (doc.Root?.Name.LocalName != "InventorProject")
            throw new InvalidDataException($"Datoteka ni Inventor projekt (manjka InventorProject): {ipjFile}");

        return doc.Root.Elements("ProjectPaths").Elements("ProjectPath")
            .Select(p => new IpjPath(
                (string?)p.Attribute("pathtype") ?? "",
                ((string?)p.Element("PathName") ?? "").Trim(),
                ((string?)p.Element("Path") ?? "").Trim()))
            .ToList();
    }

    /// <summary>
    /// Pravila D27 za IPJ projekta: Workspace '.', brez absolutnih poti (napaka), brez knjižnic (opozorilo –
    /// knjižnice so v Inventorju, Application Options). <paramref name="okDetail"/> dopolni sporočilo OK.
    /// </summary>
    public static List<DiagnosticItem> Check(string ipjFile, string check, string? okDetail = null)
    {
        var result = new List<DiagnosticItem>();
        IReadOnlyList<IpjPath> ipjPaths;
        try { ipjPaths = ReadPaths(ipjFile); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            result.Add(new(DiagnosticSeverity.Error, check, ex.Message));
            return result;
        }

        foreach (var p in ipjPaths.Where(p => Path.IsPathRooted(PathResolver.ToNative(p.Path))))
            result.Add(new(DiagnosticSeverity.Error, check, $"Absolutna pot v IPJ ({p.PathType} »{p.Name}«: {p.Path}) – v projektih so dovoljene samo relativne poti."));

        var workspace = ipjPaths.FirstOrDefault(p => p.PathType.Equals("Workspace", StringComparison.OrdinalIgnoreCase));
        result.Add(workspace?.Path == "."
            ? new(DiagnosticSeverity.Ok, check, "Workspace = '.'" + (okDetail is null ? "" : $" ({okDetail})"))
            : new(DiagnosticSeverity.Warning, check, $"Workspace naj bo '.' (je »{workspace?.Path ?? "ni določen"}«)."));

        foreach (var lib in ipjPaths.Where(p => p.PathType.Equals("Library", StringComparison.OrdinalIgnoreCase)))
            result.Add(new(DiagnosticSeverity.Warning, check,
                $"IPJ vsebuje knjižnico »{lib.Name}« ({lib.Path}). Knjižnice se nastavljajo v Inventorju (Application Options), ne v projektu (D27)."));
        return result;
    }
}
