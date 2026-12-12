using System.Data.Common;
using Dapper;

namespace SEM.Database;

public sealed record ProjectTemplateVersionRow(string VersionID, string TemplateID, string Code, string Version, string? Checksum, string? ReleasedAt);

/// <summary>Register projektnih predlog in njihovih verzij (SRS 13: predloga ima evidentirano verzijo).</summary>
public sealed class ProjectTemplateRepository
{
    public ProjectTemplateVersionRow? FindVersion(DbConnection connection, string code, string version, DbTransaction? transaction = null) =>
        connection.QuerySingleOrDefault<ProjectTemplateVersionRow>("""
            SELECT v.VersionID, v.TemplateID, t.Code, v.Version, v.Checksum, v.ReleasedAt
            FROM ProjectTemplateVersions v JOIN ProjectTemplates t ON t.TemplateID = v.TemplateID
            WHERE t.Code = @code AND v.Version = @version
            """, new { code, version }, transaction);

    public IReadOnlyList<ProjectTemplateVersionRow> Versions(DbConnection connection, string code) =>
        connection.Query<ProjectTemplateVersionRow>("""
            SELECT v.VersionID, v.TemplateID, t.Code, v.Version, v.Checksum, v.ReleasedAt
            FROM ProjectTemplateVersions v JOIN ProjectTemplates t ON t.TemplateID = v.TemplateID
            WHERE t.Code = @code ORDER BY v.CreatedAt
            """, new { code }).ToList();

    /// <summary>Doda predlogo (če je nova) in verzijo. Klicatelj prej preveri, da verzija še ne obstaja.</summary>
    public string InsertVersion(DbConnection connection, DbTransaction transaction, string code, string name, string version,
        string rootKey, string relativePath, string checksum, string user, string now)
    {
        var templateId = connection.ExecuteScalar<string?>("SELECT TemplateID FROM ProjectTemplates WHERE Code = @code", new { code }, transaction);
        if (templateId is null)
        {
            templateId = Guid.NewGuid().ToString();
            connection.Execute("""
                INSERT INTO ProjectTemplates (TemplateID, Code, Name, CreatedAt, CreatedBy)
                VALUES (@templateId, @code, @name, @now, @user)
                """, new { templateId, code, name, now, user }, transaction);
        }
        var versionId = Guid.NewGuid().ToString();
        connection.Execute("""
            INSERT INTO ProjectTemplateVersions (VersionID, TemplateID, Version, RootKey, RelativePath, Checksum, ReleasedAt, CreatedAt, CreatedBy)
            VALUES (@versionId, @templateId, @version, @rootKey, @relativePath, @checksum, @now, @now, @user)
            """, new { versionId, templateId, version, rootKey, relativePath, checksum, now, user }, transaction);
        return versionId;
    }
}
