using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using SEM.Calculators.Modules;
using SEM.Core;
using SEM.Database;
using SEM.Logging;

namespace SEM.Calculators;

/// <summary>Shranjen izračun (vrstica registra) – nikoli se ne spremeni (prožilca v bazi).</summary>
public sealed class CalculationRecordRow
{
    public string RecordID { get; init; } = "";
    public string ProjectID { get; init; } = "";
    public string ProjectNumber { get; init; } = "";
    public string CalculationNumber { get; init; } = "";
    public string CalculatorCode { get; init; } = "";
    public string CalculatorName { get; init; } = "";
    public string Version { get; init; } = "";
    public string? InputsJson { get; init; }
    public string? ResultsJson { get; init; }
    public string? Note { get; init; }
    public string? Sha256 { get; init; }
    public string CreatedAt { get; init; } = "";
    public string CreatedBy { get; init; } = "";
}

/// <summary>Rezultat, kot je shranjen v ResultsJson (vrednosti z enotami in preverjanja – berljivo tudi brez kalkulatorja).</summary>
public sealed record StoredResult(List<ResultValue> Values, List<ResultCheck> Checks);

public sealed record SavedCalculation(CalculationRecordRow Row, Dictionary<string, double> Inputs, StoredResult Results);

/// <summary>Vrstica primerjave dveh izračunov.</summary>
public sealed record ComparisonRow(string Kind, string Label, string Unit, double? A, double? B)
{
    public bool Differs => A is null || B is null || Math.Abs(A.Value - B.Value) > 1e-9 * Math.Max(1, Math.Max(Math.Abs(A.Value), Math.Abs(B.Value)));
}

/// <summary>
/// Izračuni po projektu (05a, D38): kalkulator izračuna, servis shrani nov zapis s številko <c>&lt;Projekt&gt;-IZnn</c>.
/// Zapisi se ne prepisujejo; ob nadgradnji kalkulatorja stari ostanejo z verzijo, s katero so nastali (SRS 20).
/// </summary>
public sealed class CalculationService(IDatabaseProvider database, IAuditTrail audit, IEnumerable<ICalculator>? calculators = null,
    ISemLogger? logger = null, TimeProvider? time = null)
{
    public const string Module = "Calculators";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly IReadOnlyList<ICalculator> _calculators = (calculators ?? Builtin()).ToList();
    private readonly ISemLogger _log = logger ?? NullLogger.Instance;

    /// <summary>Vgrajeni kalkulatorji. Novi računski moduli se dodajo sem.</summary>
    public static IReadOnlyList<ICalculator> Builtin() => [new CantileverCalculator()];

    public IReadOnlyList<ICalculator> Calculators => _calculators;

    public ICalculator? Find(string code) => _calculators.FirstOrDefault(c => c.Code == code);

    public IReadOnlyList<ICalculator> ForProjectType(string projectTypeCode) => _calculators.Where(c => c.AppliesTo(projectTypeCode)).ToList();

    public Result<CalculationRecordRow> Save(string projectId, string calculatorCode, IReadOnlyDictionary<string, double> inputs, string? note, string user)
    {
        var calc = Find(calculatorCode);
        if (calc is null) return Result.Failure<CalculationRecordRow>("CALCULATOR_UNKNOWN", $"Kalkulator {calculatorCode} ne obstaja.");
        var result = calc.Calculate(inputs);
        if (!result.IsValid) return Result.Failure<CalculationRecordRow>("INPUT_INVALID", string.Join(Environment.NewLine, result.Errors));

        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var project = c.QuerySingleOrDefault<(string ProjectID, string ProjectNumber, string TypeCode)>("""
            SELECT p.ProjectID, p.ProjectNumber, t.Code FROM Projects p JOIN ProjectTypes t ON t.TypeID = p.TypeID WHERE p.ProjectID = @projectId
            """, new { projectId }, tx);
        if (project.ProjectID is null) return Result.Failure<CalculationRecordRow>("PROJECT_UNKNOWN", "Projekt ni v registru.");
        if (!calc.AppliesTo(project.TypeCode))
            return Result.Failure<CalculationRecordRow>("CALCULATOR_NOT_FOR_PROJECT",
                $"Kalkulator »{calc.Name}« ni namenjen tej vrsti projekta ({project.TypeCode}).");

        var now = SqliteDatabaseProvider.UtcNow(time);
        var versionId = EnsureRegistered(c, tx, calc, user, now);
        var number = NextNumber(c, tx, project.ProjectID, project.ProjectNumber);
        var inputsJson = JsonSerializer.Serialize(calc.Fields.ToDictionary(f => f.Key, f => inputs[f.Key]), Json);
        var resultsJson = JsonSerializer.Serialize(new StoredResult([.. result.Values], [.. result.Checks]), Json);
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(calc.Code + "\n" + calc.Version + "\n" + inputsJson + "\n" + resultsJson)));
        var id = Guid.NewGuid().ToString();
        c.Execute("""
            INSERT INTO CalculationRecords (RecordID, ProjectID, CalculatorVersionID, InputsJson, ResultsJson, Sha256, CalculationNumber, Note, CreatedAt, CreatedBy)
            VALUES (@id, @projectId, @versionId, @inputsJson, @resultsJson, @sha, @number, @note, @now, @user)
            """, new { id, projectId, versionId, inputsJson, resultsJson, sha, number, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), now, user }, tx);
        tx.Commit();

        audit.Record(new AuditEvent(Module, "CALCULATION_SAVE", "OK")
        {
            EntityType = "Calculation", EntityId = id, ProjectId = projectId,
            Details = new { Number = number, calc.Code, calc.Version, AllPass = result.AllPass },
        });
        _log.Info(Module, "Save", $"{number}: {calc.Code} {calc.Version}");
        return Result.Success(Records(projectId).Single(r => r.RecordID == id));
    }

    public IReadOnlyList<CalculationRecordRow> Records(string projectId)
    {
        using var c = database.OpenConnection();
        return c.Query<CalculationRecordRow>(Select + " WHERE r.ProjectID = @projectId ORDER BY r.CreatedAt, r.CalculationNumber", new { projectId }).ToList();
    }

    public SavedCalculation? Load(string recordId)
    {
        using var c = database.OpenConnection();
        var row = c.QuerySingleOrDefault<CalculationRecordRow>(Select + " WHERE r.RecordID = @recordId", new { recordId });
        if (row is null) return null;
        var inputs = JsonSerializer.Deserialize<Dictionary<string, double>>(row.InputsJson ?? "{}") ?? [];
        var results = JsonSerializer.Deserialize<StoredResult>(row.ResultsJson ?? "{}") ?? new([], []);
        return new(row, inputs, results);
    }

    /// <summary>Primerjava dveh izračunov istega kalkulatorja: vhodi in rezultati (oznake in enote iz zapisa oz. kalkulatorja).</summary>
    public static IReadOnlyList<ComparisonRow> Compare(SavedCalculation a, SavedCalculation b, ICalculator? calc)
    {
        var rows = new List<ComparisonRow>();
        foreach (var key in a.Inputs.Keys.Union(b.Inputs.Keys))
        {
            var f = calc?.Fields.FirstOrDefault(x => x.Key == key);
            rows.Add(new("Vhod", f?.Label ?? key, f?.Unit ?? "", a.Inputs.TryGetValue(key, out var va) ? va : null, b.Inputs.TryGetValue(key, out var vb) ? vb : null));
        }
        foreach (var key in a.Results.Values.Select(v => v.Key).Union(b.Results.Values.Select(v => v.Key)))
        {
            var ra = a.Results.Values.FirstOrDefault(v => v.Key == key);
            var rb = b.Results.Values.FirstOrDefault(v => v.Key == key);
            rows.Add(new("Rezultat", (ra ?? rb)!.Label, (ra ?? rb)!.Unit, ra?.Value, rb?.Value));
        }
        return rows;
    }

    private const string Select = """
        SELECT r.RecordID, r.ProjectID, p.ProjectNumber, r.CalculationNumber, c.Code AS CalculatorCode, c.Name_SLO AS CalculatorName, v.Version,
               r.InputsJson, r.ResultsJson, r.Note, r.Sha256, r.CreatedAt, r.CreatedBy
        FROM CalculationRecords r
        JOIN CalculatorVersions v ON v.VersionID = r.CalculatorVersionID
        JOIN Calculators c ON c.CalculatorID = v.CalculatorID
        JOIN Projects p ON p.ProjectID = r.ProjectID
        """;

    /// <summary>Kalkulator in njegova verzija v registru (Calculators, CalculatorVersions) – ustvari se ob prvem izračunu.</summary>
    private static string EnsureRegistered(System.Data.Common.DbConnection c, System.Data.Common.DbTransaction tx, ICalculator calc, string user, string now)
    {
        var calculatorId = c.ExecuteScalar<string?>("SELECT CalculatorID FROM Calculators WHERE Code = @Code", new { calc.Code }, tx);
        if (calculatorId is null)
        {
            calculatorId = Guid.NewGuid().ToString();
            c.Execute("""
                INSERT INTO Calculators (CalculatorID, Code, Name_SLO, ProjectTypes, CreatedAt, CreatedBy)
                VALUES (@calculatorId, @Code, @Name, @types, @now, @user)
                """, new { calculatorId, calc.Code, calc.Name, types = calc.ProjectTypes.TypeCodes(), now, user }, tx);
        }
        var versionId = c.ExecuteScalar<string?>("SELECT VersionID FROM CalculatorVersions WHERE CalculatorID = @calculatorId AND Version = @Version",
            new { calculatorId, calc.Version }, tx);
        if (versionId is null)
        {
            versionId = Guid.NewGuid().ToString();
            c.Execute("""
                INSERT INTO CalculatorVersions (VersionID, CalculatorID, Version, ReleasedAt, CreatedAt, CreatedBy)
                VALUES (@versionId, @calculatorId, @Version, @now, @now, @user)
                """, new { versionId, calculatorId, calc.Version, now, user }, tx);
        }
        return versionId;
    }

    private static string NextNumber(System.Data.Common.DbConnection c, System.Data.Common.DbTransaction tx, string projectId, string projectNumber)
    {
        var prefix = projectNumber + "-IZ";
        var max = c.Query<string>("SELECT CalculationNumber FROM CalculationRecords WHERE ProjectID = @projectId AND CalculationNumber IS NOT NULL",
                new { projectId }, tx)
            .Select(n => n.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(n[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0)
            .DefaultIfEmpty(0).Max();
        return prefix + (max + 1).ToString("00", CultureInfo.InvariantCulture);
    }
}
