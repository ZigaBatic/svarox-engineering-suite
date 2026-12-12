using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Database;

namespace SEM.Projects.Documents;

public enum CadDocumentKind { Part, SheetMetal, Assembly, Weldment, Drawing, Presentation, Other }

public enum CadLocation { Unsaved, Project, Library, Templates, Other }

/// <summary>Ena iProperty: skupina (Design Tracking, Summary, Custom …), ime, vrednost kot besedilo.</summary>
public sealed record CadProperty(string Set, string Name, string? Value);

/// <summary>Podatki odprtega dokumenta, kot jih prebere Add-In (brez Inventor tipov – testabilno).</summary>
public sealed record CadDocumentSnapshot(
    string? FullFileName,
    CadDocumentKind Kind,
    bool Dirty,
    string? ActiveModelState,
    IReadOnlyList<string> ModelStates,
    string? Material,
    IReadOnlyList<CadProperty> Properties)
{
    public const string DesignTracking = "Design Tracking";
    public const string Summary = "Summary";
    public const string Custom = "Custom";

    public string? Get(string set, string name) =>
        Properties.FirstOrDefault(p => p.Set == set && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;

    public bool Has(string set, string name) =>
        Properties.Any(p => p.Set == set && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool IsModel => Kind is CadDocumentKind.Part or CadDocumentKind.SheetMetal or CadDocumentKind.Assembly or CadDocumentKind.Weldment;
}

public sealed record CadDocumentAnalysis(CadLocation Location, ProjectListRow? Project, bool FromActiveProject, IReadOnlyList<DiagnosticItem> Checks);

/// <summary>
/// Pregled aktivnega dokumenta (03c, samo branje): kje je datoteka (projekt / knjižnica / predloge / drugje)
/// in ali ima iProperties, ki jih postavi predloga (pravilo Pripravi_predlogo; seznam v konfiguraciji
/// <c>CadProperties.RequiredCustom</c>), ter D14 (Description = Description_SLO).
/// </summary>
public sealed class CadDocumentInspector(PathResolver paths, ProjectOpenService projects, IReadOnlyList<string> requiredCustom)
{
    public const string RequiredCustomKey = "CadProperties.RequiredCustom";

    // Register se prebere enkrat na pregled (sestav ima lahko več sto datotek).
    private List<(ProjectListRow Project, string? Folder)>? _projectFolders;

    public CadDocumentAnalysis Analyze(CadDocumentSnapshot doc, string? activeIpj)
    {
        var checks = new List<DiagnosticItem>();
        var (location, project) = Locate(doc.FullFileName);
        var activeProject = projects.FindByIpj(activeIpj);
        var fromActive = project is not null && activeProject?.ProjectID == project.ProjectID;

        switch (location)
        {
            case CadLocation.Unsaved:
                checks.Add(new(DiagnosticSeverity.Warning, "Lokacija", "Dokument še ni shranjen."));
                break;
            case CadLocation.Other:
                checks.Add(new(DiagnosticSeverity.Warning, "Lokacija", "Datoteka ni v projektu iz registra ne v knjižnici (01_Master_modeli)."));
                break;
            case CadLocation.Project when !fromActive:
                checks.Add(new(DiagnosticSeverity.Warning, "Lokacija",
                    $"Dokument je iz projekta {project!.ProjectNumber}, aktiven pa je {(activeProject is null ? "projekt, ki ni v registru" : activeProject.ProjectNumber)}."));
                break;
            default:
                checks.Add(new(DiagnosticSeverity.Ok, "Lokacija", Describe(location, project)));
                break;
        }

        if (doc.IsModel)
            CheckProperties(doc, location, checks);
        return new CadDocumentAnalysis(location, project, fromActive, checks);
    }

    private void CheckProperties(CadDocumentSnapshot doc, CadLocation location, List<DiagnosticItem> checks)
    {
        var missing = requiredCustom.Where(n => !doc.Has(CadDocumentSnapshot.Custom, n)).ToList();
        checks.Add(missing.Count == 0
            ? new(DiagnosticSeverity.Ok, "iProperties predloge", string.Join(", ", requiredCustom))
            : new(DiagnosticSeverity.Warning, "iProperties predloge",
                $"Manjka: {string.Join(", ", missing)} (dokument ni iz predloge SVAROX ali je star)."));

        var description = doc.Get(CadDocumentSnapshot.DesignTracking, "Description") ?? "";
        var slo = doc.Get(CadDocumentSnapshot.Custom, "Description_SLO");
        if (slo is not null && slo.Length > 0 && !string.Equals(description, slo, StringComparison.Ordinal))
            checks.Add(new(DiagnosticSeverity.Warning, "Naziv (D14)", $"Description »{description}« ≠ Description_SLO »{slo}«."));

        if (location == CadLocation.Templates) return; // predloga ima Part Number prazen po zasnovi

        var partNumber = doc.Get(CadDocumentSnapshot.DesignTracking, "Part Number");
        var fileName = Path.GetFileNameWithoutExtension(doc.FullFileName);
        if (string.IsNullOrWhiteSpace(partNumber))
            checks.Add(new(DiagnosticSeverity.Warning, "Part Number", "ni vpisan."));
        else if (fileName is not null && !string.Equals(partNumber, fileName, StringComparison.OrdinalIgnoreCase))
            checks.Add(new(DiagnosticSeverity.Warning, "Part Number", $"»{partNumber}« se razlikuje od imena datoteke »{fileName}«."));

        if (string.IsNullOrWhiteSpace(doc.Get(CadDocumentSnapshot.Summary, "Revision Number")))
            checks.Add(new(DiagnosticSeverity.Warning, "Revision Number", "ni vpisan."));
    }

    public (CadLocation Location, ProjectListRow? Project) Locate(string? fullFileName)
    {
        if (string.IsNullOrWhiteSpace(fullFileName)) return (CadLocation.Unsaved, null);
        var file = Path.GetFullPath(fullFileName);
        if (Under(file, TryResolve("MasterModelsRoot"))) return (CadLocation.Library, null);
        if (Under(file, TryResolve("InventorTemplatesRoot"))) return (CadLocation.Templates, null);

        _projectFolders ??= projects.Projects(includeClosed: true)
            .Select(p => (Project: p, Folder: projects.ProjectFolder(p)))
            .ToList();
        var project = _projectFolders
            .Where(x => Under(file, x.Folder))
            .OrderByDescending(x => x.Folder!.Length)
            .Select(x => x.Project)
            .FirstOrDefault();
        return project is null ? (CadLocation.Other, null) : (CadLocation.Project, project);
    }

    private static string Describe(CadLocation location, ProjectListRow? project) => location switch
    {
        CadLocation.Project => $"projekt {project!.ProjectNumber} – {project.Title} (aktiven)",
        CadLocation.Library => "knjižnica (01_Master_modeli)",
        CadLocation.Templates => "predloge Inventorja (02_Templates)",
        _ => location.ToString(),
    };

    private string? TryResolve(string key)
    {
        try { return paths.ResolveKey(key); }
        catch (PathResolutionException) { return null; }
    }

    internal static bool Under(string file, string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return false;
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return file.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
