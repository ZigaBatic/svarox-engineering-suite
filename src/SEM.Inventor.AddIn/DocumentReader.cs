using System.Globalization;
using System.Runtime.InteropServices;
using Inventor;
using SEM.Projects.Documents;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Prebere odprt dokument v <see cref="CadDocumentSnapshot"/> (samo branje – nič ne nastavlja, ne shranjuje).
/// Podtipi (SubType) so objavljeni GUID-i iz Inventor SDK (DocCLSIDs.h).
/// </summary>
internal static class DocumentReader
{
    private const string SheetMetalSubType = "{9C464203-9BAE-11D3-8BAD-0060B0CE6BB4}";
    private const string WeldmentSubType = "{28EC8354-9024-440F-A8A2-0E0E55D635B0}";

    private static readonly (string InternalSet, string Set)[] Sets =
    [
        ("Design Tracking Properties", CadDocumentSnapshot.DesignTracking),
        ("Inventor Summary Information", CadDocumentSnapshot.Summary),
        ("Inventor User Defined Properties", CadDocumentSnapshot.Custom),
    ];

    public static CadDocumentSnapshot Read(Document doc)
    {
        var kind = Kind(doc);
        string? active = null;
        var states = new List<string>();
        string? material = null;

        ModelStates? modelStates = doc switch
        {
            PartDocument part => part.ComponentDefinition.ModelStates,
            AssemblyDocument asm => asm.ComponentDefinition.ModelStates,
            _ => null,
        };
        if (modelStates is not null)
        {
            active = modelStates.ActiveModelState?.Name;
            foreach (ModelState s in modelStates) states.Add(s.Name);
        }
        if (doc is PartDocument p)
        {
            try { material = p.ActiveMaterial?.DisplayName; }
            catch (COMException) { material = null; }
        }

        var props = new List<CadProperty>();
        foreach (var (internalSet, set) in Sets)
        {
            PropertySet ps;
            try { ps = doc.PropertySets[internalSet]; }
            catch (COMException) { continue; }
            foreach (Property prop in ps)
            {
                string? value;
                try { value = Format(prop.Value); }
                catch (COMException) { value = null; }
                props.Add(new CadProperty(set, prop.Name, value));
            }
        }

        var file = string.IsNullOrEmpty(doc.FullFileName) ? null : doc.FullFileName;
        return new CadDocumentSnapshot(file, kind, doc.Dirty, active, states, material, props);
    }

    private static CadDocumentKind Kind(Document doc) => doc.DocumentType switch
    {
        DocumentTypeEnum.kPartDocumentObject => SameGuid(doc.SubType, SheetMetalSubType) ? CadDocumentKind.SheetMetal : CadDocumentKind.Part,
        DocumentTypeEnum.kAssemblyDocumentObject => SameGuid(doc.SubType, WeldmentSubType) ? CadDocumentKind.Weldment : CadDocumentKind.Assembly,
        DocumentTypeEnum.kDrawingDocumentObject => CadDocumentKind.Drawing,
        DocumentTypeEnum.kPresentationDocumentObject => CadDocumentKind.Presentation,
        _ => CadDocumentKind.Other,
    };

    private static bool SameGuid(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string? Format(object? value) => value switch
    {
        null => null,
        DateTime d => d.ToString("dd. MM. yyyy", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
