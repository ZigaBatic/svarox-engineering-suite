using Dapper;
using SEM.Core;
using SEM.Database;
using SEM.Logging;

namespace SEM.Calculators;

/// <summary>Strelivni člen (ammunition link) v registru po kalibrskih skupinah (D39, migracija 0008).</summary>
public sealed class AmmoLinkRow
{
    public string AmmoLinkID { get; set; } = "";
    public string GroupCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public double Pitch { get; set; }
    public double FanTipMax { get; set; }
    public double FanButtMax { get; set; }
    public string? Source { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
    public override string ToString() => $"{Code} – {Name}";
}

/// <summary>Register strelivnih členov: branje po skupini, dodajanje in urejanje (Audit AMMO_LINK_SAVE). Brisanja ni.</summary>
public sealed class AmmoLinkService(IDatabaseProvider database, IAuditTrail audit, TimeProvider? time = null)
{
    public IReadOnlyList<AmmoLinkRow> List(string? groupCode = null, bool includeInactive = false)
    {
        using var c = database.OpenConnection();
        return c.Query<AmmoLinkRow>("""
            SELECT a.AmmoLinkID, g.GroupCode, a.Code, a.Name, a.Pitch, a.FanTipMax, a.FanButtMax, a.Source, a.Note, a.IsActive
            FROM AmmoLinks a JOIN ProjectGroups g ON g.GroupID = a.GroupID
            WHERE (@groupCode IS NULL OR g.GroupCode = @groupCode) AND (@includeInactive = 1 OR a.IsActive = 1)
            ORDER BY g.GroupCode, a.Code
            """, new { groupCode, includeInactive = includeInactive ? 1 : 0 }).ToList();
    }

    public static List<string> Validate(AmmoLinkRow row)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(row.Code)) errors.Add("Koda je obvezna.");
        if (string.IsNullOrWhiteSpace(row.Name)) errors.Add("Naziv je obvezen.");
        if (!(row.Pitch > 0)) errors.Add("Korak mora biti večji od 0.");
        if (!(row.FanTipMax > 0 && row.FanTipMax < 180)) errors.Add("FAN TIP max mora biti med 0 in 180°.");
        if (!(row.FanButtMax > 0 && row.FanButtMax < 180)) errors.Add("FAN BUTT max mora biti med 0 in 180°.");
        return errors;
    }

    /// <summary>Nov člen (prazen AmmoLinkID) ali sprememba obstoječega. Stari izračuni imajo vrednosti kopirane in se ne spremenijo.</summary>
    public Result<AmmoLinkRow> Save(AmmoLinkRow row, string user)
    {
        var errors = Validate(row);
        if (errors.Count > 0) return Result.Failure<AmmoLinkRow>("INPUT_INVALID", string.Join(" ", errors));
        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var groupId = c.ExecuteScalar<string?>("SELECT GroupID FROM ProjectGroups WHERE GroupCode = @GroupCode", new { row.GroupCode }, tx);
        if (groupId is null) return Result.Failure<AmmoLinkRow>("GROUP_UNKNOWN", $"Skupina {row.GroupCode} ne obstaja.");
        var duplicate = c.ExecuteScalar<string?>("SELECT AmmoLinkID FROM AmmoLinks WHERE GroupID = @groupId AND Code = @Code AND AmmoLinkID <> @AmmoLinkID",
            new { groupId, Code = row.Code.Trim(), row.AmmoLinkID }, tx);
        if (duplicate is not null) return Result.Failure<AmmoLinkRow>("DUPLICATE", $"Člen {row.Code} v skupini {row.GroupCode} že obstaja.");
        var now = SqliteDatabaseProvider.UtcNow(time);
        bool isNew = string.IsNullOrEmpty(row.AmmoLinkID);
        var id = isNew ? Guid.NewGuid().ToString() : row.AmmoLinkID;
        var p = new
        {
            id, groupId, Code = row.Code.Trim(), Name = row.Name.Trim(), row.Pitch, row.FanTipMax, row.FanButtMax,
            Source = string.IsNullOrWhiteSpace(row.Source) ? null : row.Source.Trim(), Note = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim(),
            IsActive = row.IsActive ? 1 : 0, now, user,
        };
        var n = isNew
            ? c.Execute("""
                INSERT INTO AmmoLinks (AmmoLinkID, GroupID, Code, Name, Pitch, FanTipMax, FanButtMax, Source, Note, IsActive, CreatedAt, CreatedBy)
                VALUES (@id, @groupId, @Code, @Name, @Pitch, @FanTipMax, @FanButtMax, @Source, @Note, @IsActive, @now, @user)
                """, p, tx)
            : c.Execute("""
                UPDATE AmmoLinks SET GroupID = @groupId, Code = @Code, Name = @Name, Pitch = @Pitch, FanTipMax = @FanTipMax, FanButtMax = @FanButtMax,
                       Source = @Source, Note = @Note, IsActive = @IsActive, ModifiedAt = @now, ModifiedBy = @user
                WHERE AmmoLinkID = @id
                """, p, tx);
        if (n != 1) return Result.Failure<AmmoLinkRow>("NOT_FOUND", "Člen ne obstaja več.");
        tx.Commit();
        audit.Record(new AuditEvent(CalculationService.Module, "AMMO_LINK_SAVE", "OK")
        {
            EntityType = "AmmoLink", EntityId = id,
            Details = new { row.GroupCode, Code = p.Code, row.Pitch, row.FanTipMax, row.FanButtMax, New = isNew },
        });
        return Result.Success(List(row.GroupCode, includeInactive: true).Single(x => x.AmmoLinkID == id));
    }
}
