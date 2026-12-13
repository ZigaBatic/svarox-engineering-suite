using Dapper;
using Microsoft.Data.Sqlite;
using SEM.Calculators;
using SEM.Calculators.Modules;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;

namespace SEM.IntegrationTests;

/// <summary>Ogrodje kalkulatorjev (05a, D38): shranjevanje, številčenje IZnn, nespremenljivost, vrsta projekta, primerjava.</summary>
public class CalculationTests
{
    /// <summary>Kalkulator samo za razvojne projekte (preverjanje filtra).</summary>
    private sealed class DevOnly : ICalculator
    {
        public string Code => "TEST_DEV";
        public string Name => "Samo razvojni";
        public string Version => "1.0.0";
        public CalculatorProjectTypes ProjectTypes => CalculatorProjectTypes.Development;
        public string Description => "";
        public IReadOnlyList<CalculatorField> Fields { get; } = [new("A", "A", "mm", 1)];
        public CalculationResult Calculate(IReadOnlyDictionary<string, double> x) => new([new("B", "B", x["A"] * 2, "mm")], [], []);
    }

    private static (ProjectCreationTests.Env Env, CalculationService Service, string Dev, string Cus) Setup()
    {
        var env = new ProjectCreationTests.Env();
        var dev = env.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Izracun"), "test").Value!.ProjectId;
        var cus = env.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30", NewCustomer: new NewCustomer("Stranka", "SI", "K")), "test").Value!.ProjectId;
        var service = new CalculationService(env.Db, new SqliteAuditTrail(env.Db, () => null), [new CantileverCalculator(), new DevOnly()]);
        return (env, service, dev, cus);
    }

    [Fact]
    public void Saves_numbered_records_that_cannot_be_changed()
    {
        var (env, svc, dev, _) = Setup();
        using var _ = env;
        var calc = svc.Find("NEUTRAL_CANTILEVER")!;
        var a = svc.Save(dev, calc.Code, calc.Defaults(), "prvi", "test");
        Assert.True(a.IsSuccess, a.Error?.Message);
        Assert.Equal(("R30_0001-IZ01", "1.0.0", "prvi"), (a.Value!.CalculationNumber, a.Value.Version, a.Value.Note));

        var inputs = calc.Defaults();
        inputs["F"] = 150;
        var b = svc.Save(dev, calc.Code, inputs, null, "test").Value!;
        Assert.Equal("R30_0001-IZ02", b.CalculationNumber);
        Assert.Equal(["R30_0001-IZ01", "R30_0001-IZ02"], svc.Records(dev).Select(r => r.CalculationNumber));

        var loaded = svc.Load(b.RecordID)!;
        Assert.Equal(150, loaded.Inputs["F"]);
        Assert.Equal(15, loaded.Results.Values.Single(v => v.Key == "Stress").Value, 9);

        var diff = CalculationService.Compare(svc.Load(a.Value.RecordID)!, loaded, calc);
        Assert.Equal(["Sila na koncu", "Poves na koncu", "Upogibni moment v vpetju", "Upogibna napetost"],
            diff.Where(d => d.Differs).Select(d => d.Label));

        // Zapis se ne prepiše in ne izbriše (prožilca).
        Assert.Throws<SqliteException>(() => env.Scalar<int>("UPDATE CalculationRecords SET Note = 'x' WHERE RecordID = @id", new { id = b.RecordID }));
        Assert.Throws<SqliteException>(() => env.Scalar<int>("DELETE FROM CalculationRecords WHERE RecordID = @id", new { id = b.RecordID }));
        Assert.Equal(2, env.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'CALCULATION_SAVE'"));
        Assert.Equal(1, env.Scalar<int>("SELECT COUNT(*) FROM CalculatorVersions"));
    }

    [Fact]
    public void Calculator_is_limited_to_its_project_type_and_inputs_are_validated()
    {
        var (env, svc, dev, cus) = Setup();
        using var _ = env;
        Assert.Equal(["NEUTRAL_CANTILEVER"], svc.ForProjectType("CUS").Select(c => c.Code));
        Assert.Equal(["NEUTRAL_CANTILEVER", "TEST_DEV"], svc.ForProjectType("DEV").Select(c => c.Code));
        Assert.Equal("CALCULATOR_NOT_FOR_PROJECT", svc.Save(cus, "TEST_DEV", new Dictionary<string, double> { ["A"] = 1 }, null, "test").Error!.Code);
        Assert.True(svc.Save(dev, "TEST_DEV", new Dictionary<string, double> { ["A"] = 1 }, null, "test").IsSuccess);

        var bad = svc.Find("NEUTRAL_CANTILEVER")!.Defaults();
        bad["E"] = 0;
        Assert.Equal("INPUT_INVALID", svc.Save(cus, "NEUTRAL_CANTILEVER", bad, null, "test").Error!.Code);
        Assert.Empty(svc.Records(cus));
        Assert.Equal("30_0001-IZ01", svc.Save(cus, "NEUTRAL_CANTILEVER", svc.Find("NEUTRAL_CANTILEVER")!.Defaults(), null, "test").Value!.CalculationNumber);
    }
}
