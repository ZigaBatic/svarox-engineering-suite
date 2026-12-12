using System.Data.Common;
using SEM.Core;
using SEM.Database;
using SEM.Domain.Projects;

namespace SEM.Projects;

/// <summary>
/// Dodeljevanje projektnih številk (D1, O-2). Številka se rezervira v transakciji klicatelja
/// in porabi samo, če se transakcija potrdi. Številke, ki že obstajajo v registru (npr. uvoženi projekti), preskoči.
/// </summary>
public sealed class ProjectNumberService(NumberingRules rules, ProjectCounterRepository? counters = null, TimeProvider? time = null)
{
    private const int MaxSkips = 10_000;
    private readonly ProjectCounterRepository _counters = counters ?? new ProjectCounterRepository();

    public NumberingRules Rules => rules;

    /// <summary>Predogled naslednje številke (ne rezervira – prava številka se določi ob ustvarjanju).</summary>
    public Result<ProjectNumber> PreviewNext(DbConnection connection, ProjectKind kind, string groupCode)
    {
        var group = CheckGroup(connection, groupCode, null);
        if (group.IsFailure) return Result.Failure<ProjectNumber>(group.Error!.Code, group.Error.Message);

        var seq = _counters.PeekNext(connection, groupCode, kind.Code());
        var number = rules.Format(kind, groupCode, seq);
        for (var i = 0; i < MaxSkips && _counters.ProjectNumberExists(connection, number.Value); i++)
            number = rules.Format(kind, groupCode, number.Sequence + 1);
        return Result.Success(number);
    }

    /// <summary>Rezervira naslednjo prosto številko v pisalni transakciji.</summary>
    public Result<ProjectNumber> Reserve(DbConnection connection, DbTransaction transaction, ProjectKind kind, string groupCode, string user)
    {
        var group = CheckGroup(connection, groupCode, transaction);
        if (group.IsFailure) return Result.Failure<ProjectNumber>(group.Error!.Code, group.Error.Message);

        var now = SqliteDatabaseProvider.UtcNow(time);
        for (var i = 0; i < MaxSkips; i++)
        {
            var number = rules.Format(kind, groupCode, _counters.Reserve(connection, transaction, groupCode, kind.Code(), user, now));
            if (!_counters.ProjectNumberExists(connection, number.Value, transaction))
                return Result.Success(number);
        }
        return Result.Failure<ProjectNumber>("PROJECT_COUNTER_EXHAUSTED", $"Ni proste številke v skupini {groupCode} ({kind.Code()}).");
    }

    /// <summary>
    /// Ročno podana številka (uvoz obstoječega projekta): preveri vzorec, skupino in unikatnost,
    /// nato dvigne števec, da nova številka ne bo nikoli enaka ali manjša.
    /// </summary>
    public Result<ProjectNumber> ClaimExisting(DbConnection connection, DbTransaction transaction, string text, string user)
    {
        var parsed = rules.Parse(text);
        if (parsed.IsFailure) return parsed;
        var number = parsed.Value;

        var group = CheckGroup(connection, number.GroupCode, transaction, requireActive: false);
        if (group.IsFailure) return Result.Failure<ProjectNumber>(group.Error!.Code, group.Error.Message);
        if (_counters.ProjectNumberExists(connection, number.Value, transaction))
            return Result.Failure<ProjectNumber>("PROJECT_NUMBER_EXISTS", $"Projekt {number} je že v registru.");

        _counters.EnsureNextAtLeast(connection, transaction, number.GroupCode, number.Kind.Code(), number.Sequence + 1, user,
            SqliteDatabaseProvider.UtcNow(time));
        return Result.Success(number);
    }

    private Result CheckGroup(DbConnection connection, string groupCode, DbTransaction? transaction, bool requireActive = true)
    {
        var group = _counters.FindGroup(connection, groupCode, transaction);
        if (group is null)
            return Result.Failure("PROJECT_GROUP_UNKNOWN", $"Projektna skupina {groupCode} ne obstaja.");
        if (requireActive && !group.Active)
            return Result.Failure("PROJECT_GROUP_INACTIVE", $"Projektna skupina {groupCode} ni aktivna.");
        return Result.Success();
    }
}
