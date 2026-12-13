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
    DateTime ReleaseDate,
    int RevisionNumber = 1,
    string? Supersedes = null);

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
/// Stara datoteka ob spremembi (D17): Status = Superseded, <c>Nadomescen_z</c> = <see cref="SupersededBy"/>;
/// pri arhivirani risbi še preusmeritev reference <see cref="RetargetFrom"/> → <see cref="RetargetTo"/>.
/// </summary>
public sealed record SupersedeFile(string File, string SupersededBy, string? RetargetFrom = null, string? RetargetTo = null);

/// <summary>
/// Zapis v CAD ob izdaji. <see cref="Write"/> mora ustvariti samo <see cref="ReleaseCadJob.TargetModel"/> (in risbo) – izvornih datotek ne sme spremeniti.
/// <see cref="MarkSuperseded"/> označi stare knjižnične datoteke (samo iProperties in reference, geometrija ostane).
/// Ob napaki vrže izjemo; servis nato pobriše ustvarjene datoteke in vrne stare iz varnostne kopije.
/// </summary>
/// <summary>Kar CAD zapiše v knjižnično kopijo in gre v register (0005): gabariti iz pravila Gabariti.</summary>
public sealed record ReleaseCadOutput(string? Gabariti);

public interface IReleaseCadWriter
{
    ReleaseCadOutput Write(ReleaseCadJob job);
    void MarkSuperseded(IReadOnlyList<SupersedeFile> files);
}

public sealed record ReleasePlan(
    DocumentListRow? Document,
    ProjectListRow? Project,
    string? SourceModel,
    string? SourceDrawing,
    string? NextErp,
    string? TargetFolder,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    DocumentListRow? CurrentRelease = null,
    IReadOnlyList<string>? CurrentReleaseFiles = null,
    IReadOnlyList<string>? ProjectsUsing = null,
    string? Material = null,
    string? PostopekIzdelave = null)
{
    public bool CanRelease => Errors.Count == 0 && Document is not null && Project is not null && SourceModel is not null && TargetFolder is not null;

    /// <summary>Kos je že bil izdan – izdaja je sprememba (D17) in zahteva vprašalnik (D35).</summary>
    public bool IsChange => CurrentRelease is not null;
}

public sealed record ReleaseResult(string ErpNumber, int RevisionNumber, string DevelopmentNumber, string TargetModel, string? TargetDrawing,
    string? ChangeNumber = null, ChangeKind? Kind = null, IReadOnlyList<string>? Archived = null);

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
        try { SetReadOnly(file, false); File.Delete(file); }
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

        DocumentListRow? currentRelease = null;
        var currentFiles = new List<string>();
        if (doc.ErpNumber is not null)
            errors.Add($"{number} je že knjižnični (ERP) dokument.");
        else if (doc.StatusCode != DocumentRepository.DevelopmentStatus)
        {
            var released = _repo.ReleasedAs(c, number);
            errors.Add($"Kos je v statusu »{doc.StatusName}«" + (released.Count > 0 ? $" – izdan kot {string.Join(", ", released)}. Za spremembo najprej »Nova revizija«." : "."));
        }
        else if (_repo.ReleasedAs(c, number).Count > 0)
        {
            // Sprememba že izdanega kosa (D17): cilj je veljavna izdaja; knjižnične datoteke morajo biti nespremenjene.
            currentRelease = _repo.CurrentRelease(c, number);
            if (currentRelease is null)
                errors.Add($"Kos {number} je bil že izdan, a nima veljavne (nezaklenjene) izdaje.");
            else
            {
                foreach (var f in _repo.Files(c, currentRelease.RevisionID))
                {
                    string abs;
                    try { abs = Path.GetFullPath(paths.Resolve(f.RootKey, f.RelativePath)); }
                    catch (PathResolutionException) { errors.Add($"Pot knjižnične datoteke ni razrešljiva: {f.RelativePath}"); continue; }
                    currentFiles.Add(abs);
                    if (!File.Exists(abs)) errors.Add($"Knjižnična datoteka manjka: {abs}");
                    else if (f.Sha256 is not null && !string.Equals(DocumentRegisterService.Sha256(abs), f.Sha256, StringComparison.OrdinalIgnoreCase))
                        errors.Add($"Knjižnična datoteka {f.FileName} je bila spremenjena po izdaji – knjižnica ni skladna z registrom.");
                }
            }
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

        var next = FormatErp(_repo.PeekCounter(c));
        if (folder is not null && File.Exists(Path.Combine(folder, next + ".ipt")))
            errors.Add($"V knjižnici že obstaja {next}.ipt – ERP števec ni usklajen s knjižnico.");
        if (currentRelease is not null && currentFiles.FirstOrDefault(f => f.EndsWith(".ipt", StringComparison.OrdinalIgnoreCase)) is { } currentModel)
            folder = Path.GetDirectoryName(currentModel);

        var using_ = currentRelease is null ? null : _repo.ProjectsUsing(c, currentRelease.DocumentNumber);
        return new(doc, project, file, drawing, next, folder, errors, warnings, currentRelease, currentFiles, using_,
            snapshot.Material?.Trim(), snapshot.Get(CadDocumentSnapshot.Custom, "Postopek_izdelave")?.Trim());
    }

    public const string RevisionsFolder = "_Revizije";
    /// <summary>Arhiv nadomeščenih ERP številk ob nezamenljivi spremembi (D17): <c>_Nadomesceni\000123.ipt</c>.</summary>
    public const string SupersededFolder = "_Nadomesceni";

    public static string SupersededPath(string file) =>
        Path.Combine(Path.GetDirectoryName(file)!, SupersededFolder, Path.GetFileName(file));

    /// <summary>Atribut »samo za branje« (D32, 04d): knjižnične datoteke se ne smejo spreminjati mimo izdaje.</summary>
    public static void SetReadOnly(string file, bool readOnly)
    {
        if (!File.Exists(file)) return;
        var a = File.GetAttributes(file);
        var b = readOnly ? a | FileAttributes.ReadOnly : a & ~FileAttributes.ReadOnly;
        if (a != b) File.SetAttributes(file, b);
    }

    public string FormatChangeNumber(long value) => "SP-" + value.ToString("0000", CultureInfo.InvariantCulture);

    /// <summary>Datoteka prejšnje revizije v arhivu ob kosu: <c>_Revizije\000123_R1.ipt</c> (D17).</summary>
    public static string ArchivePath(string file, int revision) =>
        Path.Combine(Path.GetDirectoryName(file)!, RevisionsFolder,
            $"{Path.GetFileNameWithoutExtension(file)}_R{revision.ToString(CultureInfo.InvariantCulture)}{Path.GetExtension(file)}");

    /// <summary>
    /// »Nova revizija« (04c): izdan razvojni dokument se v registru vrne v razvoj kot naslednja revizija.
    /// Datotek ne spreminja – kos popraviš, shraniš in ponovno registriraš, nato Izdaj (vprašalnik D35).
    /// </summary>
    public Result<int> StartRevision(string developmentNumber, string user, string? note = null)
    {
        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var doc = _repo.FindByNumber(c, developmentNumber, tx);
        if (doc is null) return Result.Failure<int>("DOCUMENT_UNKNOWN", $"Dokument {developmentNumber} ni registriran.");
        if (doc.ErpNumber is not null)
            return Result.Failure<int>("NOT_DEVELOPMENT", $"{developmentNumber} je knjižnični dokument – novo revizijo začneš na razvojnem kosu ({doc.DevelopmentNumber ?? "?"}).");
        if (doc.StatusCode == DocumentRepository.DevelopmentStatus)
            return Result.Failure<int>("ALREADY_DEVELOPMENT", $"{developmentNumber} je že v razvoju (rev. {doc.RevisionNumber}).");
        if (_repo.CurrentRelease(c, developmentNumber, tx) is not { } current)
            return Result.Failure<int>("NOT_RELEASED", $"{developmentNumber} nima veljavne izdaje v knjižnici.");

        var now = SqliteDatabaseProvider.UtcNow(time);
        var revisionNumber = doc.RevisionNumber + 1;
        _repo.InsertRevision(c, tx, Guid.NewGuid().ToString(), doc.DocumentID, revisionNumber, DocumentRepository.DevelopmentStatus, user, now,
            previousRevisionId: doc.RevisionID, changeDescription: note);
        tx.Commit();
        audit.Record(new AuditEvent(Module, "DOCUMENT_REVISION_START", "OK")
        {
            EntityType = "Document",
            EntityId = doc.DocumentID,
            ProjectId = doc.OriginProjectID,
            Details = new { doc.DocumentNumber, Revision = revisionNumber, CurrentRelease = current.DocumentNumber, CurrentRevision = current.RevisionNumber },
        });
        _log.Info(Module, "RevisionStart", $"{doc.DocumentNumber}: nova revizija {revisionNumber} (veljavna izdaja {current.DocumentNumber} rev. {current.RevisionNumber}).");
        return Result.Success(revisionNumber);
    }

    /// <summary>
    /// Izdaja. Prva izdaja: nova ERP številka, rev. 1. Sprememba (<see cref="ReleasePlan.IsChange"/>) zahteva vprašalnik <paramref name="change"/>:
    /// zamenljiva = ista ERP številka, revizija +1, prejšnja revizija v <c>_Revizije</c>; nezamenljiva = nova ERP številka, <c>Nadomesca</c>,
    /// stara zaklenjena za nove projekte. Ob napaki se vse razveljavi (nove datoteke pobrisane, arhivirane vrnjene).
    /// </summary>
    public Result<ReleaseResult> Release(ReleasePlan plan, ReleaseApproval approval, IReleaseCadWriter writer, string user, ChangeInput? change = null)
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
        if (plan.IsChange)
        {
            if (change is null) return Result.Failure<ReleaseResult>("CHANGE_MISSING", "Kos je že izdan – izpolni vprašalnik spremembe.");
            if (change.Validate() is { Count: > 0 } invalid) return Result.Failure<ReleaseResult>("CHANGE_INVALID", string.Join(Environment.NewLine, invalid));
        }
        var changeDescription = approval.ChangeDescription.Trim();
        var interchangeable = plan.IsChange && change!.Decision == ChangeKind.Interchangeable;

        var doc = plan.Document!;
        var project = plan.Project!;
        var folder = plan.TargetFolder!;
        var previous = plan.CurrentRelease;
        using var op = _log.BeginOperation(Module, "Release", project: project.ProjectNumber);
        var now = SqliteDatabaseProvider.UtcNow(time);
        var created = new List<string>();
        var moved = new List<(string From, string To)>();
        var backups = new List<(string File, string Backup, bool ReadOnly)>();
        var versionDirs = new List<(string Dir, bool Existed, HashSet<string> Before)>();
        void CleanVersions()
        {
            foreach (var (dir, existed, filesBefore) in versionDirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir))
                    if (!filesBefore.Contains(f)) DeleteQuietly(f);
                if (!existed && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        try
        {
            // Stanje se ni medtem spremenilo (drug klik, druga instanca).
            var current = _repo.FindByNumber(c, doc.DocumentNumber, tx);
            if (current is null || current.StatusCode != DocumentRepository.DevelopmentStatus || current.RevisionID != doc.RevisionID)
                return Result.Failure<ReleaseResult>("RELEASE_STALE", "Dokument se je medtem spremenil – ponovi izdajo.");
            if (previous is not null && _repo.CurrentRelease(c, doc.DocumentNumber, tx)?.RevisionID != previous.RevisionID)
                return Result.Failure<ReleaseResult>("RELEASE_STALE", "Veljavna izdaja se je medtem spremenila – ponovi izdajo.");

            var erp = interchangeable ? previous!.ErpNumber! : FormatErp(_repo.AllocateCounter(c, tx, user, now));
            var revisionNumber = interchangeable ? previous!.RevisionNumber + 1 : 1;
            var targetModel = Path.Combine(folder, erp + ".ipt");
            var targetDrawing = plan.SourceDrawing is null ? null : Path.Combine(folder, erp + ".idw");

            // Sprememba: veljavni datoteki se najprej premakneta v arhiv – zamenljiva v _Revizije\<ERP>_R<n>,
            // nezamenljiva v _Nadomesceni\<ERP> (D17: nadomeščena številka se ne sme več uporabljati, ostane za sledljivost).
            if (previous is not null)
            {
                string Archive(string f) => interchangeable ? ArchivePath(f, previous.RevisionNumber) : SupersededPath(f);
                foreach (var f in plan.CurrentReleaseFiles!)
                    if (File.Exists(Archive(f)))
                        return Result.Failure<ReleaseResult>("ARCHIVE_EXISTS", $"Arhivska datoteka že obstaja: {Archive(f)} – izdaja preklicana, nič ni spremenjeno.");
                foreach (var f in plan.CurrentReleaseFiles!)
                {
                    var archive = Archive(f);
                    Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
                    File.Move(f, archive);
                    moved.Add((f, archive));
                }
            }
            foreach (var t in new[] { targetModel, targetDrawing }.OfType<string>())
                if (File.Exists(t))
                    throw new InvalidOperationException($"Datoteka že obstaja: {t}.");

            Directory.CreateDirectory(folder);
            // Inventor ob shranjevanju ustvari verzije v OldVersions (knjižnica in _Revizije) – po izdaji pobrišemo samo nove.
            foreach (var d in new[] { Path.Combine(folder, OldVersionsFolder), Path.Combine(folder, RevisionsFolder, OldVersionsFolder), Path.Combine(folder, SupersededFolder, OldVersionsFolder) })
                versionDirs.Add((d, Directory.Exists(d), Directory.Exists(d) ? Directory.GetFiles(d).ToHashSet(StringComparer.OrdinalIgnoreCase) : []));
            var job = new ReleaseCadJob(plan.SourceModel!, targetModel, plan.SourceDrawing, targetDrawing, erp, doc.DocumentNumber,
                approval.ReleasedByName.Trim(), approval.ApproverName.Trim(), approval.MfgApprover.Trim(), (time ?? TimeProvider.System).GetLocalNow().DateTime,
                revisionNumber, plan.IsChange && !interchangeable ? previous!.ErpNumber : null);
            var sourceHashes = new[] { job.SourceModel, job.SourceDrawing }.OfType<string>().ToDictionary(f => f, DocumentRegisterService.Sha256);
            ReleaseCadOutput output;
            try
            {
                output = writer.Write(job);
            }
            finally
            {
                created.AddRange(new[] { targetModel, targetDrawing }.OfType<string>().Where(File.Exists));
            }
            foreach (var t in new[] { targetModel, targetDrawing }.OfType<string>())
                if (!File.Exists(t)) throw new InvalidOperationException($"Inventor ni ustvaril datoteke {t}.");

            // Stare datoteke: Status = Superseded (D17). Pred tem varnostna kopija za razveljavitev.
            // Arhivirana risba se preusmeri na arhivirani model.
            var superseded = new List<SupersedeFile>();
            if (previous is not null)
            {
                var by = interchangeable ? $"{erp} rev. {revisionNumber.ToString(CultureInfo.InvariantCulture)}" : erp;
                var archivedModel = moved.FirstOrDefault(m => m.To.EndsWith(".ipt", StringComparison.OrdinalIgnoreCase));
                foreach (var (_, to) in moved.OrderBy(m => m.To.EndsWith(".idw", StringComparison.OrdinalIgnoreCase)))
                    superseded.Add(to.EndsWith(".idw", StringComparison.OrdinalIgnoreCase) && archivedModel.To is not null
                        ? new SupersedeFile(to, by, archivedModel.From, archivedModel.To)
                        : new SupersedeFile(to, by));
                foreach (var s in superseded)
                {
                    var backup = Path.Combine(Path.GetTempPath(), $"SEM_{Guid.NewGuid():N}{Path.GetExtension(s.File)}");
                    File.Copy(s.File, backup);
                    SetReadOnly(backup, false);
                    backups.Add((s.File, backup, File.GetAttributes(s.File).HasFlag(FileAttributes.ReadOnly)));
                    SetReadOnly(s.File, false);   // Inventor mora shraniti status; po izdaji spet samo za branje
                }
                writer.MarkSuperseded(superseded);
            }

            CleanVersions();
            foreach (var (f, hash) in sourceHashes)
                if (DocumentRegisterService.Sha256(f) != hash)
                    throw new InvalidOperationException($"Razvojna datoteka {f} se je med izdajo spremenila – izdaja preklicana.");

            var lib = paths.Relativize(folder) ?? throw new InvalidOperationException($"Mapa {folder} ni pod StorageRoot.");
            var revisionId = Guid.NewGuid().ToString();
            string documentId;
            foreach (var (from, to) in moved)
            {
                var oldRel = paths.Relativize(from)!.Value;
                var newRel = paths.Relativize(to)!.Value;
                _repo.MoveFile(c, tx, previous!.RevisionID, oldRel.RelativePath, Path.GetFileName(to), newRel.RelativePath, user, now);
            }
            if (interchangeable)
            {
                documentId = previous!.DocumentID;
                _repo.UpdateDescriptions(c, tx, documentId, doc.Description_SLO, doc.Description_ENG, user, now);
                _repo.InsertReleasedRevision(c, tx, revisionId, documentId, changeDescription, user, approval.Approver, approval.MfgApprover.Trim(),
                    lib.RootKey, lib.RelativePath, user, now, revisionNumber, previous.RevisionID,
                    Empty(output.Gabariti), Empty(plan.Material), Empty(plan.PostopekIzdelave));
                _repo.UpdateRevisionStatus(c, tx, previous.RevisionID, "SUPERSEDED", user, now);
            }
            else
            {
                documentId = Guid.NewGuid().ToString();
                _repo.InsertDocument(c, tx, documentId, erp, doc.TypeCode, project.ProjectID, doc.Description_SLO, doc.Description_ENG, user, now,
                    erpNumber: erp, developmentNumber: doc.DocumentNumber);
                _repo.InsertReleasedRevision(c, tx, revisionId, documentId, changeDescription, user, approval.Approver, approval.MfgApprover.Trim(),
                    lib.RootKey, lib.RelativePath, user, now, gabariti: Empty(output.Gabariti), material: Empty(plan.Material),
                    postopekIzdelave: Empty(plan.PostopekIzdelave));
                if (previous is not null)
                {
                    _repo.SetSupersedes(c, tx, documentId, previous.DocumentID);
                    _repo.LockDocument(c, tx, previous.DocumentID, user, now);
                    _repo.UpdateRevisionStatus(c, tx, previous.RevisionID, "SUPERSEDED", user, now);
                }
            }
            foreach (var (file, _, _) in backups)
            {
                var rel = paths.Relativize(file)!.Value;
                _repo.UpdateFileHash(c, tx, previous!.RevisionID, rel.RelativePath, new FileInfo(file).Length, DocumentRegisterService.Sha256(file), user, now);
            }
            foreach (var t in new[] { targetModel, targetDrawing }.OfType<string>())
            {
                var rel = paths.Relativize(t)!.Value;
                _repo.InsertFile(c, tx, revisionId, Path.GetFileName(t), rel.RootKey, rel.RelativePath, new FileInfo(t).Length, DocumentRegisterService.Sha256(t), user, now);
            }
            var states = _repo.ModelStates(c, doc.RevisionID);
            foreach (var s in states) _repo.InsertModelState(c, tx, revisionId, s, s == states[0]);
            _repo.EnsureProjectLink(c, tx, project.ProjectID, revisionId, "RELEASED_FROM", user, now);
            _repo.UpdateRevisionStatus(c, tx, doc.RevisionID, "RELEASED", user, now);

            string? changeNumber = null;
            if (plan.IsChange)
            {
                changeNumber = FormatChangeNumber(_repo.AllocateCounter(c, tx, user, now, DocumentRepository.ChangeScope));
                var proposed = change!.Proposed!.Value;
                _repo.InsertChangeRecord(c, tx, new ChangeRecordRow
                {
                    ChangeID = Guid.NewGuid().ToString(),
                    ChangeNumber = changeNumber,
                    DevelopmentDocumentID = doc.DocumentID,
                    PreviousDocumentID = previous!.DocumentID,
                    PreviousRevisionID = previous.RevisionID,
                    NewDocumentID = documentId,
                    NewRevisionID = revisionId,
                    Kind = ChangeChecklist.KindCode(change.Decision),
                    ProposedKind = ChangeChecklist.KindCode(proposed),
                    ChangeClass = change.Decision == ChangeKind.Interchangeable ? "II" : "I",
                    Reason = change.Reason.Trim(),
                    Description = change.Description.Trim(),
                    AnswersJson = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        ChecklistVersion = ChangeChecklist.Version,
                        Answers = ChangeChecklist.Questions.Select(q => new { q.Code, q.Text, Answer = ChangeChecklist.AnswerText(change.Answers[q.Code]) }),
                        ProjectsUsing = plan.ProjectsUsing ?? [],
                    }),
                    OverrideJustification = Empty(change.OverrideJustification),
                    StockDisposition = Empty(change.StockDisposition),
                    CustomerImpact = Empty(change.CustomerImpact),
                    CustomerApprovalRef = Empty(change.CustomerApprovalRef),
                    Verification = Empty(change.Verification),
                    ApprovedBy = approval.Approver,
                    MfgApprovedBy = approval.MfgApprover.Trim(),
                    CreatedAt = now,
                    CreatedBy = user,
                });
            }
            tx.Commit();
            foreach (var (_, backup, _) in backups) DeleteQuietly(backup);
            // Knjižnične datoteke samo za branje (D32, 04d) – veljavna izdaja in arhiv.
            foreach (var f in new[] { targetModel, targetDrawing }.OfType<string>().Concat(moved.Select(m => m.To)))
            {
                try { SetReadOnly(f, true); }
                catch (Exception ro) when (ro is IOException or UnauthorizedAccessException)
                { _log.Warning(Module, "Release", $"Atributa »samo za branje« ni bilo mogoče nastaviti na {f}: {ro.Message}"); }
            }

            audit.Record(new AuditEvent(Module, "DOCUMENT_RELEASE", "OK")
            {
                EntityType = "Document",
                EntityId = documentId,
                ProjectId = project.ProjectID,
                Details = new
                {
                    ErpNumber = erp, Revision = revisionNumber, DevelopmentNumber = doc.DocumentNumber, project.ProjectNumber, approval.Approver,
                    approval.MfgApprover, approval.ReleasedByName, ChangeDescription = changeDescription, Model = targetModel, Drawing = targetDrawing,
                    ChangeNumber = changeNumber, Kind = change is null ? null : ChangeChecklist.KindCode(change.Decision), Previous = previous?.DocumentNumber,
                    Archived = moved.Select(m => m.To).ToArray(), Superseded = backups.Select(b => b.File).ToArray(),
                },
            });
            op.Complete($"{doc.DocumentNumber} → {erp} rev. {revisionNumber}" + (changeNumber is null ? "" : $" ({changeNumber})"));
            return Result.Success(new ReleaseResult(erp, revisionNumber, doc.DocumentNumber, targetModel, targetDrawing, changeNumber, change?.Decision,
                moved.Select(m => m.To).ToList()));
        }
        catch (Exception ex)
        {
            tx.Rollback();
            foreach (var f in created) DeleteQuietly(f);
            try { CleanVersions(); }
            catch (Exception cl) when (cl is IOException or UnauthorizedAccessException) { _log.Error(Module, "Cleanup", cl.Message); }
            var restored = new List<string>();
            foreach (var (file, backup, readOnly) in backups)
            {
                try { SetReadOnly(file, false); File.Copy(backup, file, overwrite: true); File.Delete(backup); SetReadOnly(file, readOnly); }
                catch (Exception cp) when (cp is IOException or UnauthorizedAccessException)
                { _log.Error(Module, "Cleanup", $"Datoteke {file} ni bilo mogoče obnoviti iz {backup}: {cp.Message}"); }
            }
            foreach (var (from, to) in Enumerable.Reverse(moved))
            {
                try
                {
                    if (!File.Exists(from)) { File.Move(to, from); restored.Add(from); }
                }
                catch (Exception mv) when (mv is IOException or UnauthorizedAccessException)
                { _log.Error(Module, "Cleanup", $"Datoteke {to} ni bilo mogoče vrniti na {from}: {mv.Message}"); }
            }
            foreach (var dir in moved.Select(m => Path.GetDirectoryName(m.To)!).Distinct())
            {
                try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
                catch (Exception dd) when (dd is IOException or UnauthorizedAccessException) { _log.Error(Module, "Cleanup", dd.Message); }
            }
            _log.Error(Module, "Release", $"Izdaja {doc.DocumentNumber} ni uspela: {ex.Message}");
            audit.Record(new AuditEvent(Module, "DOCUMENT_RELEASE", "FAILED")
            {
                EntityType = "Document",
                EntityId = doc.DocumentID,
                ProjectId = project.ProjectID,
                Details = new { doc.DocumentNumber, Error = ex.Message, Removed = created, Restored = restored },
            });
            return Result.Failure<ReleaseResult>("RELEASE_FAILED",
                $"Izdaja ni uspela: {ex.Message}\nUstvarjene knjižnične datoteke so pobrisane, arhivirane vrnjene, ERP številka ni porabljena.");
        }
    }

    private static string? Empty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
