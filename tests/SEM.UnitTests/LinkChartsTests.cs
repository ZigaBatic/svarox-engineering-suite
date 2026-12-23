using SEM.Calculators.Link;
using Xunit;

namespace SEM.UnitTests;

/// <summary>Grafi kalkulatorja linka (D39, sprememba 23. 12. 2026) – nevtralni primer.</summary>
public class LinkChartsTests
{
    private static (LinkInput Input, LinkResult Result, IReadOnlyList<LinkChart> Charts) Run()
    {
        var input = LinkInputDocument.Example().ToInput();
        var result = LinkCalculation.Run(input);
        return (input, result, LinkCharts.Build(input, result));
    }

    [Fact]
    public void Vse_skupine_in_slot_za_vsako_aktivno_instanco()
    {
        var (input, _, charts) = Run();
        Assert.Equal(3, charts.Count(c => c.Group == LinkCharts.Geometry));
        Assert.Equal(3, charts.Count(c => c.Group == LinkCharts.Rotation));
        Assert.Equal(4, charts.Count(c => c.Group == LinkCharts.Repeated));
        Assert.Equal(4, charts.Count(c => c.Group == LinkCharts.Twist));
        var slotInstances = input.Instances.Count(i => i.Active && input.Definitions.Any(d => d.Id == i.DefinitionId && d is SlotLimiterDefinition));
        Assert.Equal(slotInstances, charts.Count(c => c.Group == LinkCharts.Slots));
    }

    [Fact]
    public void Limiter_je_pri_izvedljivi_smeri_znotraj_fizicnega_slota()
    {
        var (_, result, charts) = Run();
        Assert.Contains(result.Directions, d => d.Angle is not null);
        foreach (var chart in charts.Where(c => c.Group == LinkCharts.Slots))
        {
            var slot = chart.Series.Single(s => s.Name == "Fizični slot").Points;
            double maxX = slot.Max(p => p.X), maxY = slot.Max(p => p.Y);
            var limiters = chart.Series.Where(s => s.Name.StartsWith("Limiter")).ToList();
            Assert.NotEmpty(limiters);
            foreach (var l in limiters)
                foreach (var p in l.Points)
                {
                    Assert.True(Math.Abs(p.X) <= maxX + 1e-6, $"{chart.Title} {l.Name}: X {p.X} > {maxX}");
                    Assert.True(Math.Abs(p.Y) <= maxY + 1e-6, $"{chart.Title} {l.Name}: Z {p.Y} > {maxY}");
                }
        }
    }

    [Fact]
    public void Pivoti_lezijo_na_krogu_okoli_sredisca()
    {
        var (_, _, charts) = Run();
        var withCircle = charts.Where(c => c.Group is LinkCharts.Repeated or LinkCharts.Twist && c.Series.Any(s => s.Mark == ChartMark.Points)).ToList();
        Assert.NotEmpty(withCircle);
        foreach (var chart in withCircle)
        {
            var center = chart.Series.Single(s => s.Mark == ChartMark.Points).Points[0];
            var pivots = chart.Series.Single(s => s.Name.StartsWith("Pivoti")).Points;
            Assert.Equal(0, pivots[0].X, 9); // prvi člen v izhodišču
            Assert.Equal(0, pivots[0].Y, 9);
            var r0 = Math.Sqrt(center.X * center.X + center.Y * center.Y);
            foreach (var p in pivots)
                Assert.Equal(r0, Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y)), 6);
        }
    }

    [Fact]
    public void Zasukan_clen_B_je_v_pivotu_pri_kotu_smeri()
    {
        var (input, result, charts) = Run();
        var fan = charts.Single(c => c.Title.StartsWith("Okoli Y"));
        var d = result.Directions.Single(x => x.Direction.Code == "Y+");
        Assert.NotNull(d.Angle);
        var b = fan.Series.Single(s => s.Name.StartsWith($"Člen B {d.Direction.Label}")).Points;
        var a = d.Angle!.Value * Math.PI / 180;
        var p1 = input.Body.ProfileXZ()[0];
        Assert.Equal(d.PivotX!.Value + Math.Cos(a) * p1.X + Math.Sin(a) * p1.Z, b[0].X, 9);
        Assert.Equal((d.PivotZ ?? 0) - Math.Sin(a) * p1.X + Math.Cos(a) * p1.Z, b[0].Y, 9);
    }

    [Fact]
    public void Prerezi_XY_imajo_sirine_profilov()
    {
        var (input, _, charts) = Run();
        var b = input.Body;
        var sections = charts.Single(c => c.Title.StartsWith("Prerezi XY")).Series;
        Assert.Equal(4, sections.Count);
        var top = sections.Last().Points;
        Assert.Equal(b.TopWidthX, top.Max(p => p.X) - top.Min(p => p.X), 9);
        Assert.Equal(b.TopWidthY, top.Max(p => p.Y) - top.Min(p => p.Y), 9);
    }
}
