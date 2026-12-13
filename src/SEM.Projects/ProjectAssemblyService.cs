using System.Globalization;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;
using SEM.Projects.Templates;

namespace SEM.Projects;

/// <summary>Sestav v strukturi projekta (D36): datoteka, Part Number, opisa in podsestavi.</summary>
public sealed record AssemblyNode(string File, string PartNumber, string? DescriptionSlo, string? DescriptionEng, IReadOnlyList<AssemblyNode> Children)
{
    /// <summary>Najprej podsestavi, nato sestav (vrstni red ustvarjanja).</summary>
    public IEnumerable<AssemblyNode> BottomUp() => Children.SelectMany(c => c.BottomUp()).Append(this);
}

public sealed record ProjectAssemblyPlan(ProjectListRow Project, string? TemplateFile, int Chutes, AssemblyNode? Main, IReadOnlyList<string> Errors)
{
    public bool CanCreate => Errors.Count == 0 && Main is not null && TemplateFile is not null;
    public IReadOnlyList<AssemblyNode> BottomUp => Main?.BottomUp().ToList() ?? [];
}

/// <summary>Zapis v CAD (Add-In prek Inventorja): ustvari sestave iz predloge v danem vrstnem redu (podsestavi pred nadrejenimi).</summary>
public interface IAssemblyCadWriter
{
    void Create(string templateFile, IReadOnlyList<AssemblyNode> bottomUp);
}

/// <summary>
/// Sestav projekta iz predloge (D36): struktura iz manifesta projektne predloge (razdelek Assembly), datoteke
/// <c>{ProjectNumber}-CC_LL_PP.iam</c> v mapi projekta. Obstoječih datotek nikoli ne prepiše; ob napaki pobriše samo svoje.
/// </summary>
public sealed class ProjectAssemblyService(
    SemConfiguration configuration,
    PathResolver paths,
    ProjectOpenService projects,
    IAuditTrail audit,
    ISemLogger? logger = null)
{
    public const string Module = "Projects";
    public const string DualFeedKey = "ProjectAssembly.DualFeedGroups";
    public const int MaxChutes = 99;
    private readonly ISemLogger _log = logger ?? NullLogger.Instance;

    public bool IsDualFeed(ProjectListRow p) =>
        configuration.GetStringList(DualFeedKey).Contains(p.GroupCode, StringComparer.OrdinalIgnoreCase);

    /// <summary>Razvojni projekt: 1 chute (dual feed 2); strankin: privzeto 1, uporabnik vpiše število.</summary>
    public int DefaultChutes(ProjectListRow p) => p.TypeCode == "DEV" && IsDualFeed(p) ? 2 : 1;

    /// <summary>Pot glavnega sestava projekta ali null, če predloga nima sestava (Add-In ob odprtju ponudi ustvarjanje, če ne obstaja).</summary>
    public string? MainAssemblyFile(ProjectListRow p) =>
        LoadAssembly(out _) is { Main: not null } a && projects.ProjectFolder(p) is { } folder
            ? Path.Combine(folder, PathResolver.ToNative(a.Folder), FileName(p, a.Main.Number, 1))
            : null;

    public ProjectAssemblyPlan? Prepare(string projectId, int? chutes = null)
    {
        var p = projects.Projects(includeClosed: true).FirstOrDefault(x => x.ProjectID == projectId);
        if (p is null) return null;
        var errors = new List<string>();
        var count = chutes ?? DefaultChutes(p);
        if (count is < 1 or > MaxChutes) errors.Add($"Število chutov mora biti med 1 in {MaxChutes}.");

        var a = LoadAssembly(out var problem);
        if (a is null) errors.Add(problem!);
        var folder = projects.ProjectFolder(p);
        if (folder is null || !Directory.Exists(folder)) errors.Add($"Mapa projekta ne obstaja: {folder ?? "(ni v registru)"}");

        string? template = null;
        try { template = Path.Combine(paths.ResolveKey("InventorTemplatesRoot"), a?.Template ?? ""); }
        catch (PathResolutionException ex) { errors.Add(ex.Message); }
        if (template is not null && a is not null && !File.Exists(template)) errors.Add($"Predloga sestava ne obstaja: {template}");
        if (errors.Count > 0 || a is null || folder is null) return new(p, template, count, null, errors);

        var cad = Path.Combine(folder, PathResolver.ToNative(a.Folder));
        if (!Directory.Exists(cad)) errors.Add($"Mapa ne obstaja: {cad}");
        AssemblyNode Build(AssemblyNodeManifest n, int chute) => new(
            Path.Combine(cad, FileName(p, n.Number, chute)),
            PartNumber(p, n.Number, chute),
            Expand(n.Description_SLO, chute), Expand(n.Description_ENG, chute),
            n.Children.Select(c => Build(c, chute)).ToList());
        var chuteNodes = Enumerable.Range(1, count).Select(i => Build(a.Chute!, i)).ToList();
        var main = Build(a.Main!, 1) with { Children = [.. chuteNodes] };

        foreach (var n in main.BottomUp())
            if (File.Exists(n.File)) errors.Add($"Datoteka že obstaja: {Path.GetFileName(n.File)} – sestav projekta se ne ustvari znova (nič se ne prepiše).");
        return new(p, template, count, main, errors);
    }

    public Result<IReadOnlyList<string>> Create(ProjectAssemblyPlan plan, IAssemblyCadWriter writer, string user)
    {
        if (!plan.CanCreate)
            return Result.Failure<IReadOnlyList<string>>("ASSEMBLY_BLOCKED", string.Join(Environment.NewLine, plan.Errors.DefaultIfEmpty("Sestava ni mogoče ustvariti.")));
        var files = plan.BottomUp.Select(n => n.File).ToList();
        var existing = files.Where(File.Exists).ToList();
        if (existing.Count > 0)
            return Result.Failure<IReadOnlyList<string>>("ASSEMBLY_EXISTS", $"Datoteka že obstaja: {Path.GetFileName(existing[0])} – nič ni spremenjeno.");

        using var op = _log.BeginOperation(Module, "CreateAssembly", project: plan.Project.ProjectNumber);
        try
        {
            writer.Create(plan.TemplateFile!, plan.BottomUp);
            var missing = files.FirstOrDefault(f => !File.Exists(f));
            if (missing is not null) throw new InvalidOperationException($"Inventor ni ustvaril datoteke {missing}.");
        }
        catch (Exception ex)
        {
            var removed = new List<string>();
            foreach (var f in files.Where(File.Exists))
            {
                try { File.Delete(f); removed.Add(f); }
                catch (Exception d) when (d is IOException or UnauthorizedAccessException) { _log.Error(Module, "Cleanup", d.Message); }
            }
            _log.Error(Module, "CreateAssembly", $"{plan.Project.ProjectNumber}: {ex.Message}");
            audit.Record(new AuditEvent(Module, "PROJECT_ASSEMBLY_CREATE", "FAILED")
            {
                EntityType = "Project", EntityId = plan.Project.ProjectID, ProjectId = plan.Project.ProjectID,
                Details = new { plan.Project.ProjectNumber, Error = ex.Message, Removed = removed },
            });
            return Result.Failure<IReadOnlyList<string>>("ASSEMBLY_FAILED", $"Sestava ni bilo mogoče ustvariti: {ex.Message}\nUstvarjene datoteke so pobrisane.");
        }

        audit.Record(new AuditEvent(Module, "PROJECT_ASSEMBLY_CREATE", "OK")
        {
            EntityType = "Project", EntityId = plan.Project.ProjectID, ProjectId = plan.Project.ProjectID,
            Details = new { plan.Project.ProjectNumber, plan.Chutes, Files = files.Select(Path.GetFileName).ToArray() },
        });
        op.Complete($"{plan.Project.ProjectNumber}: {files.Count} sestavov, chutov {plan.Chutes}");
        return Result.Success<IReadOnlyList<string>>(files);
    }

    private AssemblyTemplateManifest? LoadAssembly(out string? problem)
    {
        problem = null;
        string root;
        try { root = paths.ResolveKey(ProjectTemplateService.TemplateRootKey); }
        catch (PathResolutionException ex) { problem = ex.Message; return null; }
        var template = ProjectTemplate.Load(root, out var checks);
        if (template is null || !template.IsUsable)
        {
            problem = "Projektna predloga ni uporabna: " + string.Join("; ", checks.Where(c => c.Severity == SEM.Core.Diagnostics.DiagnosticSeverity.Error).Select(c => c.Detail));
            return null;
        }
        if (template.Manifest.Assembly is null)
        {
            problem = $"Manifest projektne predloge ({ProjectTemplate.ManifestFileName}) nima razdelka Assembly (D36).";
            return null;
        }
        return template.Manifest.Assembly;
    }

    private static string Chute(int chute) => chute.ToString("00", CultureInfo.InvariantCulture);

    private static string Number(string template, int chute) =>
        template.Replace(ProjectTemplate.ChuteToken, Chute(chute), StringComparison.Ordinal);

    public static string PartNumber(ProjectListRow p, string template, int chute) => $"{p.ProjectNumber}-{Number(template, chute)}";

    private static string FileName(ProjectListRow p, string template, int chute) => PartNumber(p, template, chute) + ".iam";

    private static string? Expand(string? text, int chute) =>
        text?.Replace(ProjectTemplate.ChuteToken, Chute(chute), StringComparison.Ordinal)
             .Replace(ProjectTemplate.ChuteNumberToken, chute.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
