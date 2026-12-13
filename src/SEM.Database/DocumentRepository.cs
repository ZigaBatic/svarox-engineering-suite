using System.Data.Common;
using Dapper;

namespace SEM.Database;

/// <summary>Dokument z zadnjo revizijo in glavno datoteko (za register in stran Dokumenti).</summary>
public sealed class DocumentListRow
{
    public string DocumentID { get; init; } = "";
    public string DocumentNumber { get; init; } = "";
    public string? ErpNumber { get; init; }
    public string? DevelopmentNumber { get; init; }
    public string TypeCode { get; init; } = "";
    public string? Description_SLO { get; init; }
    public string? Description_ENG { get; init; }
    public string? OriginProjectID { get; init; }
    public string? OriginProjectNumber { get; init; }
    public bool LockedForNewUse { get; init; }
    public string RevisionID { get; init; } = "";
    public string? PreviousRevisionID { get; init; }
    public int RevisionNumber { get; init; }
    public string StatusCode { get; init; } = "";
    public string StatusName { get; init; } = "";
    public string CreatedAt { get; init; } = "";
    public string? ModifiedAt { get; init; }
}

public sealed class DocumentFileRow
{
    public string FileID { get; init; } = "";
    public string RevisionID { get; init; } = "";
    public string FileName { get; init; } = "";
    public string RootKey { get; init; } = "";
    public string RelativePath { get; init; } = "";
    public long? SizeBytes { get; init; }
    public string? Sha256 { get; init; }
    public string? CapturedAt { get; init; }
}

/// <summary>Register dokumentov (Documents, DocumentRevisions, DocumentFiles, DocumentModelStates, DocumentReferences). Pisanje v transakciji klicatelja.</summary>
public sealed class DocumentRepository
{
    public const string DevelopmentStatus = "DEVELOPMENT";

    private const string DocumentSelect = """
        SELECT d.DocumentID, d.DocumentNumber, d.ErpNumber, d.DevelopmentNumber, t.Code AS TypeCode,
               d.Description_SLO, d.Description_ENG, d.OriginProjectID, p.ProjectNumber AS OriginProjectNumber,
               d.LockedForNewUse, r.RevisionID, r.PreviousRevisionID, r.RevisionNumber, s.Code AS StatusCode, s.Name_SLO AS StatusName,
               d.CreatedAt, d.ModifiedAt
        FROM Documents d
        JOIN DocumentTypes t ON t.TypeID = d.TypeID
        JOIN DocumentRevisions r ON r.DocumentID = d.DocumentID
             AND r.RevisionNumber = (SELECT MAX(RevisionNumber) FROM DocumentRevisions WHERE DocumentID = d.DocumentID)
        JOIN RevisionStatuses s ON s.StatusID = r.StatusID
        LEFT JOIN Projects p ON p.ProjectID = d.OriginProjectID
        """;

    public IReadOnlyList<DocumentListRow> Documents(DbConnection c, string? projectId = null) =>
        c.Query<DocumentListRow>(DocumentSelect + "\n" + """
            WHERE @projectId IS NULL OR d.OriginProjectID = @projectId
               OR d.DocumentID IN (SELECT r2.DocumentID FROM ProjectDocumentLinks l JOIN DocumentRevisions r2 ON r2.RevisionID = l.RevisionID
                                   WHERE l.ProjectID = @projectId)
            ORDER BY d.DocumentNumber COLLATE NOCASE
            """, new { projectId }).ToList();

    public DocumentListRow? FindByNumber(DbConnection c, string number, DbTransaction? tx = null) =>
        c.QuerySingleOrDefault<DocumentListRow>(DocumentSelect + " WHERE d.DocumentNumber = @number COLLATE NOCASE", new { number }, tx);

    public IReadOnlyList<DocumentFileRow> Files(DbConnection c, string revisionId, DbTransaction? tx = null) =>
        c.Query<DocumentFileRow>("SELECT * FROM DocumentFiles WHERE RevisionID = @revisionId ORDER BY FileName", new { revisionId }, tx).ToList();

    public IReadOnlyList<DocumentFileRow> AllFiles(DbConnection c) =>
        c.Query<DocumentFileRow>("SELECT * FROM DocumentFiles").ToList();

    public IReadOnlyList<string> ModelStates(DbConnection c, string revisionId) =>
        c.Query<string>("SELECT Name FROM DocumentModelStates WHERE RevisionID = @revisionId ORDER BY IsPrimary DESC, Name", new { revisionId }).ToList();

    /// <summary>Dokument, ki mu pripada datoteka na tej lokaciji (ne glede na velike/male črke).</summary>
    public string? DocumentAtFile(DbConnection c, string rootKey, string relativePath, DbTransaction tx) =>
        c.ExecuteScalar<string?>("""
            SELECT d.DocumentNumber FROM DocumentFiles f
            JOIN DocumentRevisions r ON r.RevisionID = f.RevisionID JOIN Documents d ON d.DocumentID = r.DocumentID
            WHERE f.RootKey = @rootKey AND f.RelativePath = @relativePath COLLATE NOCASE
            """, new { rootKey, relativePath }, tx);

    public void InsertDocument(DbConnection c, DbTransaction tx, string documentId, string number, string typeCode, string? projectId,
        string? descriptionSlo, string? descriptionEng, string user, string now, string? erpNumber = null, string? developmentNumber = null)
    {
        var n = c.Execute("""
            INSERT INTO Documents (DocumentID, DocumentNumber, ErpNumber, DevelopmentNumber, TypeID, OriginProjectID, Description_SLO, Description_ENG, CreatedAt, CreatedBy)
            SELECT @documentId, @number, @erpNumber, @developmentNumber, TypeID, @projectId, @descriptionSlo, @descriptionEng, @now, @user
            FROM DocumentTypes WHERE Code = @typeCode
            """, new { documentId, number, erpNumber, developmentNumber, typeCode, projectId, descriptionSlo, descriptionEng, now, user }, tx);
        if (n != 1) throw new InvalidOperationException($"Vrsta dokumenta {typeCode} ne obstaja.");
    }

    public void UpdateDescriptions(DbConnection c, DbTransaction tx, string documentId, string? descriptionSlo, string? descriptionEng, string user, string now) =>
        c.Execute("""
            UPDATE Documents SET Description_SLO = @descriptionSlo, Description_ENG = @descriptionEng, ModifiedAt = @now, ModifiedBy = @user
            WHERE DocumentID = @documentId
            """, new { documentId, descriptionSlo, descriptionEng, now, user }, tx);

    public void InsertRevision(DbConnection c, DbTransaction tx, string revisionId, string documentId, int revisionNumber, string statusCode, string user, string now,
        string? previousRevisionId = null, string? changeDescription = null) =>
        c.Execute("""
            INSERT INTO DocumentRevisions (RevisionID, DocumentID, RevisionNumber, PreviousRevisionID, StatusID, ChangeDescription, CreatedAt, CreatedBy)
            SELECT @revisionId, @documentId, @revisionNumber, @previousRevisionId, StatusID, @changeDescription, @now, @user FROM RevisionStatuses WHERE Code = @statusCode
            """, new { revisionId, documentId, revisionNumber, previousRevisionId, changeDescription, statusCode, now, user }, tx);

    /// <summary>Izdana revizija (D32): status Izdan, kdo je izdal in potrdil, lokacija v knjižnici, lastnosti za stran Knjižnica (0005).</summary>
    public void InsertReleasedRevision(DbConnection c, DbTransaction tx, string revisionId, string documentId, string changeDescription,
        string releasedBy, string approvedBy, string mfgApprovedBy, string libraryRootKey, string libraryRelativePath, string user, string now,
        int revisionNumber = 1, string? previousRevisionId = null, string? gabariti = null, string? material = null, string? postopekIzdelave = null)
    {
        var n = c.Execute("""
            INSERT INTO DocumentRevisions (RevisionID, DocumentID, RevisionNumber, PreviousRevisionID, StatusID, ChangeDescription, ReleasedAt, ReleasedBy, ApprovedBy, MfgApprovedBy,
                                           LibraryRootKey, LibraryRelativePath, Gabariti, Material, PostopekIzdelave, CreatedAt, CreatedBy)
            SELECT @revisionId, @documentId, @revisionNumber, @previousRevisionId, StatusID, @changeDescription, @now, @releasedBy, @approvedBy, @mfgApprovedBy,
                   @libraryRootKey, @libraryRelativePath, @gabariti, @material, @postopekIzdelave, @now, @user
            FROM RevisionStatuses WHERE Code = 'RELEASED'
            """, new { revisionId, documentId, revisionNumber, previousRevisionId, changeDescription, releasedBy, approvedBy, mfgApprovedBy, libraryRootKey, libraryRelativePath,
                       gabariti, material, postopekIzdelave, now, user }, tx);
        if (n != 1) throw new InvalidOperationException("Status RELEASED ne obstaja.");
    }

    public void UpdateRevisionStatus(DbConnection c, DbTransaction tx, string revisionId, string statusCode, string user, string now)
    {
        var n = c.Execute("""
            UPDATE DocumentRevisions SET StatusID = (SELECT StatusID FROM RevisionStatuses WHERE Code = @statusCode), ModifiedAt = @now, ModifiedBy = @user
            WHERE RevisionID = @revisionId AND EXISTS (SELECT 1 FROM RevisionStatuses WHERE Code = @statusCode)
            """, new { revisionId, statusCode, now, user }, tx);
        if (n != 1) throw new InvalidOperationException($"Revizije ni bilo mogoče nastaviti na {statusCode}.");
    }

    /// <summary>Izdani (ERP) dokumenti, ki izhajajo iz razvojne številke.</summary>
    public IReadOnlyList<string> ReleasedAs(DbConnection c, string developmentNumber) =>
        c.Query<string>("SELECT DocumentNumber FROM Documents WHERE DevelopmentNumber = @developmentNumber COLLATE NOCASE AND ErpNumber IS NOT NULL ORDER BY DocumentNumber",
            new { developmentNumber }).ToList();

    public const string ErpScope = "ERP";
    public const string ChangeScope = "SP";

    /// <summary>Naslednja vrednost števca brez rezervacije (samo prikaz).</summary>
    public long PeekCounter(DbConnection c, string scope = ErpScope) =>
        c.ExecuteScalar<long?>("SELECT NextValue FROM ErpCounters WHERE Scope = @scope", new { scope }) ?? throw new InvalidOperationException($"Števec {scope} ne obstaja.");

    /// <summary>Rezervira naslednjo vrednost števca v transakciji (ERP – D16, SP – D35).</summary>
    public long AllocateCounter(DbConnection c, DbTransaction tx, string user, string now, string scope = ErpScope) =>
        c.ExecuteScalar<long?>("""
            UPDATE ErpCounters SET NextValue = NextValue + 1, ModifiedAt = @now, ModifiedBy = @user WHERE Scope = @scope
            RETURNING NextValue - 1
            """, new { now, user, scope }, tx) ?? throw new InvalidOperationException($"Števec {scope} ne obstaja.");

    /// <summary>Veljaven (nezaklenjen, izdan) ERP dokument, ki izhaja iz razvojne številke – cilj spremembe (D17).</summary>
    public DocumentListRow? CurrentRelease(DbConnection c, string developmentNumber, DbTransaction? tx = null) =>
        c.QuerySingleOrDefault<DocumentListRow>(DocumentSelect + """

            WHERE d.DevelopmentNumber = @developmentNumber COLLATE NOCASE AND d.ErpNumber IS NOT NULL AND d.LockedForNewUse = 0 AND s.Code = 'RELEASED'
            ORDER BY d.CreatedAt DESC LIMIT 1
            """, new { developmentNumber }, tx);

    public void LockDocument(DbConnection c, DbTransaction tx, string documentId, string user, string now) =>
        c.Execute("UPDATE Documents SET LockedForNewUse = 1, ModifiedAt = @now, ModifiedBy = @user WHERE DocumentID = @documentId",
            new { documentId, now, user }, tx);

    public void SetSupersedes(DbConnection c, DbTransaction tx, string documentId, string supersededId) =>
        c.Execute("UPDATE Documents SET SupersedesDocumentID = @supersededId WHERE DocumentID = @documentId", new { documentId, supersededId }, tx);

    public void MoveFile(DbConnection c, DbTransaction tx, string revisionId, string oldRelativePath, string newFileName, string newRelativePath, string user, string now) =>
        c.Execute("""
            UPDATE DocumentFiles SET FileName = @newFileName, RelativePath = @newRelativePath, ModifiedAt = @now, ModifiedBy = @user
            WHERE RevisionID = @revisionId AND RelativePath = @oldRelativePath
            """, new { revisionId, oldRelativePath, newFileName, newRelativePath, now, user }, tx);

    public void UpdateFileHash(DbConnection c, DbTransaction tx, string revisionId, string relativePath, long size, string sha256, string user, string now) =>
        c.Execute("""
            UPDATE DocumentFiles SET SizeBytes = @size, Sha256 = @sha256, CapturedAt = @now, ModifiedAt = @now, ModifiedBy = @user
            WHERE RevisionID = @revisionId AND RelativePath = @relativePath
            """, new { revisionId, relativePath, size, sha256, now, user }, tx);

    public void InsertChangeRecord(DbConnection c, DbTransaction tx, ChangeRecordRow r) =>
        c.Execute("""
            INSERT INTO ChangeRecords (ChangeID, ChangeNumber, DevelopmentDocumentID, PreviousDocumentID, PreviousRevisionID, NewDocumentID, NewRevisionID,
                                       Kind, ProposedKind, ChangeClass, Reason, Description, AnswersJson, OverrideJustification, StockDisposition,
                                       CustomerImpact, CustomerApprovalRef, Verification, ApprovedBy, MfgApprovedBy, CreatedAt, CreatedBy)
            VALUES (@ChangeID, @ChangeNumber, @DevelopmentDocumentID, @PreviousDocumentID, @PreviousRevisionID, @NewDocumentID, @NewRevisionID,
                    @Kind, @ProposedKind, @ChangeClass, @Reason, @Description, @AnswersJson, @OverrideJustification, @StockDisposition,
                    @CustomerImpact, @CustomerApprovalRef, @Verification, @ApprovedBy, @MfgApprovedBy, @CreatedAt, @CreatedBy)
            """, r, tx);

    /// <summary>Spremembe, ki zadevajo dokument (kot prejšnji ali novi).</summary>
    public IReadOnlyList<ChangeRecordRow> Changes(DbConnection c, string documentId) =>
        c.Query<ChangeRecordRow>("""
            SELECT * FROM ChangeRecords WHERE PreviousDocumentID = @documentId OR NewDocumentID = @documentId OR DevelopmentDocumentID = @documentId
            ORDER BY ChangeNumber
            """, new { documentId }).ToList();

    /// <summary>Projekti, katerih registrirani sestavi se sklicujejo na številko dokumenta (vpliv spremembe – S).</summary>
    public IReadOnlyList<string> ProjectsUsing(DbConnection c, string documentNumber) =>
        c.Query<string>("""
            SELECT DISTINCT p.ProjectNumber || ' (' || d.DocumentNumber || ')'
            FROM DocumentReferences ref
            JOIN DocumentRevisions r ON r.RevisionID = ref.ParentRevisionID
            JOIN Documents d ON d.DocumentID = r.DocumentID
            LEFT JOIN Projects p ON p.ProjectID = d.OriginProjectID
            WHERE ref.ChildDocumentNumber = @documentNumber COLLATE NOCASE AND p.ProjectNumber IS NOT NULL
            ORDER BY 1
            """, new { documentNumber }).ToList();

    public void UpdateRevisionNumber(DbConnection c, DbTransaction tx, string revisionId, int revisionNumber, string user, string now) =>
        c.Execute("UPDATE DocumentRevisions SET RevisionNumber = @revisionNumber, ModifiedAt = @now, ModifiedBy = @user WHERE RevisionID = @revisionId",
            new { revisionId, revisionNumber, now, user }, tx);

    /// <summary>Datoteke, Model States in reference revizije se ob ponovni registraciji zamenjajo (stanje »zdaj«).</summary>
    public void ClearRevisionDetails(DbConnection c, DbTransaction tx, string revisionId)
    {
        c.Execute("DELETE FROM DocumentFiles WHERE RevisionID = @revisionId", new { revisionId }, tx);
        c.Execute("DELETE FROM DocumentModelStates WHERE RevisionID = @revisionId", new { revisionId }, tx);
        c.Execute("DELETE FROM DocumentReferences WHERE ParentRevisionID = @revisionId", new { revisionId }, tx);
    }

    public void InsertFile(DbConnection c, DbTransaction tx, string revisionId, string fileName, string rootKey, string relativePath,
        long size, string sha256, string user, string now) =>
        c.Execute("""
            INSERT INTO DocumentFiles (FileID, RevisionID, FileName, RootKey, RelativePath, SizeBytes, Sha256, CapturedAt, CreatedAt, CreatedBy)
            VALUES (@id, @revisionId, @fileName, @rootKey, @relativePath, @size, @sha256, @now, @now, @user)
            """, new { id = Guid.NewGuid().ToString(), revisionId, fileName, rootKey, relativePath, size, sha256, now, user }, tx);

    public void InsertModelState(DbConnection c, DbTransaction tx, string revisionId, string name, bool isPrimary) =>
        c.Execute("INSERT INTO DocumentModelStates (ModelStateID, RevisionID, Name, IsPrimary) VALUES (@id, @revisionId, @name, @isPrimary)",
            new { id = Guid.NewGuid().ToString(), revisionId, name, isPrimary }, tx);

    public void InsertReference(DbConnection c, DbTransaction tx, string parentRevisionId, string? childRevisionId, string childNumber, string referencedPath, bool resolved) =>
        c.Execute("""
            INSERT INTO DocumentReferences (ReferenceID, ParentRevisionID, ChildRevisionID, ChildDocumentNumber, ReferencedPath, IsResolved)
            VALUES (@id, @parentRevisionId, @childRevisionId, @childNumber, @referencedPath, @resolved)
            """, new { id = Guid.NewGuid().ToString(), parentRevisionId, childRevisionId, childNumber, referencedPath, resolved }, tx);

    public void EnsureProjectLink(DbConnection c, DbTransaction tx, string projectId, string revisionId, string linkType, string user, string now)
    {
        var exists = c.ExecuteScalar<long>("SELECT COUNT(*) FROM ProjectDocumentLinks WHERE ProjectID = @projectId AND RevisionID = @revisionId AND LinkType = @linkType",
            new { projectId, revisionId, linkType }, tx);
        if (exists == 0)
            c.Execute("""
                INSERT INTO ProjectDocumentLinks (LinkID, ProjectID, RevisionID, LinkType, CreatedAt, CreatedBy)
                VALUES (@id, @projectId, @revisionId, @linkType, @now, @user)
                """, new { id = Guid.NewGuid().ToString(), projectId, revisionId, linkType, now, user }, tx);
    }

    /// <summary>
    /// Knjižnica (04d-2): izdani ERP dokumenti z zadnjo revizijo. Nadomeščeni (zaklenjeni) samo, če <paramref name="includeSuperseded"/>.
    /// </summary>
    public IReadOnlyList<LibraryRow> LibraryItems(DbConnection c, bool includeSuperseded) =>
        c.Query<LibraryRow>("""
            SELECT d.DocumentID, d.ErpNumber, d.DevelopmentNumber, t.Code AS TypeCode, d.Description_SLO, d.Description_ENG,
                   d.LockedForNewUse, p.ProjectNumber AS OriginProjectNumber,
                   r.RevisionID, r.RevisionNumber, s.Code AS StatusCode, r.ReleasedAt, r.ReleasedBy, r.ApprovedBy, r.MfgApprovedBy,
                   r.LibraryRootKey, r.LibraryRelativePath, r.Gabariti, r.Material, r.PostopekIzdelave,
                   sup.ErpNumber AS Supersedes,
                   (SELECT n.ErpNumber FROM Documents n WHERE n.SupersedesDocumentID = d.DocumentID) AS SupersededBy
            FROM Documents d
            JOIN DocumentTypes t ON t.TypeID = d.TypeID
            JOIN DocumentRevisions r ON r.DocumentID = d.DocumentID
                 AND r.RevisionNumber = (SELECT MAX(RevisionNumber) FROM DocumentRevisions WHERE DocumentID = d.DocumentID)
            JOIN RevisionStatuses s ON s.StatusID = r.StatusID
            LEFT JOIN Projects p ON p.ProjectID = d.OriginProjectID
            LEFT JOIN Documents sup ON sup.DocumentID = d.SupersedesDocumentID
            WHERE d.ErpNumber IS NOT NULL
              AND ((d.LockedForNewUse = 0 AND s.Code = 'RELEASED') OR @includeSuperseded = 1)
            ORDER BY d.ErpNumber
            """, new { includeSuperseded = includeSuperseded ? 1 : 0 }).ToList();

    /// <summary>Vse revizije dokumenta (zgodovina na strani Knjižnica).</summary>
    public IReadOnlyList<RevisionHistoryRow> RevisionHistory(DbConnection c, string documentId) =>
        c.Query<RevisionHistoryRow>("""
            SELECT r.RevisionNumber, s.Name_SLO AS StatusName, r.ReleasedAt, r.ReleasedBy, r.ChangeDescription
            FROM DocumentRevisions r JOIN RevisionStatuses s ON s.StatusID = r.StatusID
            WHERE r.DocumentID = @documentId ORDER BY r.RevisionNumber
            """, new { documentId }).ToList();

    /// <summary>Prikazno ime uporabnika = polno ime iz Inventorja (D32). Vrne true, če se je spremenilo.</summary>
    public bool UpdateDisplayName(DbConnection c, string account, string displayName, string now) =>
        c.Execute("""
            UPDATE Users SET DisplayName = @displayName, ModifiedAt = @now, ModifiedBy = @account
            WHERE WindowsAccount = @account AND DisplayName <> @displayName
            """, new { account, displayName, now }) == 1;

    /// <summary>Aktivni uporabniki (izbira potrjevalca – D32).</summary>
    public IReadOnlyList<UserRow> ActiveUsers(DbConnection c) =>
        c.Query<UserRow>("SELECT WindowsAccount, DisplayName FROM Users WHERE Active = 1 ORDER BY DisplayName COLLATE NOCASE").ToList();
}

public sealed record UserRow(string WindowsAccount, string DisplayName);

/// <summary>Izdan kos v knjižnici (04d-2).</summary>
public sealed class LibraryRow
{
    public string DocumentID { get; init; } = "";
    public string ErpNumber { get; init; } = "";
    public string? DevelopmentNumber { get; init; }
    public string TypeCode { get; init; } = "";
    public string? Description_SLO { get; init; }
    public string? Description_ENG { get; init; }
    public bool LockedForNewUse { get; init; }
    public string? OriginProjectNumber { get; init; }
    public string RevisionID { get; init; } = "";
    public int RevisionNumber { get; init; }
    public string StatusCode { get; init; } = "";
    public string? ReleasedAt { get; init; }
    public string? ReleasedBy { get; init; }
    public string? ApprovedBy { get; init; }
    public string? MfgApprovedBy { get; init; }
    public string? LibraryRootKey { get; init; }
    public string? LibraryRelativePath { get; init; }
    public string? Gabariti { get; init; }
    public string? Material { get; init; }
    public string? PostopekIzdelave { get; init; }
    public string? Supersedes { get; init; }
    public string? SupersededBy { get; init; }

    /// <summary>Veljaven kos – sme se vstaviti v nov sestav.</summary>
    public bool IsValid => !LockedForNewUse && StatusCode == "RELEASED";
}

public sealed class RevisionHistoryRow
{
    public int RevisionNumber { get; init; }
    public string StatusName { get; init; } = "";
    public string? ReleasedAt { get; init; }
    public string? ReleasedBy { get; init; }
    public string? ChangeDescription { get; init; }
}

/// <summary>Zapis o spremembi SP-nnnn (D35).</summary>
public sealed class ChangeRecordRow
{
    public string ChangeID { get; init; } = "";
    public string ChangeNumber { get; init; } = "";
    public string DevelopmentDocumentID { get; init; } = "";
    public string PreviousDocumentID { get; init; } = "";
    public string PreviousRevisionID { get; init; } = "";
    public string NewDocumentID { get; init; } = "";
    public string NewRevisionID { get; init; } = "";
    public string Kind { get; init; } = "";
    public string ProposedKind { get; init; } = "";
    public string ChangeClass { get; init; } = "";
    public string Reason { get; init; } = "";
    public string Description { get; init; } = "";
    public string AnswersJson { get; init; } = "";
    public string? OverrideJustification { get; init; }
    public string? StockDisposition { get; init; }
    public string? CustomerImpact { get; init; }
    public string? CustomerApprovalRef { get; init; }
    public string? Verification { get; init; }
    public string ApprovedBy { get; init; } = "";
    public string MfgApprovedBy { get; init; } = "";
    public string CreatedAt { get; init; } = "";
    public string CreatedBy { get; init; } = "";
}
