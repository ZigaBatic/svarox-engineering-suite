using System.Data.Common;
using SEM.Core;
using SEM.Database;
using SEM.Domain.Projects;

namespace SEM.Projects;

/// <summary>Preverjeni vnosi za nov ali uvožen projekt: skupina, naziv, stranka (obstoječa ali nova), zapis naziva v imenu mape (D25).</summary>
public sealed record ProjectInputs(ProjectGroupRow Group, string Title, CustomerRow? Customer, NewCustomer? NewCustomer, string FolderTitle);

/// <summary>Skupno preverjanje vnosov za čarovnik in uvoz (D25, D28).</summary>
public sealed class ProjectInputResolver(NumberingRules rules)
{
    private readonly ProjectRepository _projects = new();

    public Result<ProjectInputs> Resolve(DbConnection connection, DbTransaction? tx, ProjectKind kind, string? groupCode, string? titleIn,
        string? customerId, NewCustomer? newCustomerIn, string? folderTitleIn, bool requireActiveGroup = true)
    {
        var group = new ProjectCounterRepository().FindGroup(connection, groupCode ?? "", tx);
        if (group is null) return Result.Failure<ProjectInputs>("PROJECT_GROUP_UNKNOWN", "Projektna skupina ni izbrana.");
        if (requireActiveGroup && !group.Active) return Result.Failure<ProjectInputs>("PROJECT_GROUP_INACTIVE", $"Projektna skupina {group.GroupCode} ni aktivna.");

        string title;
        CustomerRow? customer = null;
        NewCustomer? newCustomer = null;
        if (kind == ProjectKind.Customer)
        {
            if (customerId is not null && newCustomerIn is not null)
                return Result.Failure<ProjectInputs>("CUSTOMER_AMBIGUOUS", "Izberi obstoječo stranko ali vnesi novo, ne obojega.");
            if (newCustomerIn is not null)
            {
                var name = newCustomerIn.Name?.Trim();
                if (string.IsNullOrEmpty(name)) return Result.Failure<ProjectInputs>("CUSTOMER_NAME_EMPTY", "Naziv nove stranke ni vnesen.");
                var existing = _projects.FindCustomerByName(connection, name, tx);
                if (existing is not null)
                    return Result.Failure<ProjectInputs>("CUSTOMER_EXISTS", $"Stranka »{existing.Name}« je že v registru – izberi jo s seznama.");
                newCustomer = new NewCustomer(name, Blank(newCustomerIn.Country), Blank(newCustomerIn.Contact));
                title = name;
            }
            else if (customerId is not null)
            {
                customer = _projects.FindCustomer(connection, customerId, tx);
                if (customer is null) return Result.Failure<ProjectInputs>("CUSTOMER_UNKNOWN", "Izbrana stranka ne obstaja v registru.");
                title = customer.Name;
            }
            else return Result.Failure<ProjectInputs>("CUSTOMER_MISSING", "Stranka ni izbrana.");
        }
        else
        {
            title = titleIn?.Trim() ?? "";
            if (title.Length == 0) return Result.Failure<ProjectInputs>("PROJECT_TITLE_EMPTY", "Naziv projekta ni vnesen.");
        }

        string folderTitle;
        var manual = folderTitleIn?.Trim();
        if (!string.IsNullOrEmpty(manual))
        {
            if (!FolderNameSanitizer.IsValid(manual, rules.FolderTitleMaxLength))
                return Result.Failure<ProjectInputs>("FOLDER_TITLE_INVALID",
                    $"Ime mape »{manual}« ni veljavno: dovoljeni so A–Z, a–z, 0–9 in _ (brez _ na začetku/koncu in brez __), največ {rules.FolderTitleMaxLength} znakov.");
            folderTitle = manual;
        }
        else
        {
            var sanitized = FolderNameSanitizer.Sanitize(title, rules.FolderTitleMaxLength);
            if (sanitized.IsFailure) return Result.Failure<ProjectInputs>(sanitized.Error!.Code, sanitized.Error.Message);
            folderTitle = sanitized.Value!;
        }
        return Result.Success(new ProjectInputs(group, title, customer, newCustomer, folderTitle));
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
