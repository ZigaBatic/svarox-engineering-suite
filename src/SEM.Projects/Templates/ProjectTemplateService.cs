using System.Data.Common;
using SEM.Core;
using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Domain.Projects;

namespace SEM.Projects.Templates;

public enum TemplateRegistrationState
{
    /// <summary>Predloge ni mogoče uporabiti (napake).</summary>
    Unusable,
    /// <summary>Verzija še ni v registru – vpiše se ob prvem novem projektu.</summary>
    NotRegistered,
    /// <summary>Verzija je v registru, vsebina enaka.</summary>
    Registered,
    /// <summary>Vsebina se je spremenila, verzija v template.json pa ne – povečati je treba Version.</summary>
    ChangedWithoutNewVersion,
}

public sealed record TemplateInspection(
    ProjectTemplate? Template,
    string? Checksum,
    TemplateRegistrationState State,
    IReadOnlyList<DiagnosticItem> Checks)
{
    public bool CanCreateProjects => Template is not null && State is TemplateRegistrationState.NotRegistered or TemplateRegistrationState.Registered;
}

/// <summary>
/// Projektna predloga iz ProjectTemplateRoot (D26, D27): branje, preverjanje (tudi IPJ), kontrolna vsota in register verzij.
/// <see cref="Inspect"/> samo bere; <see cref="EnsureRegistered"/> vpiše verzijo (kliče ga ustvarjanje projekta).
/// </summary>
public sealed class ProjectTemplateService(PathResolver paths, ProjectTemplateRepository? repository = null, TimeProvider? time = null)
{
    public const string TemplateRootKey = "ProjectTemplateRoot";

    private readonly ProjectTemplateRepository _repository = repository ?? new ProjectTemplateRepository();

    public TemplateInspection Inspect(DbConnection connection)
    {
        string root;
        try { root = paths.ResolveKey(TemplateRootKey); }
        catch (PathResolutionException ex)
        {
            return new(null, null, TemplateRegistrationState.Unusable, [new(DiagnosticSeverity.Error, "Projektna predloga", ex.Message)]);
        }

        var template = ProjectTemplate.Load(root, out var loadChecks);
        if (template is null)
            return new(null, null, TemplateRegistrationState.Unusable, loadChecks);

        var checks = new List<DiagnosticItem>
        {
            new(DiagnosticSeverity.Ok, "Projektna predloga", $"{template.DisplayName} ({template.Code}) v{template.Version} – {root}"),
        };
        checks.AddRange(template.Checks);
        if (template.IsUsable)
            checks.AddRange(CheckIpjFiles(template));

        if (checks.Any(c => c.Severity == DiagnosticSeverity.Error))
            return new(template, null, TemplateRegistrationState.Unusable, checks);

        var checksum = template.ComputeChecksum();
        var registered = _repository.FindVersion(connection, template.Code, template.Version);
        TemplateRegistrationState state;
        if (registered is null)
        {
            state = TemplateRegistrationState.NotRegistered;
            checks.Add(new(DiagnosticSeverity.Ok, "Register predlog", $"Verzija {template.Version} še ni v registru – vpiše se ob prvem novem projektu."));
        }
        else if (string.Equals(registered.Checksum, checksum, StringComparison.OrdinalIgnoreCase))
        {
            state = TemplateRegistrationState.Registered;
            checks.Add(new(DiagnosticSeverity.Ok, "Register predlog", $"Verzija {template.Version} je v registru (od {registered.ReleasedAt})."));
        }
        else
        {
            state = TemplateRegistrationState.ChangedWithoutNewVersion;
            checks.Add(new(DiagnosticSeverity.Error, "Register predlog",
                $"Vsebina predloge se je spremenila, verzija {template.Version} pa je že v registru z drugo vsebino. Povečaj Version v {ProjectTemplate.ManifestFileName} (npr. 1.0.1)."));
        }
        return new(template, checksum, state, checks);
    }

    /// <summary>
    /// Vrne predlogo in VersionID registrirane verzije; novo verzijo vpiše v transakciji klicatelja.
    /// Vsota se izračuna znova (predloga se med pregledom in ustvarjanjem lahko spremeni).
    /// </summary>
    public Result<(ProjectTemplate Template, string VersionId)> EnsureRegistered(DbConnection connection, DbTransaction transaction, string user)
    {
        var inspection = Inspect(connection);
        if (!inspection.CanCreateProjects)
        {
            var first = inspection.Checks.FirstOrDefault(c => c.Severity == DiagnosticSeverity.Error);
            return Result.Failure<(ProjectTemplate, string)>("TEMPLATE_UNUSABLE",
                $"Projektne predloge ni mogoče uporabiti: {first?.Check}: {first?.Detail} (podrobnosti v Diagnostiki).");
        }
        var template = inspection.Template!;
        var existing = _repository.FindVersion(connection, template.Code, template.Version, transaction);
        if (existing is not null)
            return Result.Success((template, existing.VersionID));

        var location = paths.Relativize(template.Root) ?? (TemplateRootKey, "");
        var versionId = _repository.InsertVersion(connection, transaction, template.Code, template.DisplayName, template.Version,
            location.RootKey, location.RelativePath, inspection.Checksum!, user, SqliteDatabaseProvider.UtcNow(time));
        return Result.Success((template, versionId));
    }

    /// <summary>
    /// IPJ v predlogi (D27): Workspace '.', brez absolutnih poti in brez knjižnic –
    /// poti do knjižnic so nastavljene v Inventorju (Application Options), ne v projektu.
    /// Ista datoteka je lahko predloga za obe vrsti projekta; preveri se enkrat.
    /// </summary>
    private static List<DiagnosticItem> CheckIpjFiles(ProjectTemplate template)
    {
        var result = new List<DiagnosticItem>();
        foreach (var group in template.Manifest.Ipj.GroupBy(p => p.Value.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase))
        {
            var rel = group.Key;
            var check = $"IPJ {Path.GetFileName(rel)}";
            IReadOnlyList<IpjPath> ipjPaths;
            try { ipjPaths = IpjInspector.ReadPaths(Path.Combine(template.Root, PathResolver.ToNative(rel))); }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                result.Add(new(DiagnosticSeverity.Error, check, ex.Message));
                continue;
            }

            foreach (var p in ipjPaths.Where(p => Path.IsPathRooted(PathResolver.ToNative(p.Path))))
                result.Add(new(DiagnosticSeverity.Error, check, $"Absolutna pot v IPJ ({p.PathType} »{p.Name}«: {p.Path}) – v projektih so dovoljene samo relativne poti."));

            var workspace = ipjPaths.FirstOrDefault(p => p.PathType.Equals("Workspace", StringComparison.OrdinalIgnoreCase));
            result.Add(workspace?.Path == "."
                ? new(DiagnosticSeverity.Ok, check, $"Workspace = '.' (za: {string.Join(", ", group.Select(p => p.Key))})")
                : new(DiagnosticSeverity.Warning, check, $"Workspace naj bo '.' (je »{workspace?.Path ?? "ni določen"}«)."));

            foreach (var lib in ipjPaths.Where(p => p.PathType.Equals("Library", StringComparison.OrdinalIgnoreCase)))
                result.Add(new(DiagnosticSeverity.Warning, check,
                    $"IPJ vsebuje knjižnico »{lib.Name}« ({lib.Path}). Knjižnice se nastavljajo v Inventorju (Application Options), ne v projektu (D27)."));
        }
        return result;
    }
}
