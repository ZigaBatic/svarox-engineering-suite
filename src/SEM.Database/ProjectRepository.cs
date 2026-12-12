using System.Data.Common;
using Dapper;

namespace SEM.Database;

/// <summary>Stranka iz registra strank (D28).</summary>
public sealed class CustomerRow
{
    public string CustomerID { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Country { get; init; }
    public string? Contact { get; init; }
}

/// <summary>Nov zapis v registru projektov.</summary>
public sealed record NewProjectRow(
    string ProjectID,
    string ProjectNumber,
    string GroupCode,
    string TypeCode,
    string Title,
    string? CustomerID,
    string? ProjectTemplateVersionID,
    string? RootKey,
    string? RelativePath,
    string? IpjRelativePath);

/// <summary>Register projektov in strank (Projects, Customers). Pisanje v transakciji klicatelja.</summary>
public sealed class ProjectRepository
{
    public const string ActiveStatusCode = "ACTIVE";

    public IReadOnlyList<ProjectGroupRow> Groups(DbConnection connection, bool activeOnly = true) =>
        connection.Query<ProjectGroupRow>("""
            SELECT GroupID, GroupCode, Name_SLO, Name_ENG, FolderName, Active FROM ProjectGroups
            WHERE @activeOnly = 0 OR Active = 1 ORDER BY GroupCode
            """, new { activeOnly }).ToList();

    public IReadOnlyList<CustomerRow> Customers(DbConnection connection) =>
        connection.Query<CustomerRow>("SELECT CustomerID, Name, Country, Contact FROM Customers ORDER BY Name COLLATE NOCASE").ToList();

    public CustomerRow? FindCustomer(DbConnection connection, string customerId, DbTransaction? transaction = null) =>
        connection.QuerySingleOrDefault<CustomerRow>(
            "SELECT CustomerID, Name, Country, Contact FROM Customers WHERE CustomerID = @customerId", new { customerId }, transaction);

    /// <summary>Stranka z enakim nazivom (brez razlike velikih/malih črk, tudi šumnikov – SQLite NOCASE pozna samo ASCII).</summary>
    public CustomerRow? FindCustomerByName(DbConnection connection, string name, DbTransaction? transaction = null) =>
        connection.Query<CustomerRow>("SELECT CustomerID, Name, Country, Contact FROM Customers", transaction: transaction)
            .FirstOrDefault(c => string.Equals(c.Name.Trim(), name.Trim(), StringComparison.InvariantCultureIgnoreCase));

    public string InsertCustomer(DbConnection connection, DbTransaction transaction, string name, string? country, string? contact, string user, string now)
    {
        var id = Guid.NewGuid().ToString();
        connection.Execute("""
            INSERT INTO Customers (CustomerID, Name, Country, Contact, CreatedAt, CreatedBy)
            VALUES (@id, @name, @country, @contact, @now, @user)
            """, new { id, name, country, contact, now, user }, transaction);
        return id;
    }

    public void InsertProject(DbConnection connection, DbTransaction transaction, NewProjectRow p, string user, string now)
    {
        var inserted = connection.Execute("""
            INSERT INTO Projects (ProjectID, ProjectNumber, GroupID, TypeID, StatusID, Title, CustomerID, ProjectTemplateVersionID,
                                  RootKey, RelativePath, IpjRelativePath, CreatedAt, CreatedBy)
            SELECT @ProjectID, @ProjectNumber, g.GroupID, t.TypeID, s.StatusID, @Title, @CustomerID, @ProjectTemplateVersionID,
                   @RootKey, @RelativePath, @IpjRelativePath, @now, @user
            FROM ProjectGroups g, ProjectTypes t, ProjectStatuses s
            WHERE g.GroupCode = @GroupCode AND t.Code = @TypeCode AND s.Code = @status
            """,
            new
            {
                p.ProjectID, p.ProjectNumber, p.Title, p.CustomerID, p.ProjectTemplateVersionID, p.RootKey, p.RelativePath,
                p.IpjRelativePath, p.GroupCode, p.TypeCode, status = ActiveStatusCode, now, user,
            }, transaction);
        if (inserted != 1)
            throw new InvalidOperationException($"Projekta {p.ProjectNumber} ni bilo mogoče vpisati (skupina {p.GroupCode} ali vrsta {p.TypeCode} ne obstaja).");
    }

    /// <summary>Ali je ista mapa že registrirana pod drugim projektom.</summary>
    public string? ProjectAtLocation(DbConnection connection, string rootKey, string relativePath, DbTransaction? transaction = null) =>
        connection.ExecuteScalar<string?>(
            "SELECT ProjectNumber FROM Projects WHERE RootKey = @rootKey AND RelativePath = @relativePath COLLATE NOCASE",
            new { rootKey, relativePath }, transaction);
}
