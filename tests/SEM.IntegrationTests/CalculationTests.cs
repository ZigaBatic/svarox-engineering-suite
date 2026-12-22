using Dapper;
using Microsoft.Data.Sqlite;
using SEM.Calculators;
using SEM.Calculators.Link;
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

/// <summary>Kalkulator linka v ogrodju (D39): register strelivnih členov, shranjevanje strukturiranih vhodov.</summary>
public class LinkCalculationStorageTests
{
    [Fact]
    public void Ammo_link_register_has_only_m9_and_validates_changes()
    {
        using var env = new ProjectCreationTests.Env();
        var svc = new AmmoLinkService(env.Db, new SqliteAuditTrail(env.Db, () => null));
        var m9 = Assert.Single(svc.List());
        Assert.Equal(("30", "M9", 23.585, 15.75, 2.5), (m9.GroupCode, m9.Code, m9.Pitch, m9.FanTipMax, m9.FanButtMax));
        Assert.Empty(svc.List("10"));

        Assert.Equal("INPUT_INVALID", svc.Save(new AmmoLinkRow { GroupCode = "10", Code = "T1", Name = "Testni člen", Pitch = 0, FanTipMax = 10, FanButtMax = 2 }, "test").Error!.Code);
        var added = svc.Save(new AmmoLinkRow { GroupCode = "10", Code = "T1", Name = "Testni člen", Pitch = 10, FanTipMax = 10, FanButtMax = 2 }, "test");
        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal("DUPLICATE", svc.Save(new AmmoLinkRow { GroupCode = "10", Code = "T1", Name = "x", Pitch = 1, FanTipMax = 1, FanButtMax = 1 }, "test").Error!.Code);
        var changed = added.Value!;
        changed.Pitch = 11;
        Assert.Equal(11, svc.Save(changed, "test").Value!.Pitch);
        Assert.Equal(2, env.Scalar<int>("SELECT COUNT(*) FROM AuditEvents WHERE Operation = 'AMMO_LINK_SAVE'"));
    }

    [Fact]
    public void Link_calculation_is_saved_for_development_projects_only()
    {
        using var env = new ProjectCreationTests.Env();
        var dev = env.Service().Create(new ProjectCreationRequest(ProjectKind.Development, "30", Title: "Link"), "test").Value!.ProjectId;
        var cus = env.Service().Create(new ProjectCreationRequest(ProjectKind.Customer, "30", NewCustomer: new NewCustomer("Stranka", "SI", "K")), "test").Value!.ProjectId;
        var svc = new CalculationService(env.Db, new SqliteAuditTrail(env.Db, () => null));
        Assert.Contains(svc.ForProjectType("DEV"), c => c.Code == LinkCalculatorInfo.CalculatorCode);
        Assert.DoesNotContain(svc.ForProjectType("CUS"), c => c.Code == LinkCalculatorInfo.CalculatorCode);

        var doc = new LinkInputDocument
        {
            Body = new LinkBody(120, 6, 25, 3.5, -65, 36, 18, 20),
            SlotLimiters = [new SlotLimiterDefinition("SL01", "Slot Limiter", 10, 4, 8, 0, 0.5, 2.8, -3.5, 0, 7, 0.5)],
            Instances = [new ContactInstance(true, "Telo", LinkInputDocument.BodyId, 0, YPlacement.Both, 0), new ContactInstance(true, "Limiter", "SL01", 0, YPlacement.Both, 0)],
            AmmoLink = "M9",
            M9 = new M9Reference(20, 14, 3),
        };
        var stored = LinkCalculatorInfo.ToStored(LinkCalculation.Run(doc.ToInput()));
        Assert.Equal("CALCULATOR_NOT_FOR_PROJECT", svc.SaveDocument(cus, LinkCalculatorInfo.CalculatorCode, doc.ToJson(), stored, null, "test").Error!.Code);
        var saved = svc.SaveDocument(dev, LinkCalculatorInfo.CalculatorCode, doc.ToJson(), stored, "prvi link", "test");
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal("R30_0001-IZ01", saved.Value!.CalculationNumber);

        var loaded = svc.Load(saved.Value.RecordID)!;
        Assert.Equal(120, loaded.Inputs["Body.HeightZ"]);
        Assert.Equal(10, loaded.Inputs["SlotLimiters[SL01].SlotX"]);
        Assert.Equal(0, loaded.Inputs["Instances[2 Limiter].RefZ"]);
        Assert.Contains(loaded.Results.Values, v => v.Key == "Z-.Angle");
        Assert.Contains(loaded.Results.Values, v => v.Key == "CAD.SL01_Slot_X" && v.Value == 10);
        Assert.Equal("M9", LinkInputDocument.Parse(loaded.Row.InputsJson!).AmmoLink);
        Assert.Equal(["R30_0001-IZ01"], svc.RecordsOf(LinkCalculatorInfo.CalculatorCode).Select(r => r.CalculationNumber));
        Assert.Empty(svc.RecordsOf("NEUTRAL_CANTILEVER"));
    }
}
