using SEM.Core.Diagnostics;

namespace SEM.Projects.Documents;

public enum ReferenceOrigin { ActiveProject, OtherProject, Library, ContentCenter, Templates, Other, Missing }

/// <summary>Datoteka, ki jo dokument referencira (neposredno ali posredno), kot jo prebere Add-In.</summary>
public sealed record ReferencedFile(string FullFileName, bool Missing, bool IsContentCenter, string? PartNumber, int Occurrences);

public sealed record ReferenceEntry(ReferencedFile File, ReferenceOrigin Origin, string? ProjectNumber);

public sealed record ReferenceReport(IReadOnlyList<ReferenceEntry> Entries, IReadOnlyList<DiagnosticItem> Checks)
{
    public int Count(ReferenceOrigin origin) => Entries.Count(e => e.Origin == origin);
}

/// <summary>
/// Pregled referenc (03d, samo branje): izvor vsake datoteke – aktivni projekt, drug projekt, knjižnica
/// (01_Master_modeli), Content Center, predloge, drugje – in manjkajoče reference.
/// Datoteke izven projekta in knjižnice so opozorilo (D21: izdan chute ima samo knjižnične komponente).
/// </summary>
public sealed class ReferenceAnalyzer(CadDocumentInspector inspector, ProjectOpenService projects, string? contentCenterPath)
{
    public ReferenceReport Analyze(IReadOnlyList<ReferencedFile> files, string? activeIpj)
    {
        var active = projects.FindByIpj(activeIpj);
        var entries = files.Select(f => Classify(f, active?.ProjectID))
            .OrderBy(e => e.Origin).ThenBy(e => e.File.FullFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var checks = new List<DiagnosticItem>();
        foreach (var m in entries.Where(e => e.Origin == ReferenceOrigin.Missing))
            checks.Add(new(DiagnosticSeverity.Error, "Manjka", m.File.FullFileName));

        var others = entries.Count(e => e.Origin == ReferenceOrigin.Other);
        if (others > 0)
            checks.Add(new(DiagnosticSeverity.Warning, "Drugje", $"{others} datotek ni v projektu, knjižnici ali Content Centru."));
        var otherProjects = entries.Where(e => e.Origin == ReferenceOrigin.OtherProject).Select(e => e.ProjectNumber).Distinct().ToList();
        if (otherProjects.Count > 0)
            checks.Add(new(DiagnosticSeverity.Warning, "Drug projekt",
                $"Reference na datoteke drugih projektov: {string.Join(", ", otherProjects)}. Skupni kosi spadajo v knjižnico (D15)."));
        var templates = entries.Count(e => e.Origin == ReferenceOrigin.Templates);
        if (templates > 0)
            checks.Add(new(DiagnosticSeverity.Warning, "Predloga", $"{templates} komponent je kar datoteka predloge (02_Templates)."));
        if (active is null)
            checks.Add(new(DiagnosticSeverity.Warning, "Aktivni projekt", "aktivni IPJ ni v registru – »aktivni projekt« ni določen."));

        if (checks.All(c => c.Severity == DiagnosticSeverity.Ok))
            checks.Add(new(DiagnosticSeverity.Ok, "Reference", $"vseh {entries.Count} datotek je najdenih, v projektu, knjižnici ali Content Centru."));
        return new ReferenceReport(entries, checks);
    }

    private ReferenceEntry Classify(ReferencedFile f, string? activeProjectId)
    {
        if (f.Missing) return new(f, ReferenceOrigin.Missing, null);
        if (f.IsContentCenter || CadDocumentInspector.Under(Path.GetFullPath(f.FullFileName), contentCenterPath))
            return new(f, ReferenceOrigin.ContentCenter, null);

        var (location, project) = inspector.Locate(f.FullFileName);
        return location switch
        {
            CadLocation.Library => new(f, ReferenceOrigin.Library, null),
            CadLocation.Templates => new(f, ReferenceOrigin.Templates, null),
            CadLocation.Project when project!.ProjectID == activeProjectId => new(f, ReferenceOrigin.ActiveProject, project.ProjectNumber),
            CadLocation.Project => new(f, ReferenceOrigin.OtherProject, project!.ProjectNumber),
            _ => new(f, ReferenceOrigin.Other, null),
        };
    }
}
