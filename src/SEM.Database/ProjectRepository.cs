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

/// <summary>Projekt v registru (seznam in podrobnosti).</summary>
public sealed class ProjectListRow
{
    public string ProjectID { get; init; } = "";
    public string ProjectNumber { get; init; } = "";
    public string Title { get; init; } = "";
    public string GroupCode { get; init; } = "";
    public string GroupName { get; init; } = "";
    public string GroupFolder { get; init; } = "";
    public string TypeCode { get; init; } = "";
    public string TypeName { get; init; } = "";
    public string StatusCode { get; init; } = "";
    public string StatusName { get; init; } = "";
    public string? CustomerID { get; init; }
    public string? CustomerName { get; init; }
    public string? CustomerCountry { get; init; }
    public string? CustomerContact { get; init; }
    public string? RootKey { get; init; }
    public string? RelativePath { get; init; }
    public string? IpjRelativePath { get; init; }
    public string? TemplateCode { get; init; }
    public string? TemplateVersion { get; init; }
    public string CreatedAt { get; init; } = "";
    public string CreatedBy { get; init; } = "";
    public string? ModifiedAt { get; init; }
    public string? ModifiedBy { get; init; }
}

public sealed class ProjectStatusRow
{
    public string Code { get; init; } = "";
    public string Name_SLO { get; init; } = "";
    public bool IsClosed { get; init; }
}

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

    private const string ProjectSelect = """
        SELECT p.ProjectID, p.ProjectNumber, p.Title, g.GroupCode, g.Name_SLO AS GroupName, g.FolderName AS GroupFolder,
               t.Code AS TypeCode, t.Name_SLO AS TypeName, s.Code AS StatusCode, s.Name_SLO AS StatusName,
               c.CustomerID, c.Name AS CustomerName, c.Country AS CustomerCountry, c.Contact AS CustomerContact,
               p.RootKey, p.RelativePath, p.IpjRelativePath, pt.Code AS TemplateCode, v.Version AS TemplateVersion,
               p.CreatedAt, p.CreatedBy, p.ModifiedAt, p.ModifiedBy
        FROM Projects p
        JOIN ProjectGroups g ON g.GroupID = p.GroupID
        JOIN ProjectTypes t ON t.TypeID = p.TypeID
        JOIN ProjectStatuses s ON s.StatusID = p.StatusID
        LEFT JOIN Customers c ON c.CustomerID = p.CustomerID
        LEFT JOIN ProjectTemplateVersions v ON v.VersionID = p.ProjectTemplateVersionID
        LEFT JOIN ProjectTemplates pt ON pt.TemplateID = v.TemplateID
        """;

    public IReadOnlyList<ProjectListRow> Projects(DbConnection connection) =>
        connection.Query<ProjectListRow>(ProjectSelect + " ORDER BY p.ProjectNumber").ToList();

    public ProjectListRow? FindProject(DbConnection connection, string projectId, DbTransaction? transaction = null) =>
        connection.QuerySingleOrDefault<ProjectListRow>(ProjectSelect + " WHERE p.ProjectID = @projectId", new { projectId }, transaction);

    public IReadOnlyList<ProjectStatusRow> Statuses(DbConnection connection) =>
        connection.Query<ProjectStatusRow>("SELECT Code, Name_SLO, IsClosed FROM ProjectStatuses ORDER BY IsClosed, rowid").ToList();

    public void UpdateProjectDetails(DbConnection connection, DbTransaction transaction, string projectId, string title, string? customerId, string user, string now) =>
        ExpectOne(connection.Execute("""
            UPDATE Projects SET Title = @title, CustomerID = @customerId, ModifiedAt = @now, ModifiedBy = @user WHERE ProjectID = @projectId
            """, new { projectId, title, customerId, user, now }, transaction), projectId);

    public void UpdateProjectStatus(DbConnection connection, DbTransaction transaction, string projectId, string statusCode, string user, string now) =>
        ExpectOne(connection.Execute("""
            UPDATE Projects SET StatusID = (SELECT StatusID FROM ProjectStatuses WHERE Code = @statusCode), ModifiedAt = @now, ModifiedBy = @user
            WHERE ProjectID = @projectId AND EXISTS (SELECT 1 FROM ProjectStatuses WHERE Code = @statusCode)
            """, new { projectId, statusCode, user, now }, transaction), projectId);

    public void UpdateProjectLocation(DbConnection connection, DbTransaction transaction, string projectId, string? rootKey, string? relativePath,
        string? ipjRelativePath, string user, string now) =>
        ExpectOne(connection.Execute("""
            UPDATE Projects SET RootKey = @rootKey, RelativePath = @relativePath, IpjRelativePath = @ipjRelativePath, ModifiedAt = @now, ModifiedBy = @user
            WHERE ProjectID = @projectId
            """, new { projectId, rootKey, relativePath, ipjRelativePath, user, now }, transaction), projectId);

    public void UpdateCustomer(DbConnection connection, DbTransaction transaction, string customerId, string name, string? country, string? contact, string user, string now) =>
        ExpectOne(connection.Execute("""
            UPDATE Customers SET Name = @name, Country = @country, Contact = @contact, ModifiedAt = @now, ModifiedBy = @user WHERE CustomerID = @customerId
            """, new { customerId, name, country, contact, user, now }, transaction), customerId);

    private static void ExpectOne(int affected, string id)
    {
        if (affected != 1) throw new InvalidOperationException($"Zapis {id} ne obstaja ali vrednost ni veljavna (spremenjenih vrstic: {affected}).");
    }
}
