using System.Text.Json;
using Dapper;
using SEM.Core;
using SEM.Core.Paths;
using SEM.Logging;

namespace SEM.Database;

/// <summary>Audit Trail v tabeli AuditEvents (samo dodajanje – UPDATE/DELETE blokirata sprožilca v bazi).</summary>
public sealed class SqliteAuditTrail(IDatabaseProvider database, Func<string?> currentUserId, ISemLogger? logger = null,
    TimeProvider? time = null) : IAuditTrail
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public void Record(AuditEvent e)
    {
        try
        {
            using var conn = database.OpenConnection();
            conn.Execute("""
                INSERT INTO AuditEvents (EventID, OccurredAt, UserID, Module, Operation, EntityType, EntityID, ProjectID, DocumentID, Result, DetailsJson)
                VALUES (@EventID, @OccurredAt, @UserID, @Module, @Operation, @EntityType, @EntityID, @ProjectID, @DocumentID, @Result, @DetailsJson)
                """,
                new
                {
                    EventID = Guid.NewGuid().ToString(),
                    OccurredAt = SqliteDatabaseProvider.UtcNow(time),
                    UserID = currentUserId(),
                    e.Module,
                    e.Operation,
                    e.EntityType,
                    EntityID = e.EntityId,
                    ProjectID = e.ProjectId,
                    DocumentID = e.DocumentId,
                    e.Result,
                    DetailsJson = e.Details is null ? null : JsonSerializer.Serialize(e.Details, JsonOptions),
                });
        }
        catch (Exception ex)
        {
            // Audit ne sme tiho izginiti: zapis v tehnični log, napaka naprej.
            logger?.Error("Audit", e.Operation, $"Zapis v AuditEvents ni uspel ({e.Module}/{e.Operation}).", ex);
            throw;
        }
    }
}

public sealed record AuditRow(string OccurredAt, string? WindowsAccount, string Module, string Operation, string Result, string? DetailsJson);

/// <summary>Lokalni register uporabnikov (Windows račun – SRS 24).</summary>
public sealed class UserRegistry(IDatabaseProvider database, TimeProvider? time = null)
{
    /// <summary>Vrne UserID trenutnega uporabnika; ob prvem zagonu ga doda.</summary>
    public string EnsureUser(UserIdentity user)
    {
        using var conn = database.OpenConnection();
        var id = conn.ExecuteScalar<string?>("SELECT UserID FROM Users WHERE WindowsAccount = @Account", new { user.Account });
        if (id is not null) return id;

        id = Guid.NewGuid().ToString();
        conn.Execute("""
            INSERT INTO Users (UserID, WindowsAccount, DisplayName, Active, CreatedAt, CreatedBy)
            VALUES (@UserID, @Account, @DisplayName, 1, @Now, @Account)
            """, new { UserID = id, user.Account, user.DisplayName, Now = SqliteDatabaseProvider.UtcNow(time) });
        return id;
    }
}

/// <summary>Poizvedbe za diagnostiko in Relink.</summary>
public sealed class DatabaseQueries(IDatabaseProvider database)
{
    public IReadOnlyList<RegisteredFile> RegisteredFiles()
    {
        using var conn = database.OpenConnection();
        return conn.Query<RegisteredFile>("SELECT RootKey, RelativePath, Sha256 FROM DocumentFiles").ToList();
    }

    public IReadOnlyList<AuditRow> RecentAuditEvents(int count)
    {
        using var conn = database.OpenConnection();
        return conn.Query<AuditRow>("""
            SELECT a.OccurredAt, u.WindowsAccount, a.Module, a.Operation, a.Result, a.DetailsJson
            FROM AuditEvents a LEFT JOIN Users u ON u.UserID = a.UserID
            ORDER BY a.OccurredAt DESC LIMIT @count
            """, new { count }).ToList();
    }

    public IReadOnlyList<(string Code, string Name, string Folder)> ProjectGroups()
    {
        using var conn = database.OpenConnection();
        return conn.Query<(string, string, string)>("SELECT GroupCode, Name_SLO, FolderName FROM ProjectGroups ORDER BY GroupCode").ToList();
    }
}

/// <summary>Zagon baze ob startu: WAL, migracije, uporabnik.</summary>
public sealed class DatabaseInitializer(SqliteDatabaseProvider database, ISemLogger logger, TimeProvider? time = null)
{
    public string BackupDirectory => Path.Combine(Path.GetDirectoryName(database.DatabaseFile)!, "Backup");

    public (MigrationReport Report, string UserId) Initialize(UserIdentity user)
    {
        using var op = logger.BeginOperation("Database", "Initialize");
        var mode = database.EnableWal();
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            logger.Warning("Database", "Initialize", $"journal_mode je »{mode}« namesto WAL.");

        var report = new MigrationRunner(database, new EmbeddedMigrationSource(), BackupDirectory, logger, time).Migrate(AppInfo.Version);
        var userId = new UserRegistry(database, time).EnsureUser(user);
        op.Complete($"Baza {database.DatabaseFile}, shema v{report.VersionAfter:0000} (prej v{report.VersionBefore:0000}).");
        return (report, userId);
    }
}
