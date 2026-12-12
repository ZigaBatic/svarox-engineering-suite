using System.Xml;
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
}
