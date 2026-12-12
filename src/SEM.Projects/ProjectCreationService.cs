using System.Data.Common;
using SEM.Core;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Logging;
using SEM.Projects.Templates;
using SEM.Storage;

namespace SEM.Projects;

/// <summary>Nova stranka, vnesena v čarovniku (D28: naziv + država + kontakt).</summary>
public sealed record NewCustomer(string Name, string? Country, string? Contact);

/// <summary>
/// Zahteva za nov projekt. Razvojni: <see cref="Title"/>. Strankin: obstoječa stranka (<see cref="CustomerId"/>)
/// ali nova (<see cref="NewCustomer"/>); naziv projekta = naziv stranke (D28).
/// <see cref="FolderTitle"/>: ročno skrajšan zapis naziva za ime mape (D25); prazno = iz naziva.
/// </summary>
public sealed record ProjectCreationRequest(
    ProjectKind Kind,
    string GroupCode,
    string? Title = null,
    string? CustomerId = null,
    NewCustomer? NewCustomer = null,
    string? FolderTitle = null);

/// <summary>Predogled pred ustvarjanjem. Številka je samo predlog – prava se dodeli ob ustvarjanju.</summary>
public sealed record ProjectCreationPreview(
    ProjectNumber? Number,
    string? FolderTitle,
    string? FolderName,
    string? ProjectFolder,
    string? IpjFile,
    string? TemplateVersion,
    IReadOnlyList<Error> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanCreate => Errors.Count == 0;
}

public sealed record CreatedProject(
    string ProjectId,
    ProjectNumber Number,
    string Title,
    string ProjectFolder,
    string IpjFile,
    string TemplateVersion,
    string? CustomerId,
    bool CustomerCreated,
    bool GroupFolderCreated);

/// <summary>
/// New Project Wizard – servis (SRS 12, ARCHITECTURE §5):
/// validacija → transakcija (rezervacija številke, register predloge, nova stranka) → kopija predloge v &lt;cilj&gt;.tmp
/// → preimenovanje v končno mapo → zapis v register → commit → Audit.
/// Napaka pred preimenovanjem: izbriše se samo lastna .tmp mapa, rollback. Napaka po preimenovanju: mapa ostane,
/// Audit RECOVERY_REQUIRED in jasno sporočilo. Obstoječe mape se nikoli ne prepišejo, ne premikajo in ne brišejo.
/// </summary>
public sealed class ProjectCreationService(
    PathResolver paths,
    NumberingRules rules,
    IStorageProvider storage,
    IDatabaseProvider database,
    IAuditTrail audit,
    ISemLogger? logger = null,
    TimeProvider? time = null)
{
    public const string Module = "Projects";
    public const string TempSuffix = ".tmp";

    private readonly ISemLogger _log = logger ?? NullLogger.Instance;
    private readonly ProjectRepository _projects = new();
    private readonly ProjectNumberService _numbers = new(rules, time: time);
    private readonly ProjectTemplateService _templates = new(paths, time: time);

    private sealed record Inputs(ProjectGroupRow Group, string Title, CustomerRow? Customer, NewCustomer? NewCustomer, string FolderTitle);

    private sealed record Location(string GroupFolder, bool GroupFolderExists, string FolderName, string ProjectFolder, string TempFolder);

    /// <summary>Predogled (samo branje): številka, ime mape, pot, IPJ, napake in opozorila.</summary>
    public ProjectCreationPreview Preview(ProjectCreationRequest request)
    {
        var errors = new List<Error>();
        var warnings = new List<string>();
        using var connection = database.OpenConnection();

        var inputs = ResolveInputs(connection, null, request);
        if (inputs.IsFailure)
            return new(null, null, null, null, null, null, [inputs.Error!], warnings);
        var (group, _, _, _, folderTitle) = inputs.Value!;

        string? templateVersion = null;
        var inspection = _templates.Inspect(connection);
        if (inspection.CanCreateProjects) templateVersion = inspection.Template!.Version;
        else
        {
            var first = inspection.Checks.FirstOrDefault(c => c.Severity == Core.Diagnostics.DiagnosticSeverity.Error);
            errors.Add(new("TEMPLATE_UNUSABLE", $"Projektne predloge ni mogoče uporabiti: {first?.Check}: {first?.Detail} (podrobnosti v Diagnostiki)."));
        }

        var number = _numbers.PreviewNext(connection, request.Kind, group.GroupCode);
        if (number.IsFailure)
            return new(null, folderTitle, null, null, null, templateVersion, [.. errors, number.Error!], warnings);

        var location = CheckLocation(connection, null, request.Kind, group, number.Value, folderTitle);
        if (location.IsFailure)
            return new(number.Value, folderTitle, null, null, null, templateVersion, [.. errors, location.Error!], warnings);
        var loc = location.Value!;
        if (!loc.GroupFolderExists)
            warnings.Add($"Mapa skupine ne obstaja in bo ustvarjena: {loc.GroupFolder}");
        if (inputs.Value!.NewCustomer is not null)
            warnings.Add($"Nova stranka »{inputs.Value.NewCustomer.Name}« bo dodana v register strank.");

        return new(number.Value, folderTitle, loc.FolderName, loc.ProjectFolder,
            Path.Combine(loc.ProjectFolder, "02_CAD", loc.FolderName + ".ipj"), templateVersion, errors, warnings);
    }

    /// <summary>Ustvari projekt. Poslovne napake vrne kot Result; nič obstoječega ne prepiše.</summary>
    public Result<CreatedProject> Create(ProjectCreationRequest request, string user)
    {
        using var op = _log.BeginOperation(Module, "CreateProject");
        var result = CreateCore(request, user, out var auditDetails, out var recovery);

        if (result.IsSuccess)
        {
            var p = result.Value!;
            if (p.CustomerCreated)
                audit.Record(new AuditEvent(Module, "CUSTOMER_CREATE", "OK")
                    { EntityType = "Customer", EntityId = p.CustomerId, Details = new { request.NewCustomer!.Name, request.NewCustomer.Country } });
            audit.Record(new AuditEvent(Module, "PROJECT_CREATE", "OK")
                { EntityType = "Project", EntityId = p.ProjectId, ProjectId = p.ProjectId, Details = auditDetails });
            op.Complete($"{p.Number} → {p.ProjectFolder}");
            return result;
        }

        audit.Record(new AuditEvent(Module, recovery ? "RECOVERY_REQUIRED" : "PROJECT_CREATE", recovery ? "ERROR" : "FAILED")
            { EntityType = "Project", Details = new { auditDetails, result.Error } });
        op.Fail(result.ToString());
        return result;
    }

    private Result<CreatedProject> CreateCore(ProjectCreationRequest request, string user, out object auditDetails, out bool recovery)
    {
        recovery = false;
        auditDetails = new { request.Kind, request.GroupCode, request.Title, request.CustomerId, request.NewCustomer, request.FolderTitle };
        var now = SqliteDatabaseProvider.UtcNow(time);

        using var connection = database.OpenConnection();
        // Pisalna transakcija (BEGIN IMMEDIATE): številka, stranka in zapis projekta se potrdijo skupaj ali nič.
        using var tx = connection.BeginTransaction();

        var inputs = ResolveInputs(connection, tx, request);
        if (inputs.IsFailure) return Fail(inputs.Error!);
        var (group, title, customer, newCustomer, folderTitle) = inputs.Value!;

        var registered = _templates.EnsureRegistered(connection, tx, user);
        if (registered.IsFailure) return Fail(registered.Error!);
        var (template, templateVersionId) = registered.Value;

        var number = _numbers.Reserve(connection, tx, request.Kind, group.GroupCode, user);
        if (number.IsFailure) return Fail(number.Error!);

        var location = CheckLocation(connection, tx, request.Kind, group, number.Value, folderTitle);
        if (location.IsFailure) return Fail(location.Error!);
        var loc = location.Value!;

        var customerId = customer?.CustomerID;
        if (newCustomer is not null)
            customerId = _projects.InsertCustomer(connection, tx, newCustomer.Name, newCustomer.Country, newCustomer.Contact, user, now);

        var plan = template.BuildCopyPlan(request.Kind, number.Value, loc.FolderName);
        var ipjItem = plan.Single(p => !p.IsDirectory
                                       && string.Equals(Path.GetFileName(p.Target), loc.FolderName + ".ipj", StringComparison.OrdinalIgnoreCase));
        auditDetails = new
        {
            ProjectNumber = number.Value.Value, request.Kind, group.GroupCode, Title = title, CustomerId = customerId,
            loc.ProjectFolder, TemplateCode = template.Code, TemplateVersion = template.Version, Items = plan.Count,
        };

        // Mapa skupine (nova mapa; nič obstoječega se ne premika).
        var groupFolderCreated = false;
        var tempCreated = false;
        try
        {
            if (!loc.GroupFolderExists)
            {
                storage.CreateDirectory(loc.GroupFolder);
                groupFolderCreated = true;
            }
            var writable = storage.CheckWritable(loc.GroupFolder);
            if (writable.IsFailure) return Cleanup(writable.Error!);

            // Kopija predloge v <cilj>.tmp.
            storage.CreateDirectory(loc.TempFolder);
            tempCreated = true;
            foreach (var item in plan)
            {
                var target = Path.Combine(loc.TempFolder, PathResolver.ToNative(item.Target));
                if (item.IsDirectory) storage.CreateDirectory(target);
                else storage.CopyFile(Path.Combine(template.Root, PathResolver.ToNative(item.Source)), target);
            }

            // Preimenovanje v končno mapo.
            storage.MoveDirectory(loc.TempFolder, loc.ProjectFolder);
            tempCreated = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(Module, "CreateProject", $"Kopiranje predloge za {number.Value} ni uspelo.", ex);
            return Cleanup(new("PROJECT_COPY_FAILED", $"Kopiranje predloge ni uspelo: {ex.Message} Projekt ni ustvarjen, številka ni porabljena."));
        }

        // Zapis v register. Od tu naprej mapa obstaja: ob napaki ostane, zapiše se RECOVERY_REQUIRED.
        var projectId = Guid.NewGuid().ToString();
        try
        {
            var rel = paths.Relativize(loc.ProjectFolder);
            _projects.InsertProject(connection, tx, new NewProjectRow(projectId, number.Value.Value, group.GroupCode, request.Kind.Code(),
                title, customerId, templateVersionId, rel?.RootKey, rel?.RelativePath, ipjItem.Target), user, now);
            tx.Commit();
        }
        catch (Exception ex)
        {
            _log.Error(Module, "CreateProject", $"Zapis projekta {number.Value} v register ni uspel; mapa {loc.ProjectFolder} ostane.", ex);
            SafeRollback(tx);
            recovery = true;
            return Result.Failure<CreatedProject>("PROJECT_RECOVERY_REQUIRED",
                $"Mapa projekta je bila ustvarjena ({loc.ProjectFolder}), zapis v register pa ni uspel: {ex.Message} " +
                "Mapa ni bila izbrisana. Preglej jo in jo kasneje uvozi v register (uvoz obstoječega projekta) ali jo izbriši ročno.");
        }

        return Result.Success(new CreatedProject(projectId, number.Value, title, loc.ProjectFolder,
            Path.Combine(loc.ProjectFolder, PathResolver.ToNative(ipjItem.Target)), template.Version, customerId,
            newCustomer is not null, groupFolderCreated));

        Result<CreatedProject> Fail(Error error)
        {
            SafeRollback(tx);
            return Result.Failure<CreatedProject>(error.Code, error.Message);
        }

        Result<CreatedProject> Cleanup(Error error)
        {
            // Brišemo samo, kar je ta klic ustvaril: .tmp mapo in prazno novo mapo skupine.
            if (tempCreated) TryDelete(loc.TempFolder);
            if (groupFolderCreated && storage.DirectoryExists(loc.GroupFolder) && storage.ListEntries(loc.GroupFolder).Count == 0)
                TryDelete(loc.GroupFolder);
            return Fail(error);
        }
    }

    private void TryDelete(string folder)
    {
        try { storage.DeleteDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(Module, "CreateProject", $"Začasne mape ni bilo mogoče izbrisati: {folder}", ex);
        }
    }

    private void SafeRollback(DbTransaction tx)
    {
        try { tx.Rollback(); }
        catch (Exception ex) { _log.Error(Module, "CreateProject", "Rollback ni uspel.", ex); }
    }

    private Result<Inputs> ResolveInputs(DbConnection connection, DbTransaction? tx, ProjectCreationRequest r)
    {
        var group = new ProjectCounterRepository().FindGroup(connection, r.GroupCode ?? "", tx);
        if (group is null) return Result.Failure<Inputs>("PROJECT_GROUP_UNKNOWN", "Projektna skupina ni izbrana.");
        if (!group.Active) return Result.Failure<Inputs>("PROJECT_GROUP_INACTIVE", $"Projektna skupina {group.GroupCode} ni aktivna.");

        string title;
        CustomerRow? customer = null;
        NewCustomer? newCustomer = null;
        if (r.Kind == ProjectKind.Customer)
        {
            if (r.CustomerId is not null && r.NewCustomer is not null)
                return Result.Failure<Inputs>("CUSTOMER_AMBIGUOUS", "Izberi obstoječo stranko ali vnesi novo, ne obojega.");
            if (r.NewCustomer is not null)
            {
                var name = r.NewCustomer.Name?.Trim();
                if (string.IsNullOrEmpty(name)) return Result.Failure<Inputs>("CUSTOMER_NAME_EMPTY", "Naziv nove stranke ni vnesen.");
                var existing = _projects.FindCustomerByName(connection, name, tx);
                if (existing is not null)
                    return Result.Failure<Inputs>("CUSTOMER_EXISTS", $"Stranka »{existing.Name}« je že v registru – izberi jo s seznama.");
                newCustomer = new NewCustomer(name, Blank(r.NewCustomer.Country), Blank(r.NewCustomer.Contact));
                title = name;
            }
            else if (r.CustomerId is not null)
            {
                customer = _projects.FindCustomer(connection, r.CustomerId, tx);
                if (customer is null) return Result.Failure<Inputs>("CUSTOMER_UNKNOWN", "Izbrana stranka ne obstaja v registru.");
                title = customer.Name;
            }
            else return Result.Failure<Inputs>("CUSTOMER_MISSING", "Stranka ni izbrana.");
        }
        else
        {
            title = r.Title?.Trim() ?? "";
            if (title.Length == 0) return Result.Failure<Inputs>("PROJECT_TITLE_EMPTY", "Naziv projekta ni vnesen.");
        }

        string folderTitle;
        var manual = r.FolderTitle?.Trim();
        if (!string.IsNullOrEmpty(manual))
        {
            if (!FolderNameSanitizer.IsValid(manual, rules.FolderTitleMaxLength))
                return Result.Failure<Inputs>("FOLDER_TITLE_INVALID",
                    $"Ime mape »{manual}« ni veljavno: dovoljeni so A–Z, a–z, 0–9 in _ (brez _ na začetku/koncu in brez __), največ {rules.FolderTitleMaxLength} znakov.");
            folderTitle = manual;
        }
        else
        {
            var sanitized = FolderNameSanitizer.Sanitize(title, rules.FolderTitleMaxLength);
            if (sanitized.IsFailure) return Result.Failure<Inputs>(sanitized.Error!.Code, sanitized.Error.Message);
            folderTitle = sanitized.Value!;
        }
        return Result.Success(new Inputs(group, title, customer, newCustomer, folderTitle));
    }

    private Result<Location> CheckLocation(DbConnection connection, DbTransaction? tx, ProjectKind kind, ProjectGroupRow group, ProjectNumber number, string folderTitle)
    {
        var folderName = rules.FolderName(number, folderTitle);
        if (folderName.IsFailure) return Result.Failure<Location>(folderName.Error!.Code, folderName.Error.Message);

        string groupFolder;
        try { groupFolder = paths.ResolveKey(kind.ProjectsRootKey(), new Dictionary<string, string> { ["GroupFolder"] = group.FolderName }); }
        catch (PathResolutionException ex) { return Result.Failure<Location>("PROJECT_ROOT_UNRESOLVED", ex.Message); }

        var projectFolder = Path.Combine(groupFolder, folderName.Value!);
        var tempFolder = projectFolder + TempSuffix;
        if (storage.DirectoryExists(projectFolder) || storage.FileExists(projectFolder))
            return Result.Failure<Location>("PROJECT_FOLDER_EXISTS", $"Mapa že obstaja: {projectFolder}");
        if (storage.DirectoryExists(tempFolder) || storage.FileExists(tempFolder))
            return Result.Failure<Location>("PROJECT_TEMP_EXISTS",
                $"Začasna mapa prejšnjega poskusa že obstaja: {tempFolder}. Preglej jo in izbriši ročno.");

        var groupExists = storage.DirectoryExists(groupFolder);
        if (groupExists)
        {
            // Mapa skupine, ki je sama projekt (npr. stari 30_12_7x99 z 02_CAD in IPJ) – nov projekt bi pristal v njem.
            var entries = storage.ListEntries(groupFolder);
            if (entries.Any(e => e.Equals("02_CAD", StringComparison.OrdinalIgnoreCase) || e.EndsWith(".ipj", StringComparison.OrdinalIgnoreCase)))
                return Result.Failure<Location>("PROJECT_GROUP_FOLDER_UNORGANIZED",
                    $"Mapa skupine {groupFolder} vsebuje neurejen projekt (02_CAD ali .ipj neposredno v njej). " +
                    "Najprej jo uredi z »Uvoz z ureditvijo« (korak 02e), nato ustvari nov projekt.");

            // Mapa z isto številko pod drugim nazivom (npr. neregistriran star projekt) – ne ustvarjamo dvojnika.
            var clash = entries.FirstOrDefault(e =>
                e.Equals(number.Value, StringComparison.OrdinalIgnoreCase)
                || e.StartsWith(number.Value + "-", StringComparison.OrdinalIgnoreCase)
                || e.StartsWith(number.Value + "_", StringComparison.OrdinalIgnoreCase)
                || e.StartsWith(number.Value + " ", StringComparison.OrdinalIgnoreCase));
            if (clash is not null)
                return Result.Failure<Location>("PROJECT_FOLDER_NUMBER_EXISTS",
                    $"V {groupFolder} že obstaja »{clash}« s številko {number}. Projekt ni v registru – uvozi ga (uvoz obstoječega projekta) ali ga preimenuj.");
        }

        var rel = paths.Relativize(projectFolder);
        if (rel is not null && _projects.ProjectAtLocation(connection, rel.Value.RootKey, rel.Value.RelativePath, tx) is { } other)
            return Result.Failure<Location>("PROJECT_LOCATION_REGISTERED", $"Lokacija {projectFolder} je v registru že zapisana za projekt {other}.");

        return Result.Success(new Location(groupFolder, groupExists, folderName.Value!, projectFolder, tempFolder));
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
