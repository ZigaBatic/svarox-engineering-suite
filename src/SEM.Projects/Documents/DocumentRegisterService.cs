using System.Globalization;
using System.Security.Cryptography;
using SEM.Core;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;

namespace SEM.Projects.Documents;

/// <summary>Dokument, kot ga zajame Add-In: podatki iz Inventorja + neposredne reference (polne poti).</summary>
public sealed record DocumentCapture(CadDocumentSnapshot Snapshot, IReadOnlyList<string> References);

public sealed record RegisterItem(string Number, string File, string Result);

public sealed record DocumentRegisterReport(
    string ProjectNumber,
    IReadOnlyList<RegisterItem> Added,
    IReadOnlyList<RegisterItem> Updated,
    IReadOnlyList<RegisterItem> Skipped,
    IReadOnlyList<string> Warnings);

public enum DocumentIntegrity { Ok, Changed, Missing, NoChecksum }

/// <summary>
/// Register dokumentov (faza 04a). Zapisuje samo v bazo – CAD datotek ne spreminja.
/// Številka dokumenta = ime datoteke brez končnice (D15: številka = Part Number = ime datoteke);
/// risba z enakim imenom (<c>.idw</c> ob modelu) je datoteka iste revizije (ena številka za CAD in risbo).
/// Registrirajo se samo datoteke v mapi projekta; vse ostale (knjižnica, Content Center …) samo kot reference.
/// Ista številka na drugi lokaciji = konflikt (dokument se ne vpiše).
/// </summary>
public sealed class DocumentRegisterService(
    PathResolver paths,
    IDatabaseProvider database,
    ProjectOpenService projects,
    IAuditTrail audit,
    ISemLogger? logger = null,
    TimeProvider? time = null)
{
    public const string Module = "Documents";
    private readonly ISemLogger _log = logger ?? NullLogger.Instance;
    private readonly DocumentRepository _repo = new();

    private static readonly Dictionary<string, string> ModelTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".ipt"] = "IPT",
        [".iam"] = "IAM",
    };

    public Result<DocumentRegisterReport> Register(string projectId, IReadOnlyList<DocumentCapture> captures, string user)
    {
        var project = projects.Projects(includeClosed: true).FirstOrDefault(p => p.ProjectID == projectId);
        if (project is null) return Result.Failure<DocumentRegisterReport>("PROJECT_UNKNOWN", "Projekt ni v registru.");
        var folder = projects.ProjectFolder(project);
        if (folder is null || !Directory.Exists(folder) || project.RootKey is null || project.RelativePath is null)
            return Result.Failure<DocumentRegisterReport>("PROJECT_FOLDER_MISSING", $"Mapa projekta {project.ProjectNumber} ne obstaja.");

        using var op = _log.BeginOperation(Module, "Register", project: project.ProjectNumber);
        var added = new List<RegisterItem>();
        var updated = new List<RegisterItem>();
        var skipped = new List<RegisterItem>();
        var warnings = new List<string>();
        var now = SqliteDatabaseProvider.UtcNow(time);

        // Ena zajeta datoteka enkrat; risbe niso samostojni dokumenti.
        var models = captures
            .Where(c => c.Snapshot.FullFileName is not null)
            .GroupBy(c => Path.GetFullPath(c.Snapshot.FullFileName!), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var revisions = new Dictionary<string, (string RevisionId, DocumentCapture Capture)>(StringComparer.OrdinalIgnoreCase);

        foreach (var capture in models)
        {
            var file = Path.GetFullPath(capture.Snapshot.FullFileName!);
            var number = Path.GetFileNameWithoutExtension(file);
            if (!ModelTypes.TryGetValue(Path.GetExtension(file), out var typeCode))
            {
                skipped.Add(new(number, file, "ni model (IPT/IAM)"));
                continue;
            }
            var rel = RelativeInProject(folder, file);
            if (rel is null)
            {
                skipped.Add(new(number, file, "ni v mapi projekta"));
                continue;
            }
            if (!File.Exists(file))
            {
                skipped.Add(new(number, file, "datoteka ne obstaja (dokument ni shranjen?)"));
                continue;
            }

            var relativePath = $"{project.RelativePath}/{rel}";
            var existing = _repo.FindByNumber(c, number, tx);
            var atFile = _repo.DocumentAtFile(c, project.RootKey, relativePath, tx);
            if (existing is not null && !string.Equals(atFile, existing.DocumentNumber, StringComparison.OrdinalIgnoreCase))
            {
                skipped.Add(new(number, file, $"številka {number} je že registrirana za drugo datoteko"
                    + (existing.OriginProjectNumber is null ? "" : $" (projekt {existing.OriginProjectNumber})")));
                continue;
            }
            if (existing is not null && existing.StatusCode != DocumentRepository.DevelopmentStatus)
            {
                skipped.Add(new(number, file, $"dokument je v statusu »{existing.StatusName}« – register ga ne spreminja"));
                continue;
            }

            var snap = capture.Snapshot;
            var slo = Empty(snap.Get(CadDocumentSnapshot.Custom, "Description_SLO")) ?? Empty(snap.Get(CadDocumentSnapshot.DesignTracking, "Description"));
            var eng = Empty(snap.Get(CadDocumentSnapshot.Custom, "Description_ENG"));
            var revisionNumber = int.TryParse(snap.Get(CadDocumentSnapshot.Summary, "Revision Number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rn) && rn >= 1 ? rn : 1;

            string revisionId;
            if (existing is null)
            {
                var documentId = Guid.NewGuid().ToString();
                revisionId = Guid.NewGuid().ToString();
                _repo.InsertDocument(c, tx, documentId, number, typeCode, project.ProjectID, slo, eng, user, now);
                _repo.InsertRevision(c, tx, revisionId, documentId, revisionNumber, DocumentRepository.DevelopmentStatus, user, now);
                added.Add(new(number, file, $"rev. {revisionNumber}"));
            }
            else
            {
                revisionId = existing.RevisionID;
                _repo.UpdateDescriptions(c, tx, existing.DocumentID, slo, eng, user, now);
                if (existing.PreviousRevisionID is not null)
                {
                    // Revizijo po »Nova revizija« vodi register (04c) – Revision Number v razvojnem CAD se ne upošteva.
                    if (existing.RevisionNumber != revisionNumber)
                        warnings.Add($"{number}: Revision Number v CAD ({revisionNumber}) ≠ register (rev. {existing.RevisionNumber}) – velja register.");
                    revisionNumber = existing.RevisionNumber;
                }
                else if (existing.RevisionNumber != revisionNumber)
                    _repo.UpdateRevisionNumber(c, tx, revisionId, revisionNumber, user, now);
                _repo.ClearRevisionDetails(c, tx, revisionId);
                updated.Add(new(number, file, $"rev. {revisionNumber}"));
            }

            AddFile(c, tx, revisionId, file, project.RootKey, relativePath, user, now);
            var drawing = Path.ChangeExtension(file, ".idw");
            if (File.Exists(drawing))
                AddFile(c, tx, revisionId, drawing, project.RootKey, $"{project.RelativePath}/{RelativeInProject(folder, drawing)}", user, now);

            foreach (var state in snap.ModelStates.Distinct(StringComparer.Ordinal))
                _repo.InsertModelState(c, tx, revisionId, state, IsPrimary(state, snap.ModelStates));
            _repo.EnsureProjectLink(c, tx, project.ProjectID, revisionId, "CREATED", user, now);

            var partNumber = snap.Get(CadDocumentSnapshot.DesignTracking, "Part Number");
            if (!string.IsNullOrWhiteSpace(partNumber) && !string.Equals(partNumber, number, StringComparison.OrdinalIgnoreCase))
                warnings.Add($"{number}: Part Number »{partNumber}« se razlikuje od imena datoteke (številka v registru = ime datoteke).");
            revisions[file] = (revisionId, capture);
        }

        // Reference šele, ko so vpisani vsi dokumenti (otrok je lahko zajet za staršem).
        foreach (var (_, (revisionId, capture)) in revisions)
        {
            foreach (var reference in capture.References.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var childNumber = Path.GetFileNameWithoutExtension(reference);
                var child = _repo.FindByNumber(c, childNumber, tx);
                var shown = paths.Relativize(reference) is { } r ? $"{r.RootKey}:{r.RelativePath}" : reference;
                _repo.InsertReference(c, tx, revisionId, child?.RevisionID, childNumber, shown, File.Exists(reference));
            }
        }

        tx.Commit();
        audit.Record(new AuditEvent(Module, "DOCUMENTS_REGISTER", "OK")
        {
            EntityType = "Project",
            EntityId = project.ProjectID,
            ProjectId = project.ProjectID,
            Details = new { project.ProjectNumber, Added = added.Count, Updated = updated.Count, Skipped = skipped.Count },
        });
        op.Complete($"Novih {added.Count}, posodobljenih {updated.Count}, izpuščenih {skipped.Count}.");
        return Result.Success(new DocumentRegisterReport(project.ProjectNumber, added, updated, skipped, warnings));
    }

    /// <summary>Dokumenti registra (vsi ali enega projekta).</summary>
    public IReadOnlyList<DocumentListRow> Documents(string? projectId = null)
    {
        using var c = database.OpenConnection();
        return _repo.Documents(c, projectId);
    }

    public IReadOnlyList<DocumentFileRow> Files(string revisionId)
    {
        using var c = database.OpenConnection();
        return _repo.Files(c, revisionId);
    }

    /// <summary>Zapisi o spremembah dokumenta (D35).</summary>
    public IReadOnlyList<ChangeRecordRow> Changes(string documentId)
    {
        using var c = database.OpenConnection();
        return _repo.Changes(c, documentId);
    }

    /// <summary>ERP dokumenti, izdani iz razvojne številke (D32).</summary>
    public IReadOnlyList<string> ReleasedAs(string developmentNumber)
    {
        using var c = database.OpenConnection();
        return _repo.ReleasedAs(c, developmentNumber);
    }

    public IReadOnlyList<string> ModelStates(string revisionId)
    {
        using var c = database.OpenConnection();
        return _repo.ModelStates(c, revisionId);
    }

    /// <summary>Ali je datoteka enaka zabeleženi (SHA-256). Spremembo zazna, ne prepreči (SRS 17).</summary>
    public DocumentIntegrity Check(DocumentFileRow file, out string? absolutePath)
    {
        absolutePath = null;
        try { absolutePath = paths.Resolve(file.RootKey, file.RelativePath); }
        catch (PathResolutionException) { return DocumentIntegrity.Missing; }
        if (!File.Exists(absolutePath)) return DocumentIntegrity.Missing;
        if (file.Sha256 is null) return DocumentIntegrity.NoChecksum;
        return string.Equals(Sha256(absolutePath), file.Sha256, StringComparison.OrdinalIgnoreCase) ? DocumentIntegrity.Ok : DocumentIntegrity.Changed;
    }

    private void AddFile(System.Data.Common.DbConnection c, System.Data.Common.DbTransaction tx, string revisionId, string file,
        string rootKey, string relativePath, string user, string now) =>
        _repo.InsertFile(c, tx, revisionId, Path.GetFileName(file), rootKey, relativePath, new FileInfo(file).Length, Sha256(file), user, now);

    public static string Sha256(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    private static string? RelativeInProject(string folder, string file)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return file.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? file[root.Length..].Replace('\\', '/') : null;
    }

    private static bool IsPrimary(string state, IReadOnlyList<string> states) =>
        states.Count > 0 && string.Equals(states[0], state, StringComparison.Ordinal);

    private static string? Empty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
