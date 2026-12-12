using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Projects.Templates;

namespace SEM.Projects;

/// <summary>Projekt, pripravljen za odpiranje v Inventorju (03b). Napake ustavijo odpiranje, opozorila ne.</summary>
public sealed record ProjectOpenPlan(ProjectListRow Project, string? Folder, string? IpjFile, IReadOnlyList<DiagnosticItem> Checks)
{
    public bool CanOpen => IpjFile is not null && Checks.All(c => c.Severity != DiagnosticSeverity.Error);
    public IEnumerable<DiagnosticItem> Errors => Checks.Where(c => c.Severity == DiagnosticSeverity.Error);
    public IEnumerable<DiagnosticItem> Warnings => Checks.Where(c => c.Severity == DiagnosticSeverity.Warning);
}

/// <summary>
/// Izbira projekta za Inventor (faza 03b): seznam iz registra, preverjanje mape in IPJ (D27), iskanje projekta po IPJ.
/// Samo branje – baze in datotek ne spreminja; aktivacijo v Inventorju izvede Add-In.
/// </summary>
public sealed class ProjectOpenService(PathResolver paths, IDatabaseProvider database)
{
    private readonly ProjectRepository _repo = new();

    /// <summary>Projekti registra; zaključeni/arhivirani samo na zahtevo.</summary>
    public IReadOnlyList<ProjectListRow> Projects(bool includeClosed)
    {
        using var c = database.OpenConnection();
        var all = _repo.Projects(c);
        if (includeClosed) return all;
        var closed = _repo.Statuses(c).Where(s => s.IsClosed).Select(s => s.Code).ToHashSet(StringComparer.Ordinal);
        return all.Where(p => !closed.Contains(p.StatusCode)).ToList();
    }

    public string? ProjectFolder(ProjectListRow p)
    {
        if (p.RootKey is null || p.RelativePath is null) return null;
        try { return paths.Resolve(p.RootKey, p.RelativePath); }
        catch (PathResolutionException) { return null; }
    }

    public string? IpjFile(ProjectListRow p) =>
        ProjectFolder(p) is { } folder && !string.IsNullOrEmpty(p.IpjRelativePath)
            ? Path.Combine(folder, PathResolver.ToNative(p.IpjRelativePath))
            : null;

    public ProjectOpenPlan? Prepare(string projectId)
    {
        ProjectListRow? project;
        using (var c = database.OpenConnection())
            project = _repo.FindProject(c, projectId);
        if (project is null) return null;

        var checks = new List<DiagnosticItem>();
        var folder = ProjectFolder(project);
        var ipj = IpjFile(project);
        const string check = "Projekt";

        if (folder is null)
            checks.Add(new(DiagnosticSeverity.Error, check, "Lokacija projekta ni zapisana ali je ni mogoče razrešiti (StorageRoot?)."));
        else if (!Directory.Exists(folder))
            checks.Add(new(DiagnosticSeverity.Error, check, $"Mapa projekta ne obstaja: {folder}"));
        else if (string.IsNullOrEmpty(project.IpjRelativePath))
            checks.Add(new(DiagnosticSeverity.Error, check, "Projekt nima IPJ (npr. projekt brez Inventorja) – v Inventorju ga ni mogoče aktivirati."));
        else if (!File.Exists(ipj))
            checks.Add(new(DiagnosticSeverity.Error, check, $"IPJ ne obstaja: {ipj}"));
        else
            checks.AddRange(IpjInspector.Check(ipj!, $"IPJ {Path.GetFileName(ipj)}"));

        return new ProjectOpenPlan(project, folder, ipj, checks);
    }

    /// <summary>Projekt registra, ki mu pripada IPJ (npr. aktivni projekt v Inventorju); null, če ga ni.</summary>
    public ProjectListRow? FindByIpj(string? ipjFile)
    {
        if (string.IsNullOrWhiteSpace(ipjFile)) return null;
        string target;
        try { target = Path.GetFullPath(ipjFile); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        return Projects(includeClosed: true).FirstOrDefault(p =>
            IpjFile(p) is { } f && string.Equals(Path.GetFullPath(f), target, StringComparison.OrdinalIgnoreCase));
    }
}
