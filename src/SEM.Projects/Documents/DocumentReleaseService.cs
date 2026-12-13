using System.Globalization;
using System.Text.RegularExpressions;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;

namespace SEM.Projects.Documents;

/// <summary>Kaj mora zapisati CAD (Add-In prek Inventorja): kopija modela in risbe v knjižnico + iProperties v kopijah.</summary>
public sealed record ReleaseCadJob(
    string SourceModel,
    string TargetModel,
    string? SourceDrawing,
    string? TargetDrawing,
    string ErpNumber,
    string DevelopmentNumber,
    string CheckedBy,
    string EngApprovedBy,
    string MfgApprovedBy,
    DateTime ReleaseDate);

/// <summary>
/// Potrditev izdaje (D32). <see cref="Approver"/> = uporabniški račun potrjevalca (register),
/// imena (*Name) = kot se vpišejo v iProperties Status (polno ime iz Inventorja).
/// </summary>
public sealed record ReleaseApproval(
    string Approver,
    string ApproverName,
    string ReleasedByName,
    string MfgApprover,
    string ChangeDescription);

/// <summary>
/// Zapis v CAD ob izdaji. Mora ustvariti samo <see cref="ReleaseCadJob.TargetModel"/> (in risbo) – izvornih datotek ne sme spremeniti.
/// Ob napaki vrže izjemo; servis nato pobriše ustvarjene ciljne datoteke.
/// </summary>
public interface IReleaseCadWriter
{
    void Write(ReleaseCadJob job);
}

public sealed record ReleasePlan(
    DocumentListRow? Document,
    ProjectListRow? Project,
    string? SourceModel,
    string? SourceDrawing,
    string? NextErp,
    string? TargetFolder,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanRelease => Errors.Count == 0 && Document is not null && Project is not null && SourceModel is not null && TargetFolder is not null;
}

public sealed record ReleaseResult(string ErpNumber, string DevelopmentNumber, string TargetModel, string? TargetDrawing);

/// <summary>
/// Izdaja razvojnega kosa v knjižnico (04b, D15/D16/D18/D32).
/// Zaporedje: preverjanja → v transakciji rezervacija ERP številke → zapis kopij v knjižnico (Add-In) →
/// register (ERP dokument, revizija 1 Izdan, datoteke s SHA-256, povezava RELEASED_FROM, razvojni dokument → Izdan) → commit → Audit.
/// Ob napaki: ustvarjene knjižnične datoteke se pobrišejo, transakcija (in s tem ERP številka) se razveljavi.
/// Razvojne datoteke ostanejo nespremenjene.
/// </summary>
public sealed class DocumentReleaseService(
    SemConfiguration configuration,
    PathResolver paths,
    IDatabaseProvider database,
    ProjectOpenService projects,
    IAuditTrail audit,
    ISemLogger? logger = null,
    TimeProvider? time = null)
{
    public const string Module = "Release";
    public const string LibraryKey = "MasterModelsRoot";
    public static readonly string[] RequiredCustom = ["Description_SLO", "Description_ENG", "Postopek_izdelave"];
    private static readonly string[] PlaceholderMaterials = ["", "Generic", "Default", "Splošno", "Privzeto"];

    private readonly ISemLogger _log = logger ?? NullLogger.Instance;
    private readonly DocumentRepository _repo = new();

    public const string OldVersionsFolder = "OldVersions";

    private void DeleteQuietly(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _log.Error(Module, "Cleanup", $"Datoteke {file} ni bilo mogoče pobrisati: {ex.Message}"); }
    }

    public string FormatErp(long value)
    {
        var pattern = configuration.GetString("Erp.NumberPattern") ?? "{Seq:000000}";
        return Regex.Replace(pattern, @"\{Seq:(0+)\}", m => value.ToString(m.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>Proizvodni potrjevalci (Mfg. Approved By) iz konfiguracije <c>Release.ManufacturingApprovers</c>.</summary>
    public IReadOnlyList<string> ManufacturingApprovers() => configuration.GetStringList("Release.ManufacturingApprovers");

    /// <summary>Polno ime uporabnika iz Inventorja se zapiše kot prikazno ime v register (D32) – tako ga vidijo tudi drugi kot potrjevalca.</summary>
    public void UpdateUserName(string account, string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return;
        using var c = database.OpenConnection();
        if (_repo.UpdateDisplayName(c, account, fullName.Trim(), SqliteDatabaseProvider.UtcNow(time)))
            _log.Info(Module, "UserName", $"Prikazno ime {account} = {fullName.Trim()} (iz Inventorja).");
    }

    public IReadOnlyList<UserRow> Approvers()
    {
        using var c = database.OpenConnection();
        return _repo.ActiveUsers(c);
    }

    /// <summary>
    /// Preverjanja pred izdajo. <paramref name="snapshot"/> je odprti kos v Inventorju, <paramref name="references"/> njegove reference.
    /// Ničesar ne spreminja (ERP številka je samo predlog).
    /// </summary>
    public ReleasePlan Prepare(CadDocumentSnapshot snapshot, IReadOnlyList<string> references)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var file = snapshot.FullFileName is null ? null : Path.GetFullPath(snapshot.FullFileName);
        if (file is null)
            return new(null, null, null, null, null, null, ["Dokument še ni shranjen."], []);
        var number = Path.GetFileNameWithoutExtension(file);

        if (!string.Equals(Path.GetExtension(file), ".ipt", StringComparison.OrdinalIgnoreCase))
            errors.Add("V knjižnico se v tem koraku izdajajo samo kosi (.ipt); sestavi pridejo v 04e.");
        if (snapshot.Dirty)
            errors.Add("Kos ima neshranjene spremembe – shrani ga in ponovno registriraj.");

        using var c = database.OpenConnection();
        var doc = _repo.FindByNumber(c, number);
        if (doc is null)
            return new(null, null, file, null, null, null, [.. errors, $"Kos {number} ni registriran – najprej Registriraj."], warnings);

        if (doc.ErpNumber is not null)
            errors.Add($"{number} je že knjižnični (ERP) dokument.");
        else if (doc.StatusCode != DocumentRepository.DevelopmentStatus)
        {
            var released = _repo.ReleasedAs(c, number);
            errors.Add($"Kos je v statusu »{doc.StatusName}«" + (released.Count > 0 ? $" – izdan kot {string.Join(", ", released)}." : "."));
        }

        // Odprta datoteka mora biti registrirana datoteka in nespremenjena od registracije.
        string? drawing = null;
        var registered = false;
        foreach (var f in _repo.Files(c, doc.RevisionID))
        {
            string abs;
            try { abs = Path.GetFullPath(paths.Resolve(f.RootKey, f.RelativePath)); }
            catch (PathResolutionException) { continue; }
            var ext = Path.GetExtension(abs);
            if (ext.Equals(".idw", StringComparison.OrdinalIgnoreCase)) { drawing = abs; }
            if (!string.Equals(abs, file, StringComparison.OrdinalIgnoreCase)) continue;
            registered = true;
            if (f.Sha256 is null || !File.Exists(abs) || !string.Equals(DocumentRegisterService.Sha256(abs), f.Sha256, StringComparison.OrdinalIgnoreCase))
                errors.Add("Kos je bil spremenjen po registraciji – ponovno ga registriraj (register mora ustrezati izdani datoteki).");
        }
        if (!registered)
            errors.Add($"Odprta datoteka ni datoteka, registrirana pod številko {number}.");
        if (drawing is not null && !File.Exists(drawing))
        {
            errors.Add($"Registrirana risba ne obstaja: {drawing}");
            drawing = null;
        }
        else if (drawing is not null)
        {
            var current = _repo.Files(c, doc.RevisionID).FirstOrDefault(f => f.FileName.EndsWith(".idw", StringComparison.OrdinalIgnoreCase));
            if (current?.Sha256 is not null && !string.Equals(DocumentRegisterService.Sha256(drawing), current.Sha256, StringComparison.OrdinalIgnoreCase))
                errors.Add("Risba je bila spremenjena po registraciji – ponovno registriraj.");
        }
        if (drawing is null)
            errors.Add("Kos nima registrirane risbe z enakim imenom (.idw) – risba je za izdajo obvezna, tudi za kupljene kose (D32). Naredi risbo in ponovno registriraj.");

        foreach (var name in RequiredCustom)
            if (string.IsNullOrWhiteSpace(snapshot.Get(CadDocumentSnapshot.Custom, name)))
                errors.Add($"iProperty {name} ni izpolnjen.");
        if (PlaceholderMaterials.Contains(snapshot.Material?.Trim() ?? "", StringComparer.OrdinalIgnoreCase))
            errors.Add($"Material ni izbran (zdaj »{snapshot.Material}«).");

        foreach (var reference in references)
        {
            if (!File.Exists(reference)) errors.Add($"Manjkajoča referenca: {reference}");
            else warnings.Add($"Kos se sklicuje na drugo datoteko (ostane referenca): {reference}");
        }

        var project = doc.OriginProjectID is null ? null : projects.Projects(includeClosed: true).FirstOrDefault(p => p.ProjectID == doc.OriginProjectID);
        if (project is null) errors.Add("Projekt kosa ni v registru.");
        else if (project.TypeCode != "DEV") warnings.Add($"Projekt {project.ProjectNumber} ni razvojni projekt.");

        string? folder = null;
        try
        {
            if (project is not null) folder = Path.Combine(paths.ResolveKey(LibraryKey), project.GroupCode);
        }
        catch (PathResolutionException ex) { errors.Add($"Knjižnica ni dosegljiva: {ex.Message}"); }

        var next = FormatErp(_repo.PeekErp(c));
        if (folder is not null && File.Exists(Path.Combine(folder, next + ".ipt")))
            errors.Add($"V knjižnici že obstaja {next}.ipt – ERP števec ni usklajen s knjižnico.");

        return new(doc, project, file, drawing, next, folder, errors, warnings);
    }

    public Result<ReleaseResult> Release(ReleasePlan plan, ReleaseApproval approval, IReleaseCadWriter writer, string user)
    {
        if (!plan.CanRelease)
            return Result.Failure<ReleaseResult>("RELEASE_BLOCKED", string.Join(Environment.NewLine, plan.Errors.DefaultIfEmpty("Izdaja ni mogoča.")));
        if (string.IsNullOrWhiteSpace(approval.Approver) || string.IsNullOrWhiteSpace(approval.ApproverName))
            return Result.Failure<ReleaseResult>("APPROVER_MISSING", "Izberi potrjevalca.");
        if (string.IsNullOrWhiteSpace(approval.MfgApprover))
            return Result.Failure<ReleaseResult>("MFG_APPROVER_MISSING", "Izberi proizvodnega potrjevalca.");
        if (string.IsNullOrWhiteSpace(approval.ReleasedByName))
            return Result.Failure<ReleaseResult>("USER_NAME_MISSING", "Ime izdajatelja ni znano (Inventor: Application Options → General → User name).");
        if (string.IsNullOrWhiteSpace(approval.ChangeDescription))
            return Result.Failure<ReleaseResult>("DESCRIPTION_MISSING", "Vpiši opis izdaje.");
        var changeDescription = approval.ChangeDescription.Trim();

        var doc = plan.Document!;
        var project = plan.Project!;
        var folder = plan.TargetFolder!;
        using var op = _log.BeginOperation(Module, "Release", project: project.ProjectNumber);
        var now = SqliteDatabaseProvider.UtcNow(time);
        var created = new List<string>();

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        try
        {
            // Dokument se ni medtem spremenil (drug klik, druga instanca).
            var current = _repo.FindByNumber(c, doc.DocumentNumber, tx);
            if (current is null || current.StatusCode != DocumentRepository.DevelopmentStatus || current.RevisionID != doc.RevisionID)
                return Result.Failure<ReleaseResult>("RELEASE_STALE", "Dokument se je medtem spremenil – ponovi izdajo.");

            var erp = FormatErp(_repo.AllocateErp(c, tx, user, now));
            var targetModel = Path.Combine(folder, erp + ".ipt");
            var targetDrawing = plan.SourceDrawing is null ? null : Path.Combine(folder, erp + ".idw");
            foreach (var t in new[] { targetModel, targetDrawing }.OfType<string>())
                if (File.Exists(t))
                    return Result.Failure<ReleaseResult>("TARGET_EXISTS", $"Datoteka že obstaja: {t} – izdaja preklicana, nič ni spremenjeno.");

            Directory.CreateDirectory(folder);
            var oldVersions = Path.Combine(folder, OldVersionsFolder);
            var oldVersionsExisted = Directory.Exists(oldVersions);
            var before = oldVersionsExisted ? Directory.GetFiles(oldVersions).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
            var job = new ReleaseCadJob(plan.SourceModel!, targetModel, plan.SourceDrawing, targetDrawing, erp, doc.DocumentNumber,
                approval.ReleasedByName.Trim(), approval.ApproverName.Trim(), approval.MfgApprover.Trim(), (time ?? TimeProvider.System).GetLocalNow().DateTime);
            var sourceHashes = new[] { job.SourceModel, job.SourceDrawing }.OfType<string>().ToDictionary(f => f, DocumentRegisterService.Sha256);
            try
            {
                writer.Write(job);
            }
            finally
            {
                created.AddRange(new[] { targetModel, targetDrawing }.OfType<string>().Where(File.Exists));
                // Inventor ob shranjevanju kopije ustvari verzijo v OldVersions (stanje pred iProperties) – pobrišemo samo nove datoteke te izdaje.
                if (Directory.Exists(oldVersions))
                {
                    foreach (var f in Directory.GetFiles(oldVersions, erp + ".*"))
                        if (!before.Contains(f)) DeleteQuietly(f);
                    if (!oldVersionsExisted && !Directory.EnumerateFileSystemEntries(oldVersions).Any())
                        Directory.Delete(oldVersions);
                }
            }
            foreach (var t in new[] { targetModel, targetDrawing }.OfType<string>())
                if (!File.Exists(t)) throw new InvalidOperationException($"Inventor ni ustvaril datoteke {t}.");
            foreach (var (f, hash) in sourceHashes)
                if (DocumentRegisterService.Sha256(f) != hash)
                    throw new InvalidOperationException($"Razvojna datoteka {f} se je med izdajo spremenila – izdaja preklicana.");

            var lib = paths.Relativize(folder) ?? throw new InvalidOperationException($"Mapa {folder} ni pod StorageRoot.");
            var documentId = Guid.NewGuid().ToString();
            var revisionId = Guid.NewGuid().ToString();
            _repo.InsertDocument(c, tx, documentId, erp, doc.TypeCode, project.ProjectID, doc.Description_SLO, doc.Description_ENG, user, now,
                erpNumber: erp, developmentNumber: doc.DocumentNumber);
            _repo.InsertReleasedRevision(c, tx, revisionId, documentId, changeDescription, user, approval.Approver, approval.MfgApprover.Trim(),
                lib.RootKey, lib.RelativePath, user, now);
            foreach (var t in new[] { targetModel, targetDrawing }.OfType<string>())
            {
                var rel = paths.Relativize(t)!.Value;
                _repo.InsertFile(c, tx, revisionId, Path.GetFileName(t), rel.RootKey, rel.RelativePath, new FileInfo(t).Length, DocumentRegisterService.Sha256(t), user, now);
            }
            var states = _repo.ModelStates(c, doc.RevisionID);
            foreach (var s in states) _repo.InsertModelState(c, tx, revisionId, s, s == states[0]);
            _repo.EnsureProjectLink(c, tx, project.ProjectID, revisionId, "RELEASED_FROM", user, now);
            _repo.UpdateRevisionStatus(c, tx, doc.RevisionID, "RELEASED", user, now);
            tx.Commit();

            audit.Record(new AuditEvent(Module, "DOCUMENT_RELEASE", "OK")
            {
                EntityType = "Document",
                EntityId = documentId,
                ProjectId = project.ProjectID,
                Details = new { ErpNumber = erp, DevelopmentNumber = doc.DocumentNumber, project.ProjectNumber, approval.Approver, approval.MfgApprover, approval.ReleasedByName, ChangeDescription = changeDescription, Model = targetModel, Drawing = targetDrawing },
            });
            op.Complete($"{doc.DocumentNumber} → {erp}");
            return Result.Success(new ReleaseResult(erp, doc.DocumentNumber, targetModel, targetDrawing));
        }
        catch (Exception ex)
        {
            tx.Rollback();
            foreach (var f in created) DeleteQuietly(f);
            _log.Error(Module, "Release", $"Izdaja {doc.DocumentNumber} ni uspela: {ex.Message}");
            audit.Record(new AuditEvent(Module, "DOCUMENT_RELEASE", "FAILED")
            {
                EntityType = "Document",
                EntityId = doc.DocumentID,
                ProjectId = project.ProjectID,
                Details = new { doc.DocumentNumber, Error = ex.Message, Removed = created },
            });
            return Result.Failure<ReleaseResult>("RELEASE_FAILED", $"Izdaja ni uspela: {ex.Message}\nUstvarjene knjižnične datoteke so pobrisane, ERP številka ni porabljena.");
        }
    }
}
