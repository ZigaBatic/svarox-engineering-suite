using System.Diagnostics;
using SEM.Core;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Logging;
using SEM.Storage;

namespace SEM.Projects;

public sealed record ProjectRenamePreview(
    string? OldFolder,
    string? NewFolder,
    string? OldIpj,
    string? NewIpj,
    IReadOnlyList<Error> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanRename => Errors.Count == 0;
}

public sealed record RenamedProject(string ProjectNumber, string OldFolder, string NewFolder, string? OldIpj, string? NewIpj);

/// <summary>
/// Register projektov (faza 02d): seznam, urejanje podatkov in statusa, stranke, »Preimenuj mapo« (D29).
/// Spremembe podatkov veljajo samo za bazo; datoteke spreminja le izrecno preimenovanje mape. Vsaka sprememba → Audit.
/// </summary>
public sealed class ProjectRegisterService(
    PathResolver paths,
    NumberingRules rules,
    IStorageProvider storage,
    IDatabaseProvider database,
    IAuditTrail audit,
    ISemLogger? logger = null,
    TimeProvider? time = null,
    Func<bool>? isInventorRunning = null)
{
    public const string Module = "Projects";

    private readonly ISemLogger _log = logger ?? NullLogger.Instance;
    private readonly ProjectRepository _repo = new();
    private readonly Func<bool> _isInventorRunning = isInventorRunning ?? InventorProcessRunning;

    /// <summary>Ali teče Inventor (samo ime procesa – brez povezave z Inventorjem, SEM.App ga ne referencira).</summary>
    public static bool InventorProcessRunning()
    {
        var processes = Process.GetProcessesByName("Inventor");
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    public IReadOnlyList<ProjectListRow> Projects()
    {
        using var c = database.OpenConnection();
        return _repo.Projects(c);
    }

    public ProjectListRow? Find(string projectId)
    {
        using var c = database.OpenConnection();
        return _repo.FindProject(c, projectId);
    }

    public IReadOnlyList<ProjectStatusRow> Statuses()
    {
        using var c = database.OpenConnection();
        return _repo.Statuses(c);
    }

    public IReadOnlyList<CustomerRow> Customers()
    {
        using var c = database.OpenConnection();
        return _repo.Customers(c);
    }

    /// <summary>Absolutna pot mape projekta (null, če lokacija ni zapisana ali je ni mogoče razrešiti).</summary>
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

    /// <summary>Naziv in stranka projekta (samo baza – ime mape ostane; za mapo glej <see cref="RenameFolder"/>).</summary>
    public Result UpdateDetails(string projectId, string? title, string? customerId, string user)
    {
        title = title?.Trim();
        if (string.IsNullOrEmpty(title)) return Result.Failure("PROJECT_TITLE_EMPTY", "Naziv projekta ni vnesen.");
        customerId = string.IsNullOrWhiteSpace(customerId) ? null : customerId;

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var p = _repo.FindProject(c, projectId, tx);
        if (p is null) return Result.Failure("PROJECT_UNKNOWN", "Projekt ne obstaja v registru.");
        if (p.TypeCode == ProjectKind.Customer.Code() && customerId is null)
            return Result.Failure("CUSTOMER_MISSING", "Strankin projekt mora imeti stranko.");
        if (customerId is not null && _repo.FindCustomer(c, customerId, tx) is null)
            return Result.Failure("CUSTOMER_UNKNOWN", "Izbrana stranka ne obstaja v registru.");
        if (p.Title == title && p.CustomerID == customerId) return Result.Success();

        _repo.UpdateProjectDetails(c, tx, projectId, title, customerId, user, Now());
        tx.Commit();
        audit.Record(new AuditEvent(Module, "PROJECT_UPDATE", "OK")
        {
            EntityType = "Project", EntityId = projectId, ProjectId = projectId,
            Details = new { p.ProjectNumber, OldTitle = p.Title, NewTitle = title, OldCustomerId = p.CustomerID, NewCustomerId = customerId },
        });
        _log.Info(Module, "UpdateProject", $"{p.ProjectNumber}: podatki posodobljeni.");
        return Result.Success();
    }

    /// <summary>Status projekta (samo zapis v bazi – nič se ne premika ali arhivira na disku).</summary>
    public Result ChangeStatus(string projectId, string statusCode, string user)
    {
        using var c = database.OpenConnection();
        if (_repo.Statuses(c).All(s => s.Code != statusCode))
            return Result.Failure("PROJECT_STATUS_UNKNOWN", $"Status {statusCode} ne obstaja.");
        using var tx = c.BeginTransaction();
        var p = _repo.FindProject(c, projectId, tx);
        if (p is null) return Result.Failure("PROJECT_UNKNOWN", "Projekt ne obstaja v registru.");
        if (p.StatusCode == statusCode) return Result.Success();

        _repo.UpdateProjectStatus(c, tx, projectId, statusCode, user, Now());
        tx.Commit();
        audit.Record(new AuditEvent(Module, "PROJECT_STATUS_CHANGE", "OK")
        {
            EntityType = "Project", EntityId = projectId, ProjectId = projectId,
            Details = new { p.ProjectNumber, OldStatus = p.StatusCode, NewStatus = statusCode },
        });
        _log.Info(Module, "ChangeStatus", $"{p.ProjectNumber}: {p.StatusCode} → {statusCode}.");
        return Result.Success();
    }

    /// <summary>Podatki stranke (naziv, država, kontakt). Nazivi projektov in imena map se ne spremenijo.</summary>
    public Result UpdateCustomer(string customerId, string? name, string? country, string? contact, string user)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return Result.Failure("CUSTOMER_NAME_EMPTY", "Naziv stranke ni vnesen.");
        country = string.IsNullOrWhiteSpace(country) ? null : country.Trim();
        contact = string.IsNullOrWhiteSpace(contact) ? null : contact.Trim();

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var old = _repo.FindCustomer(c, customerId, tx);
        if (old is null) return Result.Failure("CUSTOMER_UNKNOWN", "Stranka ne obstaja v registru.");
        if (_repo.FindCustomerByName(c, name, tx) is { } same && same.CustomerID != customerId)
            return Result.Failure("CUSTOMER_EXISTS", $"Stranka »{same.Name}« je že v registru.");
        if (old.Name == name && old.Country == country && old.Contact == contact) return Result.Success();

        _repo.UpdateCustomer(c, tx, customerId, name, country, contact, user, Now());
        tx.Commit();
        audit.Record(new AuditEvent(Module, "CUSTOMER_UPDATE", "OK")
        {
            EntityType = "Customer", EntityId = customerId,
            Details = new { Old = new { old.Name, old.Country, old.Contact }, New = new { Name = name, Country = country, Contact = contact } },
        });
        return Result.Success();
    }

    private sealed record RenamePlan(ProjectListRow Project, string OldFolder, string NewFolder, string? OldIpj, string? NewIpj, string? NewIpjRelative);

    /// <summary>Predogled preimenovanja mape (D29). <paramref name="folderTitle"/> prazno = iz trenutnega naziva projekta.</summary>
    public ProjectRenamePreview PreviewRename(string projectId, string? folderTitle)
    {
        var plan = PlanRename(projectId, folderTitle, out var errors, out var warnings);
        return new(plan?.OldFolder, plan?.NewFolder, plan?.OldIpj, plan?.NewIpj, errors, warnings);
    }

    /// <summary>
    /// Preimenuje mapo projekta in IPJ (D13, D29); številka ostane. Ob napaki pred zapisom v bazo se preimenovanje razveljavi;
    /// če razveljavitev ne uspe, se zapiše RECOVERY_REQUIRED. Nič se ne briše.
    /// </summary>
    public Result<RenamedProject> RenameFolder(string projectId, string? folderTitle, string user)
    {
        using var op = _log.BeginOperation(Module, "RenameProjectFolder");
        var plan = PlanRename(projectId, folderTitle, out var errors, out _);
        if (plan is null || errors.Count > 0)
        {
            var e = errors.FirstOrDefault() ?? new Error("PROJECT_RENAME_INVALID", "Preimenovanja ni mogoče izvesti.");
            op.Fail(e.Message);
            return Result.Failure<RenamedProject>(e.Code, e.Message);
        }
        var p = plan.Project;
        var details = new { p.ProjectNumber, plan.OldFolder, plan.NewFolder, plan.OldIpj, plan.NewIpj };

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();

        var folderMoved = false;
        var ipjMoved = false;
        try
        {
            storage.MoveDirectory(plan.OldFolder, plan.NewFolder);
            folderMoved = true;
            if (plan.OldIpj is not null && plan.NewIpj is not null)
            {
                storage.MoveFile(Path.Combine(plan.NewFolder, Path.GetRelativePath(plan.OldFolder, plan.OldIpj)), plan.NewIpj);
                ipjMoved = true;
            }
            var rel = paths.Relativize(plan.NewFolder);
            _repo.UpdateProjectLocation(c, tx, p.ProjectID, rel?.RootKey, rel?.RelativePath, plan.NewIpjRelative ?? p.IpjRelativePath, user, Now());
            tx.Commit();
        }
        catch (Exception ex)
        {
            _log.Error(Module, "RenameProjectFolder", $"Preimenovanje {p.ProjectNumber} ni uspelo – razveljavljam.", ex);
            try { tx.Rollback(); } catch (Exception rb) { _log.Error(Module, "RenameProjectFolder", "Rollback ni uspel.", rb); }

            var reverted = true;
            try
            {
                if (ipjMoved) storage.MoveFile(plan.NewIpj!, Path.Combine(plan.NewFolder, Path.GetRelativePath(plan.OldFolder, plan.OldIpj!)));
                if (folderMoved) storage.MoveDirectory(plan.NewFolder, plan.OldFolder);
            }
            catch (Exception rev)
            {
                reverted = false;
                _log.Error(Module, "RenameProjectFolder", "Razveljavitev preimenovanja ni uspela.", rev);
            }

            if (reverted)
            {
                audit.Record(new AuditEvent(Module, "PROJECT_FOLDER_RENAME", "FAILED") { EntityType = "Project", EntityId = p.ProjectID, ProjectId = p.ProjectID, Details = new { details, Error = ex.Message } });
                op.Fail(ex.Message, ex);
                return Result.Failure<RenamedProject>("PROJECT_RENAME_FAILED",
                    $"Preimenovanje ni uspelo: {ex.Message} Mapa in IPJ sta ostala nespremenjena.");
            }
            audit.Record(new AuditEvent(Module, "RECOVERY_REQUIRED", "ERROR") { EntityType = "Project", EntityId = p.ProjectID, ProjectId = p.ProjectID, Details = new { details, Error = ex.Message } });
            op.Fail(ex.Message, ex);
            return Result.Failure<RenamedProject>("PROJECT_RECOVERY_REQUIRED",
                $"Preimenovanje ni uspelo ({ex.Message}) in ga ni bilo mogoče razveljaviti. Register kaže na {plan.OldFolder}, " +
                $"mapa je morda {plan.NewFolder}{(ipjMoved ? $", IPJ {plan.NewIpj}" : "")}. Preveri mapo ročno in jo vrni na staro ime.");
        }

        audit.Record(new AuditEvent(Module, "PROJECT_FOLDER_RENAME", "OK") { EntityType = "Project", EntityId = p.ProjectID, ProjectId = p.ProjectID, Details = details });
        op.Complete($"{plan.OldFolder} → {plan.NewFolder}");
        return Result.Success(new RenamedProject(p.ProjectNumber, plan.OldFolder, plan.NewFolder, plan.OldIpj, plan.NewIpj));
    }

    private RenamePlan? PlanRename(string projectId, string? folderTitle, out List<Error> errors, out List<string> warnings)
    {
        errors = [];
        warnings = [];
        var p = Find(projectId);
        if (p is null) { errors.Add(new("PROJECT_UNKNOWN", "Projekt ne obstaja v registru.")); return null; }

        var oldFolder = ProjectFolder(p);
        if (oldFolder is null) { errors.Add(new("PROJECT_LOCATION_UNKNOWN", "Lokacija mape projekta ni zapisana ali je ni mogoče razrešiti.")); return null; }
        if (!storage.DirectoryExists(oldFolder)) { errors.Add(new("PROJECT_FOLDER_MISSING", $"Mapa projekta ne obstaja: {oldFolder}")); return null; }

        var number = rules.Parse(p.ProjectNumber);
        if (number.IsFailure) { errors.Add(number.Error!); return null; }

        var manual = folderTitle?.Trim();
        string title;
        if (!string.IsNullOrEmpty(manual))
        {
            if (!FolderNameSanitizer.IsValid(manual, rules.FolderTitleMaxLength))
            {
                errors.Add(new("FOLDER_TITLE_INVALID",
                    $"Ime mape »{manual}« ni veljavno: dovoljeni so A–Z, a–z, 0–9 in _ (brez _ na začetku/koncu in brez __), največ {rules.FolderTitleMaxLength} znakov."));
                return null;
            }
            title = manual;
        }
        else title = p.Title;

        var folderName = rules.FolderName(number.Value, title);
        if (folderName.IsFailure) { errors.Add(folderName.Error!); return null; }
        var newFolder = Path.Combine(Path.GetDirectoryName(oldFolder)!, folderName.Value!);

        string? oldIpj = IpjFile(p), newIpj = null, newIpjRelative = null;
        if (oldIpj is not null && !storage.FileExists(oldIpj))
        {
            warnings.Add($"IPJ ne obstaja ({oldIpj}) – preimenuje se samo mapa.");
            oldIpj = null;
        }
        if (oldIpj is not null)
        {
            var relDir = Path.GetDirectoryName(PathResolver.ToNative(p.IpjRelativePath!)) ?? "";
            newIpjRelative = PathResolver.ToCanonical(Path.Combine(relDir, folderName.Value + ".ipj"));
            newIpj = Path.Combine(newFolder, PathResolver.ToNative(newIpjRelative));
            if (string.Equals(Path.GetFileName(oldIpj), Path.GetFileName(newIpj), StringComparison.OrdinalIgnoreCase))
            {
                newIpj = null;
                newIpjRelative = null;
            }
            else if (storage.FileExists(Path.Combine(oldFolder, PathResolver.ToNative(newIpjRelative))))
                errors.Add(new("PROJECT_IPJ_EXISTS", $"V mapi projekta že obstaja {Path.GetFileName(newIpj)}."));
        }

        var plan = new RenamePlan(p, oldFolder, newFolder, newIpj is null ? null : oldIpj, newIpj, newIpjRelative);

        if (string.Equals(oldFolder, newFolder, StringComparison.Ordinal))
            errors.Add(new("PROJECT_RENAME_SAME", "Novo ime mape je enako sedanjemu."));
        else if (!string.Equals(oldFolder, newFolder, StringComparison.OrdinalIgnoreCase) && (storage.DirectoryExists(newFolder) || storage.FileExists(newFolder)))
            errors.Add(new("PROJECT_FOLDER_EXISTS", $"Mapa že obstaja: {newFolder}"));
        else if (string.Equals(oldFolder, newFolder, StringComparison.OrdinalIgnoreCase))
            errors.Add(new("PROJECT_RENAME_CASE_ONLY", "Sprememba samo velikih/malih črk ni podprta (Windows/Dropbox)."));

        if (errors.Count > 0) return plan;

        if (_isInventorRunning())
            errors.Add(new("INVENTOR_RUNNING", "Inventor je odprt. Zapri Inventor (shrani in zapri vse dokumente), nato ponovi."));
        var locked = storage.FindLockedFiles(oldFolder);
        if (locked.Count > 0)
            errors.Add(new("PROJECT_FILES_LOCKED",
                $"Datoteke so odprte v drugem programu ({locked.Count}): {string.Join(", ", locked.Take(5).Select(f => Path.GetRelativePath(oldFolder, f)))}{(locked.Count > 5 ? " …" : "")}"));

        warnings.Add("Po preimenovanju v Inventorju projekt ponovno dodaj (Projects → Browse) – stara pot do IPJ ne velja več.");
        warnings.Add("Sklici iz drugih projektov na datoteke v tej mapi (če obstajajo) bodo prekinjeni.");
        return plan;
    }

    private string Now() => SqliteDatabaseProvider.UtcNow(time);
}
