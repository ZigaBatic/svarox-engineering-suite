using System.Data.Common;
using Dapper;

namespace SEM.Database;

/// <summary>Projektna skupina iz šifranta (D2, D23).</summary>
public sealed class ProjectGroupRow
{
    public string GroupID { get; init; } = "";
    public string GroupCode { get; init; } = "";
    public string Name_SLO { get; init; } = "";
    public string? Name_ENG { get; init; }
    public string FolderName { get; init; } = "";
    public bool Active { get; init; }
}

/// <summary>
/// Števec projektnih številk po skupini in vrsti (ProjectCounters, O-2: SequenceScope = GroupAndType).
/// Vse metode delajo v transakciji klicatelja: številka se porabi samo, če se transakcija potrdi
/// (npr. skupaj z zapisom projekta v register – ARCHITECTURE §5).
/// </summary>
public sealed class ProjectCounterRepository
{
    /// <summary>Naslednja vrednost brez rezervacije (za predogled v wizardu).</summary>
    public int PeekNext(DbConnection connection, string groupCode, string typeCode, DbTransaction? transaction = null)
    {
        var (groupId, typeId) = ResolveIds(connection, groupCode, typeCode, transaction);
        return connection.ExecuteScalar<int?>(
            "SELECT NextValue FROM ProjectCounters WHERE GroupID = @groupId AND TypeID = @typeId",
            new { groupId, typeId }, transaction) ?? 1;
    }

    /// <summary>
    /// Rezervira naslednjo vrednost (vrne jo in števec poveča za 1).
    /// Transakcija mora biti pisalna (Microsoft.Data.Sqlite: BeginTransaction() = BEGIN IMMEDIATE), da sočasni zapisi čakajo.
    /// </summary>
    public int Reserve(DbConnection connection, DbTransaction transaction, string groupCode, string typeCode, string user, string now)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var (groupId, typeId) = ResolveIds(connection, groupCode, typeCode, transaction);
        EnsureRow(connection, transaction, groupId, typeId, user, now);
        return connection.ExecuteScalar<int>("""
            UPDATE ProjectCounters SET NextValue = NextValue + 1, ModifiedAt = @now, ModifiedBy = @user
            WHERE GroupID = @groupId AND TypeID = @typeId
            RETURNING NextValue - 1
            """, new { groupId, typeId, user, now }, transaction);
    }

    /// <summary>Dvigne števec, da bo naslednja vrednost vsaj <paramref name="nextValue"/> (npr. po uvozu obstoječega projekta). Nikoli ne zniža.</summary>
    public void EnsureNextAtLeast(DbConnection connection, DbTransaction transaction, string groupCode, string typeCode, int nextValue, string user, string now)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var (groupId, typeId) = ResolveIds(connection, groupCode, typeCode, transaction);
        EnsureRow(connection, transaction, groupId, typeId, user, now);
        connection.Execute("""
            UPDATE ProjectCounters SET NextValue = @nextValue, ModifiedAt = @now, ModifiedBy = @user
            WHERE GroupID = @groupId AND TypeID = @typeId AND NextValue < @nextValue
            """, new { groupId, typeId, nextValue, user, now }, transaction);
    }

    public bool ProjectNumberExists(DbConnection connection, string projectNumber, DbTransaction? transaction = null) =>
        connection.ExecuteScalar<int>("SELECT COUNT(*) FROM Projects WHERE ProjectNumber = @projectNumber COLLATE NOCASE",
            new { projectNumber }, transaction) > 0;

    public ProjectGroupRow? FindGroup(DbConnection connection, string groupCode, DbTransaction? transaction = null) =>
        connection.QuerySingleOrDefault<ProjectGroupRow>(
            "SELECT GroupID, GroupCode, Name_SLO, Name_ENG, FolderName, Active FROM ProjectGroups WHERE GroupCode = @groupCode",
            new { groupCode }, transaction);

    private static void EnsureRow(DbConnection connection, DbTransaction transaction, string groupId, string typeId, string user, string now) =>
        connection.Execute("""
            INSERT INTO ProjectCounters (GroupID, TypeID, NextValue, ModifiedAt, ModifiedBy)
            VALUES (@groupId, @typeId, 1, @now, @user)
            ON CONFLICT (GroupID, TypeID) DO NOTHING
            """, new { groupId, typeId, user, now }, transaction);

    private static (string GroupId, string TypeId) ResolveIds(DbConnection connection, string groupCode, string typeCode, DbTransaction? transaction)
    {
        var groupId = connection.ExecuteScalar<string?>("SELECT GroupID FROM ProjectGroups WHERE GroupCode = @groupCode", new { groupCode }, transaction)
                      ?? throw new InvalidOperationException($"Projektna skupina {groupCode} ne obstaja v šifrantu.");
        var typeId = connection.ExecuteScalar<string?>("SELECT TypeID FROM ProjectTypes WHERE Code = @typeCode", new { typeCode }, transaction)
                     ?? throw new InvalidOperationException($"Vrsta projekta {typeCode} ne obstaja v šifrantu.");
        return (groupId, typeId);
    }
}
