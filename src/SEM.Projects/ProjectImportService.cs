using System.Globalization;
using SEM.Core;
using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Logging;
using SEM.Projects.Templates;
using SEM.Storage;

namespace SEM.Projects;

public enum ImportMode
{
    /// <summary>Samo vpis v register – datoteke se ne spreminjajo.</summary>
    InPlace,
    /// <summary>Ureditev po pravilih (D13, D26): premik v mapo &lt;številka&gt;-&lt;naziv&gt;, poenotena imena map, IPJ, manjkajoče iz predloge.</summary>
    Reorganize,
}

/// <summary>
/// Uvoz obstoječega projekta. Kind in skupina izhajata iz številke (npr. R30_0001 → razvojni, skupina 30).
/// Razvojni: <see cref="Title"/>; strankin: obstoječa ali nova stranka (D28).
/// </summary>
public sealed record ProjectImportRequest(
    string SourceFolder,
    ImportMode Mode,
    string ProjectNumber,
    string? Title = null,
    string? CustomerId = null,
    NewCustomer? NewCustomer = null,
    string? FolderTitle = null,
    bool AddMissingFromTemplate = true,
    bool CreateIpjIfMissing = true);

public enum ImportOperationKind { CreateDirectory, Move, CopyFromTemplate }

/// <summary>Ena operacija ureditve (absolutne poti, v vrstnem redu izvedbe).</summary>
public sealed record ImportOperation(ImportOperationKind Kind, string? Source, string Target)
{
    public string Description => Kind switch
    {
        ImportOperationKind.CreateDirectory => $"Nova mapa: {Target}",
        ImportOperationKind.Move => Path.GetDirectoryName(Source) == Path.GetDirectoryName(Target)
            ? $"Preimenuj: {Source} → {Path.GetFileName(Target)}"
            : $"Premakni: {Source} → {Target}",
        _ => $"Iz predloge: {Target}",
    };
}

public sealed record ProjectImportPreview(
    ProjectNumber? Number,
    string? Title,
    string? ProjectFolder,
    string? IpjFile,
    string? BackupFile,
    IReadOnlyList<ImportOperation> Operations,
    IReadOnlyList<Error> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanImport => Errors.Count == 0;
}

public sealed record ImportedProject(
    string ProjectId,
    ProjectNumber Number,
    string Title,
    string ProjectFolder,
    string? IpjFile,
    string? BackupFile,
    int Operations,
    bool CustomerCreated);

/// <summary>
/// Uvoz obstoječega projekta (faza 02e, O-5).
/// Na mestu: samo register. Z ureditvijo: suhi tek (seznam operacij) → preverjanje (Inventor zaprt, ni zaklenjenih datotek)
/// → ZIP varnostna kopija → izvedba → register v transakciji → Audit. Ob napaki se izvedene operacije razveljavijo
/// (premiki nazaj, odstranijo se samo lastne nove mape in kopije); če razveljavitev ne uspe → RECOVERY_REQUIRED.
/// Nič obstoječega se ne prepiše in ne izbriše.
/// </summary>
public sealed class ProjectImportService(
    PathResolver paths,
    NumberingRules rules,
    IStorageProvider storage,
    IDatabaseProvider database,
    IAuditTrail audit,
    string fallbackBackupRoot,
    ISemLogger? logger = null,
    TimeProvider? time = null,
    Func<bool>? isInventorRunning = null)
{
    public const string Module = "Projects";
    public const string BackupRootKey = "BackupRoot";

    private readonly ISemLogger _log = logger ?? NullLogger.Instance;
    private readonly ProjectRepository _projects = new();
    private readonly ProjectCounterRepository _counters = new();
    private readonly ProjectNumberService _numbers = new(rules, time: time);
    private readonly ProjectInputResolver _inputs = new(rules);
    private readonly ProjectTemplateService _templates = new(paths, time: time);
    private readonly Func<bool> _isInventorRunning = isInventorRunning ?? ProjectRegisterService.InventorProcessRunning;

    private sealed record Plan(
        ProjectNumber Number,
        ProjectInputs Inputs,
        string ProjectFolder,
        string? IpjFile,
        List<ImportOperation> Operations,
        string? BackupSource);

    public ProjectImportPreview Preview(ProjectImportRequest request)
    {
        var plan = BuildPlan(request, out var errors, out var warnings);
        string? backup = plan?.BackupSource is null ? null : BackupFile(plan.Number, warnings);
        return new(plan?.Number, plan?.Inputs.Title, plan?.ProjectFolder, plan?.IpjFile, backup,
            plan?.Operations ?? [], errors, warnings);
    }

    public Result<ImportedProject> Import(ProjectImportRequest request, string user)
    {
        using var op = _log.BeginOperation(Module, "ImportProject");
        var plan = BuildPlan(request, out var errors, out var warnings);
        if (plan is null || errors.Count > 0)
        {
            var e = errors.FirstOrDefault() ?? new Error("PROJECT_IMPORT_INVALID", "Uvoza ni mogoče izvesti.");
            op.Fail(e.Message);
            return Result.Failure<ImportedProject>(e.Code, e.Message);
        }

        // Varnostna kopija pred kakršnokoli spremembo datotek.
        string? backupFile = null;
        if (plan.BackupSource is not null && plan.Operations.Count > 0)
        {
            backupFile = BackupFile(plan.Number, []);
            try
            {
                var expected = Directory.EnumerateFiles(plan.BackupSource, "*", SearchOption.AllDirectories).Count();
                var archived = storage.CreateZip(plan.BackupSource, backupFile);
                if (archived != expected)
                    return Fail(new("PROJECT_BACKUP_INCOMPLETE", $"Varnostna kopija ni popolna ({archived} od {expected} datotek): {backupFile}. Nič ni spremenjeno."));
                _log.Info(Module, "ImportProject", $"Varnostna kopija: {backupFile} ({archived} datotek).");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return Fail(new("PROJECT_BACKUP_FAILED", $"Varnostne kopije ni bilo mogoče narediti ({ex.Message}). Nič ni spremenjeno."));
            }
        }

        var details = new
        {
            request.Mode, ProjectNumber = plan.Number.Value, plan.Inputs.Title, Source = request.SourceFolder, plan.ProjectFolder, plan.IpjFile,
            BackupFile = backupFile, Operations = plan.Operations.Select(o => o.Description).ToArray(),
        };
        var now = SqliteDatabaseProvider.UtcNow(time);
        var projectId = Guid.NewGuid().ToString();
        var done = new List<ImportOperation>();

        using var connection = database.OpenConnection();
        using var tx = connection.BeginTransaction();
        try
        {
            var claimed = _numbers.ClaimExisting(connection, tx, plan.Number.Value, user);
            if (claimed.IsFailure) { tx.Rollback(); return Fail(claimed.Error!, details); }

            var customerId = plan.Inputs.Customer?.CustomerID;
            if (plan.Inputs.NewCustomer is { } nc)
                customerId = _projects.InsertCustomer(connection, tx, nc.Name, nc.Country, nc.Contact, user, now);

            foreach (var o in plan.Operations)
            {
                Execute(o);
                done.Add(o);
            }

            var rel = paths.Relativize(plan.ProjectFolder);
            var ipjRel = plan.IpjFile is null ? null : PathResolver.ToCanonical(Path.GetRelativePath(plan.ProjectFolder, plan.IpjFile));
            _projects.InsertProject(connection, tx, new NewProjectRow(projectId, plan.Number.Value, plan.Number.GroupCode, plan.Number.Kind.Code(),
                plan.Inputs.Title, customerId, null, rel?.RootKey, rel?.RelativePath, ipjRel), user, now);
            tx.Commit();

            if (plan.Inputs.NewCustomer is not null)
                audit.Record(new AuditEvent(Module, "CUSTOMER_CREATE", "OK") { EntityType = "Customer", EntityId = customerId, Details = new { plan.Inputs.NewCustomer.Name } });
            audit.Record(new AuditEvent(Module, "PROJECT_IMPORT", "OK") { EntityType = "Project", EntityId = projectId, ProjectId = projectId, Details = details });
            op.Complete($"{plan.Number} ({request.Mode}) → {plan.ProjectFolder}; operacij {done.Count}.");
            return Result.Success(new ImportedProject(projectId, plan.Number, plan.Inputs.Title, plan.ProjectFolder, plan.IpjFile, backupFile,
                done.Count, plan.Inputs.NewCustomer is not null));
        }
        catch (Exception ex)
        {
            _log.Error(Module, "ImportProject", $"Uvoz {plan.Number} ni uspel po {done.Count} operacijah – razveljavljam.", ex);
            try { tx.Rollback(); } catch (Exception rb) { _log.Error(Module, "ImportProject", "Rollback ni uspel.", rb); }

            var notUndone = Undo(done);
            if (notUndone.Count == 0)
            {
                audit.Record(new AuditEvent(Module, "PROJECT_IMPORT", "FAILED") { EntityType = "Project", Details = new { details, Error = ex.Message, Undone = done.Count } });
                op.Fail(ex.Message, ex);
                return Result.Failure<ImportedProject>("PROJECT_IMPORT_FAILED",
                    $"Uvoz ni uspel: {ex.Message} Vse spremembe map so razveljavljene, register ni spremenjen." +
                    (backupFile is null ? "" : $" Varnostna kopija: {backupFile}"));
            }
            audit.Record(new AuditEvent(Module, "RECOVERY_REQUIRED", "ERROR")
                { EntityType = "Project", Details = new { details, Error = ex.Message, NotUndone = notUndone.Select(o => o.Description).ToArray() } });
            op.Fail(ex.Message, ex);
            return Result.Failure<ImportedProject>("PROJECT_RECOVERY_REQUIRED",
                $"Uvoz ni uspel ({ex.Message}) in {notUndone.Count} operacij ni bilo mogoče razveljaviti: " +
                string.Join("; ", notUndone.Take(5).Select(o => o.Description)) +
                $". Register ni spremenjen. Varnostna kopija: {backupFile ?? "(ni)"}. Preveri mapo ročno.");
        }

        Result<ImportedProject> Fail(Error error, object? d = null)
        {
            audit.Record(new AuditEvent(Module, "PROJECT_IMPORT", "FAILED") { EntityType = "Project", Details = new { Details = d, error } });
            op.Fail(error.Message);
            return Result.Failure<ImportedProject>(error.Code, error.Message);
        }
    }

    private void Execute(ImportOperation o)
    {
        switch (o.Kind)
        {
            case ImportOperationKind.CreateDirectory:
                if (storage.DirectoryExists(o.Target) || storage.FileExists(o.Target)) throw new IOException($"Cilj že obstaja: {o.Target}");
                storage.CreateDirectory(o.Target);
                break;
            case ImportOperationKind.CopyFromTemplate:
                storage.CopyFile(o.Source!, o.Target);
                break;
            case ImportOperationKind.Move:
                MoveEntry(o.Source!, o.Target);
                break;
        }
    }

    private void MoveEntry(string source, string target)
    {
        var isDir = storage.DirectoryExists(source);
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            // Sprememba samo velikih/malih črk: prek začasnega imena.
            var temp = target + ".sem_rename_" + Guid.NewGuid().ToString("N")[..6];
            Move(source, temp);
            Move(temp, target);
            return;
        }
        Move(source, target);

        void Move(string a, string b)
        {
            if (isDir) storage.MoveDirectory(a, b);
            else
            {
                if (storage.FileExists(b) || storage.DirectoryExists(b)) throw new IOException($"Cilj že obstaja: {b}");
                storage.MoveFile(a, b);
            }
        }
    }

    /// <summary>Razveljavi izvedene operacije v obratnem vrstnem redu. Vrne tiste, ki jih ni bilo mogoče razveljaviti.</summary>
    private List<ImportOperation> Undo(List<ImportOperation> done)
    {
        var failed = new List<ImportOperation>();
        for (var i = done.Count - 1; i >= 0; i--)
        {
            var o = done[i];
            try
            {
                switch (o.Kind)
                {
                    case ImportOperationKind.Move:
                        MoveEntry(o.Target, o.Source!);
                        break;
                    case ImportOperationKind.CopyFromTemplate:
                        storage.DeleteFile(o.Target); // lastna kopija iz predloge
                        break;
                    case ImportOperationKind.CreateDirectory:
                        if (storage.ListEntries(o.Target).Count == 0) storage.DeleteDirectory(o.Target); // samo lastna, prazna
                        else failed.Add(o);
                        break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Error(Module, "ImportProject", $"Razveljavitev ni uspela: {o.Description}", ex);
                failed.Add(o);
            }
        }
        return failed;
    }

    private string BackupFile(ProjectNumber number, List<string> warnings)
    {
        string root;
        try
        {
            root = paths.ResolveKey(BackupRootKey);
            if (!storage.DirectoryExists(root))
            {
                warnings.Add($"Mapa {BackupRootKey} ne obstaja ({root}) – varnostna kopija gre lokalno.");
                root = fallbackBackupRoot;
            }
        }
        catch (PathResolutionException) { root = fallbackBackupRoot; }
        var stamp = (time ?? TimeProvider.System).GetLocalNow().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        return Path.Combine(root, "Projects", $"{number.Value}_uvoz_{stamp}.zip");
    }

    private static string Norm(string name) => name.Trim().Replace(' ', '_').Replace('-', '_').ToLowerInvariant();

    private Plan? BuildPlan(ProjectImportRequest r, out List<Error> errors, out List<string> warnings)
    {
        errors = [];
        warnings = [];

        var parsed = rules.Parse(r.ProjectNumber?.Trim());
        if (parsed.IsFailure) { errors.Add(parsed.Error!); return null; }
        var number = parsed.Value;

        var source = string.IsNullOrWhiteSpace(r.SourceFolder) ? "" : PathResolver.Normalize(r.SourceFolder);
        if (source.Length == 0 || !storage.DirectoryExists(source))
        {
            errors.Add(new("IMPORT_SOURCE_MISSING", $"Mapa projekta ne obstaja: {r.SourceFolder}"));
            return null;
        }
        if (paths.Relativize(source) is null)
        {
            errors.Add(new("IMPORT_SOURCE_OUTSIDE", $"Mapa ni pod osnovno lokacijo (StorageRoot): {source}"));
            return null;
        }

        using var c = database.OpenConnection();
        var inputs = _inputs.Resolve(c, null, number.Kind, number.GroupCode, r.Title, r.CustomerId, r.NewCustomer, r.FolderTitle, requireActiveGroup: false);
        if (inputs.IsFailure) { errors.Add(inputs.Error!); return null; }
        var group = inputs.Value!.Group;

        if (_counters.ProjectNumberExists(c, number.Value))
            errors.Add(new("PROJECT_NUMBER_EXISTS", $"Projekt {number} je že v registru."));
        var srcRel = paths.Relativize(source);
        if (srcRel is not null && _projects.ProjectAtLocation(c, srcRel.Value.RootKey, srcRel.Value.RelativePath) is { } at)
            errors.Add(new("PROJECT_LOCATION_REGISTERED", $"Mapa je v registru že zapisana za projekt {at}."));

        string groupFolder;
        try { groupFolder = paths.ResolveKey(number.Kind.ProjectsRootKey(), new Dictionary<string, string> { ["GroupFolder"] = group.FolderName }); }
        catch (PathResolutionException ex) { errors.Add(new("PROJECT_ROOT_UNRESOLVED", ex.Message)); return null; }
        var isGroupFolder = string.Equals(source, PathResolver.Normalize(groupFolder), PathResolver.PathComparison);

        // Ali izbrana mapa sploh je projekt (in ne njegova podmapa, npr. 02_CAD\01_CAD).
        var projectsRoot = paths.ResolveKey("ProjectsRoot");
        for (var parent = Path.GetDirectoryName(source); parent is not null && PathResolver.IsSameOrUnder(parent, projectsRoot)
                 && !string.Equals(parent, projectsRoot, PathResolver.PathComparison); parent = Path.GetDirectoryName(parent))
        {
            if (LooksLikeProject(parent))
            {
                errors.Add(new("IMPORT_SOURCE_INSIDE_PROJECT", $"Izbrana mapa je podmapa projekta {parent} – izberi mapo projekta (tisto, ki vsebuje 02_CAD)."));
                return null;
            }
        }
        if (!LooksLikeProject(source))
        {
            errors.Add(new("IMPORT_SOURCE_NOT_PROJECT", $"Mapa {source} ne izgleda kot projekt (ne vsebuje 02_CAD ali IPJ) – izberi mapo projekta."));
            return null;
        }

        if (r.Mode == ImportMode.InPlace)
        {
            if (isGroupFolder)
                errors.Add(new("IMPORT_SOURCE_IS_GROUP", "Izbrana mapa je mapa skupine (projekt leži neposredno v njej) – uporabi »Uvoz z ureditvijo«."));
            if (!string.Equals(Path.GetDirectoryName(source), PathResolver.Normalize(groupFolder), PathResolver.PathComparison))
                warnings.Add($"Mapa ni v mapi skupine {group.FolderName} ({groupFolder}).");
            if (!Path.GetFileName(source).StartsWith(number.Value, StringComparison.OrdinalIgnoreCase))
                warnings.Add($"Ime mape »{Path.GetFileName(source)}« se ne začne s številko {number} – za ureditev uporabi »Uvoz z ureditvijo« ali kasneje »Preimenuj mapo«.");
            var ipj = FindIpj(source, warnings, errors);
            if (ipj is null) warnings.Add("IPJ v 02_CAD ni najden – projekt bo vpisan brez IPJ.");
            return new Plan(number, inputs.Value, source, ipj, [], null);
        }

        // ── Uvoz z ureditvijo ─────────────────────────────────────────────
        var folderName = rules.FolderName(number, inputs.Value.FolderTitle);
        if (folderName.IsFailure) { errors.Add(folderName.Error!); return null; }
        var target = Path.Combine(groupFolder, folderName.Value!);
        var ops = new List<ImportOperation>();

        // Vsebina, ki postane projekt: entries (ime → ime v cilju). Pri mapi skupine se premaknejo vsi vnosi razen drugih projektov.
        var sourceEntries = storage.ListEntries(source).ToList();
        if (isGroupFolder)
        {
            var projectsInGroup = sourceEntries.Where(e => rules.Parse(e.Split('-')[0]).IsSuccess || e.EndsWith(ProjectCreationService.TempSuffix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var e in projectsInGroup) warnings.Add($"»{e}« je projekt ali začasna mapa – ostane, kjer je.");
            sourceEntries = sourceEntries.Except(projectsInGroup).ToList();
            if (sourceEntries.Count == 0) { errors.Add(new("IMPORT_SOURCE_EMPTY", "V mapi skupine ni vsebine za uvoz.")); return null; }
            if (storage.DirectoryExists(target) || storage.FileExists(target)) { errors.Add(new("PROJECT_FOLDER_EXISTS", $"Mapa že obstaja: {target}")); return null; }
            ops.Add(new(ImportOperationKind.CreateDirectory, null, target));
            foreach (var e in sourceEntries.Order(StringComparer.OrdinalIgnoreCase))
                ops.Add(new(ImportOperationKind.Move, Path.Combine(source, e), Path.Combine(target, e)));
        }
        else if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(source, target, StringComparison.Ordinal))
                ops.Add(new(ImportOperationKind.Move, source, target));
        }
        else
        {
            if (PathResolver.IsSameOrUnder(target, source))
            {
                errors.Add(new("IMPORT_TARGET_INSIDE_SOURCE", $"Cilj {target} je znotraj izbrane mape – izberi mapo projekta ali mapo skupine."));
                return null;
            }
            if (storage.DirectoryExists(target) || storage.FileExists(target)) { errors.Add(new("PROJECT_FOLDER_EXISTS", $"Mapa že obstaja: {target}")); return null; }
            if (!storage.DirectoryExists(groupFolder)) ops.Add(new(ImportOperationKind.CreateDirectory, null, groupFolder));
            ops.Add(new(ImportOperationKind.Move, source, target));
        }

        // Poenotena imena map po predlogi (npr. »01_Projektno Vodenje« → »01_Projektno_vodenje«) in manjkajoče iz predloge.
        // Obstoječe stanje se bere iz izvorne mape, operacije pa se nanašajo na cilj (po premiku).
        string SourcePathOf(string relFromProjectRoot) => Path.Combine(source, PathResolver.ToNative(relFromProjectRoot));

        var inspection = _templates.Inspect(c);
        ProjectTemplate? template = inspection.CanCreateProjects ? inspection.Template : null;
        if (template is null && (r.AddMissingFromTemplate || r.CreateIpjIfMissing))
        {
            var first = inspection.Checks.FirstOrDefault(x => x.Severity == DiagnosticSeverity.Error);
            errors.Add(new("TEMPLATE_UNUSABLE", $"Projektne predloge ni mogoče uporabiti: {first?.Check}: {first?.Detail}"));
            return new Plan(number, inputs.Value, target, null, ops, source);
        }

        // actual: relativna pot v izvoru (dejanska imena) → relativna pot v cilju (poenotena imena).
        var renamedDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [""] = "" };
        var missingDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var copyPlan = template?.BuildCopyPlan(number.Kind, number, folderName.Value!) ?? [];
        foreach (var dir in copyPlan.Where(p => p.IsDirectory).Select(p => p.Target))
        {
            var parent = dir.Contains('/') ? dir[..dir.LastIndexOf('/')] : "";
            var name = dir[(dir.LastIndexOf('/') + 1)..];
            if (missingDirs.Contains(parent) || !renamedDirs.TryGetValue(parent, out var parentActual))
            {
                missingDirs.Add(dir);
                if (r.AddMissingFromTemplate) ops.Add(new(ImportOperationKind.CreateDirectory, null, Path.Combine(target, PathResolver.ToNative(dir))));
                continue;
            }
            var parentSource = SourcePathOf(parentActual);
            var entries = storage.DirectoryExists(parentSource)
                ? storage.ListEntries(parentSource).Where(e => storage.DirectoryExists(Path.Combine(parentSource, e))).ToList()
                : [];
            if (parentActual.Length == 0 && isGroupFolder) entries = entries.Intersect(sourceEntries, StringComparer.OrdinalIgnoreCase).ToList();
            var exact = entries.FirstOrDefault(e => e == name);
            var similar = exact ?? entries.FirstOrDefault(e => Norm(e) == Norm(name));
            if (similar is null)
            {
                missingDirs.Add(dir);
                if (r.AddMissingFromTemplate) ops.Add(new(ImportOperationKind.CreateDirectory, null, Path.Combine(target, PathResolver.ToNative(dir))));
                continue;
            }
            renamedDirs[dir] = parentActual.Length == 0 ? similar : parentActual + "/" + similar;
            if (similar != name)
                ops.Add(new(ImportOperationKind.Move, Path.Combine(target, PathResolver.ToNative(parent), similar), Path.Combine(target, PathResolver.ToNative(dir))));
        }

        // IPJ: en IPJ v 02_CAD → preimenovanje v <mapa>.ipj; brez IPJ → kopija predloge (če izbrano); več IPJ → napaka.
        var cadTemplate = copyPlan.FirstOrDefault(p => !p.IsDirectory && p.Target.EndsWith(".ipj", StringComparison.OrdinalIgnoreCase));
        var cadDir = cadTemplate is null ? "02_CAD" : cadTemplate.Target[..Math.Max(0, cadTemplate.Target.LastIndexOf('/'))];
        var ipjTarget = Path.Combine(target, PathResolver.ToNative(cadDir), folderName.Value + ".ipj");
        string? ipjFinal = null;
        string? existingIpj = renamedDirs.TryGetValue(cadDir, out var cadActual) ? FindIpj(SourcePathOf(cadActual), warnings, errors, inCad: true) : null;
        if (existingIpj is not null)
        {
            ipjFinal = ipjTarget;
            if (!string.Equals(Path.GetFileName(existingIpj), Path.GetFileName(ipjTarget), StringComparison.Ordinal))
                ops.Add(new(ImportOperationKind.Move, Path.Combine(target, PathResolver.ToNative(cadDir), Path.GetFileName(existingIpj)), ipjTarget));
        }
        else if (r.CreateIpjIfMissing && cadTemplate is not null)
        {
            ipjFinal = ipjTarget;
            ops.Add(new(ImportOperationKind.CopyFromTemplate, Path.Combine(template!.Root, PathResolver.ToNative(cadTemplate.Source)), ipjTarget));
        }
        else warnings.Add("IPJ ne obstaja in se ne ustvari – projekt bo vpisan brez IPJ.");

        // Manjkajoče datoteke iz predloge (npr. <številka>_Opis_projekta.docx) – samo, če cilj ne obstaja.
        if (r.AddMissingFromTemplate && template is not null)
        {
            foreach (var f in copyPlan.Where(p => !p.IsDirectory && p != cadTemplate))
            {
                var parent = f.Target.Contains('/') ? f.Target[..f.Target.LastIndexOf('/')] : "";
                var exists = !missingDirs.Contains(parent) && renamedDirs.TryGetValue(parent, out var pa)
                             && storage.FileExists(Path.Combine(SourcePathOf(pa), Path.GetFileName(f.Target)));
                if (!exists)
                    ops.Add(new(ImportOperationKind.CopyFromTemplate, Path.Combine(template.Root, PathResolver.ToNative(f.Source)), Path.Combine(target, PathResolver.ToNative(f.Target))));
            }
        }

        // Preverjanje pred izvedbo (ne pri suhem teku samo za prikaz – napaka prepreči izvedbo).
        if (errors.Count == 0 && ops.Count > 0)
        {
            if (_isInventorRunning())
                errors.Add(new("INVENTOR_RUNNING", "Inventor je odprt. Zapri Inventor (shrani in zapri vse dokumente), nato ponovi."));
            // Pri mapi skupine samo vsebina, ki se premika (drugi projekti v skupini niso del uvoza).
            var moving = sourceEntries.Select(e => Path.Combine(source, e)).ToList();
            var locked = storage.FindLockedFiles(source)
                .Where(f => !isGroupFolder || moving.Any(m => PathResolver.IsSameOrUnder(f, m)))
                .ToList();
            if (locked.Count > 0)
                errors.Add(new("PROJECT_FILES_LOCKED",
                    $"Datoteke so odprte v drugem programu ({locked.Count}): {string.Join(", ", locked.Take(5).Select(f => Path.GetRelativePath(source, f)))}{(locked.Count > 5 ? " …" : "")}"));
            warnings.Add("Po ureditvi v Inventorju dodaj nov IPJ (Projects → Browse) in odpri glavni sestav – preveri reference.");
        }
        if (ops.Count == 0) warnings.Add("Mapa je že urejena – izvede se samo vpis v register.");

        return new Plan(number, inputs.Value, target, ipjFinal, ops, isGroupFolder || ops.Count > 0 ? source : null);
    }

    /// <summary>Projekt = mapa z 02_CAD (ne glede na velike črke/presledke) ali IPJ neposredno v njej.</summary>
    private bool LooksLikeProject(string folder) =>
        storage.DirectoryExists(folder) && storage.ListEntries(folder).Any(e =>
            Norm(e) == "02_cad" && storage.DirectoryExists(Path.Combine(folder, e)) || e.EndsWith(".ipj", StringComparison.OrdinalIgnoreCase));

    /// <summary>IPJ v mapi (pri projektu v njeni podmapi 02_CAD). Več IPJ = napaka (ni jasno, katerega uporabiti).</summary>
    private string? FindIpj(string folder, List<string> warnings, List<Error> errors, bool inCad = false)
    {
        var cad = inCad ? folder : Path.Combine(folder, "02_CAD");
        if (!storage.DirectoryExists(cad)) return null;
        var ipjs = storage.ListEntries(cad).Where(e => e.EndsWith(".ipj", StringComparison.OrdinalIgnoreCase)).ToList();
        if (ipjs.Count > 1)
        {
            errors.Add(new("IMPORT_MULTIPLE_IPJ", $"V {cad} je več IPJ ({string.Join(", ", ipjs)}) – pusti samo enega."));
            return null;
        }
        return ipjs.Count == 1 ? Path.Combine(cad, ipjs[0]) : null;
    }
}
