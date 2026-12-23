using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SEM.Calculators;
using SEM.Calculators.Link;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Logging;
using SEM.Projects;

namespace SEM.App.ViewModels;

/// <summary>Pretvorba števil v obrazcih: sprejme vejico ali piko, prikaz v trenutni kulturi.</summary>
internal static class Num
{
    public static string Text(double v) => v.ToString("0.##########", CultureInfo.CurrentCulture);
    public static string Text(double? v, string format = "0.###") => v is { } x ? x.ToString(format, CultureInfo.CurrentCulture) : "–";

    public static bool TryParse(string? text, out double value) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}

/// <summary>Številsko polje z oznako (telo, nastavitve).</summary>
public sealed class NumberField(string key, string label, string unit, double value) : ObservableObject
{
    private string _text = Num.Text(value);
    public string Key { get; } = key;
    public string Label { get; } = label;
    public string Unit { get; } = unit;
    public string Text { get => _text; set => SetProperty(ref _text, value); }
}

/// <summary>Vrstica tabele (definicija ali instanca): številske celice kot besedilo, pretvorba v <see cref="Read"/>.</summary>
public abstract class GridRow : ObservableObject
{
    protected double Value(string text, string what, List<string> errors)
    {
        if (Num.TryParse(text, out var v)) return v;
        errors.Add($"{what}: »{text}« ni število.");
        return 0;
    }
}

public sealed class SlotLimiterRow : GridRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Slot Limiter";
    public string SlotX { get; set; } = "";
    public string SlotZ { get; set; } = "";
    public string SlotOffsetX { get; set; } = "";
    public string SlotOffsetZ { get; set; } = "0";
    public string LimiterX { get; set; } = "";
    public string LimiterZ { get; set; } = "";
    public string LimiterOffsetX { get; set; } = "";
    public string LimiterOffsetZ { get; set; } = "0";
    public string DY { get; set; } = "";
    public string Thickness { get; set; } = "";

    public static SlotLimiterRow From(SlotLimiterDefinition d) => new()
    {
        Id = d.Id, Name = d.Name, SlotX = Num.Text(d.SlotX), SlotZ = Num.Text(d.SlotZ), SlotOffsetX = Num.Text(d.SlotOffsetX), SlotOffsetZ = Num.Text(d.SlotOffsetZ),
        LimiterX = Num.Text(d.LimiterX), LimiterZ = Num.Text(d.LimiterZ), LimiterOffsetX = Num.Text(d.LimiterOffsetX), LimiterOffsetZ = Num.Text(d.LimiterOffsetZ),
        DY = Num.Text(d.DY), Thickness = Num.Text(d.Thickness),
    };

    public SlotLimiterDefinition Read(List<string> e) => new(Id.Trim(), Name.Trim(),
        Value(SlotX, Id + " Slot X", e), Value(SlotZ, Id + " Slot Z", e), Value(SlotOffsetX, Id + " Odmik slota X", e), Value(SlotOffsetZ, Id + " Odmik slota Z", e),
        Value(LimiterX, Id + " Limiter X", e), Value(LimiterZ, Id + " Limiter Z", e), Value(LimiterOffsetX, Id + " Odmik limiterja X", e),
        Value(LimiterOffsetZ, Id + " Odmik limiterja Z", e), Value(DY, Id + " dY", e), Value(Thickness, Id + " Debelina", e));
}

public sealed class VSlotRow : GridRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "V-Slot";
    public string OuterX { get; set; } = "";
    public string OuterZ { get; set; } = "";
    public string InnerDistance { get; set; } = "";
    public string InnerX { get; set; } = "";
    public string InnerZ { get; set; } = "";
    public string Clearance { get; set; } = "0";
    public string DY { get; set; } = "";
    public string Thickness { get; set; } = "";

    public static VSlotRow From(VSlotDefinition d) => new()
    {
        Id = d.Id, Name = d.Name, OuterX = Num.Text(d.OuterX), OuterZ = Num.Text(d.OuterZ), InnerDistance = Num.Text(d.InnerDistance),
        InnerX = Num.Text(d.InnerX), InnerZ = Num.Text(d.InnerZ), Clearance = Num.Text(d.Clearance), DY = Num.Text(d.DY), Thickness = Num.Text(d.Thickness),
    };

    public VSlotDefinition Read(List<string> e) => new(Id.Trim(), Name.Trim(),
        Value(OuterX, Id + " Zunanja X", e), Value(OuterZ, Id + " Zunanja Z", e), Value(InnerDistance, Id + " Notranja razdalja", e),
        Value(InnerX, Id + " Notranja X", e), Value(InnerZ, Id + " Notranja Z", e), Value(Clearance, Id + " Zračnost", e),
        Value(DY, Id + " dY", e), Value(Thickness, Id + " Debelina", e));
}

public sealed class InstanceRow : GridRow
{
    public static IReadOnlyList<string> Placements { get; } = ["Both", "+Y", "-Y"];
    public bool Active { get; set; } = true;
    public string Name { get; set; } = "";
    public string DefinitionId { get; set; } = "";
    public string RefX { get; set; } = "0";
    public string Placement { get; set; } = "Both";
    public string RefZ { get; set; } = "0";

    public static InstanceRow From(ContactInstance i) => new()
    {
        Active = i.Active, Name = i.Name, DefinitionId = i.DefinitionId, RefX = Num.Text(i.RefX), RefZ = Num.Text(i.RefZ),
        Placement = i.Placement switch { YPlacement.PlusY => "+Y", YPlacement.MinusY => "-Y", _ => "Both" },
    };

    public ContactInstance Read(List<string> e) => new(Active, Name.Trim(), DefinitionId.Trim(),
        Value(RefX, Name + " Ref X", e), Placement switch { "+Y" => YPlacement.PlusY, "-Y" => YPlacement.MinusY, _ => YPlacement.Both },
        Value(RefZ, Name + " Ref Z", e));
}

public sealed record LinkDirectionItem(string Direction, string Angle, string Radius, string PivotX, string PivotZ, string Center,
    string Links, string Limiter, string Neutral, string Motion);
public sealed record LinkM9Item(string Label, string Tip, string Butt);

/// <summary>
/// Kalkulator linka (05b, D39): vhodi (telo, definicije, instance, nastavitve, strelivni člen), izračun z jedrom
/// <see cref="LinkCalculation"/> (enako Excelu V8.38), shranjevanje kot <c>IZnn</c>, uvoz iz Excela, register strelivnih členov.
/// </summary>
/// <summary>Skupina grafov kalkulatorja linka (D39).</summary>
public sealed record LinkChartGroup(string Name, IReadOnlyList<LinkChart> Charts);

public sealed class LinkEditorViewModel : ObservableObject
{
    private readonly AppServices _s;
    private readonly ProjectListRow _project;
    private readonly Action<string> _saved;
    private AmmoLinkRow? _ammoLink;
    private string _strategy = "Največji izvedljivi X";
    private string _note = "";
    private string _message = "";
    private string _description = "";

    public static IReadOnlyList<string> Strategies { get; } = ["Največji izvedljivi X", "Nominalni X (omejen)"];

    public LinkEditorViewModel(AppServices services, ProjectListRow project, Action<string> saved)
    {
        _s = services;
        _project = project;
        _saved = saved;
        ImportCommand = new RelayCommand(Import);
        CalculateCommand = new RelayCommand(() => Calculate());
        SaveCommand = new RelayCommand(Save);
        AddAmmoLinkCommand = new RelayCommand(() => AmmoRegister.Add(new AmmoLinkRow { GroupCode = _project.GroupCode, IsActive = true }));
        SaveAmmoLinksCommand = new RelayCommand(SaveAmmoLinks);
        LoadAmmoLinks();
        Load(Empty());
    }

    public string GroupLabel => $"{_project.GroupCode} – {_project.GroupName}";

    public ObservableCollection<NumberField> BodyFields { get; } = [];
    public ObservableCollection<NumberField> SettingsFields { get; } = [];
    public ObservableCollection<SlotLimiterRow> SlotLimiters { get; } = [];
    public ObservableCollection<VSlotRow> VSlots { get; } = [];
    public ObservableCollection<InstanceRow> Instances { get; } = [];
    public ObservableCollection<AmmoLinkRow> AmmoLinks { get; } = [];
    public ObservableCollection<AmmoLinkRow> AmmoRegister { get; } = [];

    public ObservableCollection<LinkDirectionItem> Directions { get; } = [];
    public ObservableCollection<LinkM9Item> M9Rows { get; } = [];
    public ObservableCollection<ILogicExportRow> ExportRows { get; } = [];
    public ObservableCollection<GeometryParameter> GeometryRows { get; } = [];
    public ObservableCollection<LinkChartGroup> ChartGroups { get; } = [];

    public IRelayCommand ImportCommand { get; }
    public IRelayCommand CalculateCommand { get; }
    public IRelayCommand SaveCommand { get; }
    public IRelayCommand AddAmmoLinkCommand { get; }
    public IRelayCommand SaveAmmoLinksCommand { get; }

    public AmmoLinkRow? AmmoLink { get => _ammoLink; set { if (SetProperty(ref _ammoLink, value)) OnPropertyChanged(nameof(AmmoLinkInfo)); } }
    public string AmmoLinkInfo => AmmoLink is { } a
        ? $"korak {Num.Text(a.Pitch)} mm, FAN TIP max {Num.Text(a.FanTipMax)}°, FAN BUTT max {Num.Text(a.FanButtMax)}°" + (a.Source is null ? "" : $"  (vir: {a.Source})")
        : AmmoLinks.Count == 0 ? $"Za skupino {_project.GroupCode} ni strelivnega člena v registru – dodaj ga spodaj (primerjava FAN se ne izvede)." : "Izberi strelivni člen.";
    public string Strategy { get => _strategy; set => SetProperty(ref _strategy, value); }
    public string Note { get => _note; set => SetProperty(ref _note, value); }
    public string Message { get => _message; private set => SetProperty(ref _message, value); }
    public string Description { get => _description; private set => SetProperty(ref _description, value); }

    private static LinkInputDocument Empty() => new()
    {
        Description = "Nov izračun",
        Instances = [new ContactInstance(true, "Body-Body", LinkInputDocument.BodyId, 0, YPlacement.Both, 0)],
    };

    /// <summary>Vhodi v obrazec (iz shranjenega izračuna ali uvoza).</summary>
    public void Load(LinkInputDocument d)
    {
        var b = d.Body;
        BodyFields.Clear();
        foreach (var f in new NumberField[]
        {
            new("HeightZ", "Višina telesa Z (B3)", "mm", b.HeightZ), new("WidthX", "Širina telesa X (B4)", "mm", b.WidthX),
            new("TopTaperHeightXZ", "Višina zožitve XZ (B5)", "mm", b.TopTaperHeightXZ), new("TopWidthX", "Širina vrha X (B6)", "mm", b.TopWidthX),
            new("BottomZ", "Spodnji rob Z (B7)", "mm", b.BottomZ), new("WidthY", "Širina telesa Y (E3)", "mm", b.WidthY),
            new("TopWidthY", "Širina vrha Y (E5)", "mm", b.TopWidthY), new("TaperYZStart", "Začetek zožitve YZ (E6)", "mm", b.TaperYZStart),
            new("BodyClearance", "Zračnost Body-Body", "mm", d.BodyClearance),
        }) BodyFields.Add(f);
        var st = d.Settings;
        SettingsFields.Clear();
        foreach (var f in new NumberField[]
        {
            new("XyMin", "Iskanje X/Y min", "°", st.XySearchMin), new("XyMax", "Iskanje X/Y max", "°", st.XySearchMax),
            new("ZMin", "Iskanje Z min", "°", st.ZSearchMin), new("ZMax", "Iskanje Z max", "°", st.ZSearchMax),
            new("Segments", "Segmenti grobega iskanja", "", st.CoarseSegments), new("NominalX", "Nominalni X vrtišča", "mm", st.NominalPivotX),
            new("PitchX", "Pitch linija X (KS linka)", "mm", d.M9.PitchLineX), new("PitchZ", "Pitch linija Z (KS linka)", "mm", d.M9.PitchLineZ),
            new("Target", "Ciljni kot zavoja (iLogic)", "°", d.TargetAngle),
        }) SettingsFields.Add(f);
        Strategy = st.Strategy == PivotStrategy.MaximumFeasibleExtension ? Strategies[0] : Strategies[1];
        SlotLimiters.Clear();
        foreach (var x in d.SlotLimiters) SlotLimiters.Add(SlotLimiterRow.From(x));
        VSlots.Clear();
        foreach (var x in d.VSlots) VSlots.Add(VSlotRow.From(x));
        Instances.Clear();
        foreach (var x in d.Instances) Instances.Add(InstanceRow.From(x));
        AmmoLink = AmmoLinks.FirstOrDefault(a => a.Code == d.AmmoLink)
            ?? AmmoLinks.FirstOrDefault(a => a.Pitch == d.M9.Pitch && a.FanTipMax == d.M9.FanTipMax && a.FanButtMax == d.M9.FanButtMax)
            ?? (d.M9.Pitch > 0 ? null : AmmoLinks.FirstOrDefault());
        Description = d.Description ?? "";
        if (d.M9.Pitch > 0 && AmmoLink is null)
            Message = $"Vrednosti strelivnega člena v vhodih (korak {Num.Text(d.M9.Pitch)} mm) niso v registru skupine {_project.GroupCode} – izberi člen ali ga dodaj v register.";
        ClearResults();
    }

    /// <summary>Vhodi iz obrazca; null ob napaki (sporočilo v <see cref="Message"/>).</summary>
    public LinkInputDocument? Read()
    {
        var e = new List<string>();
        double F(ObservableCollection<NumberField> list, string key)
        {
            var f = list.Single(x => x.Key == key);
            if (Num.TryParse(f.Text, out var v)) return v;
            e.Add($"{f.Label}: »{f.Text}« ni število.");
            return 0;
        }
        var doc = new LinkInputDocument
        {
            Description = Description,
            Body = new LinkBody(F(BodyFields, "HeightZ"), F(BodyFields, "WidthX"), F(BodyFields, "TopTaperHeightXZ"), F(BodyFields, "TopWidthX"),
                F(BodyFields, "BottomZ"), F(BodyFields, "WidthY"), F(BodyFields, "TopWidthY"), F(BodyFields, "TaperYZStart")),
            BodyClearance = F(BodyFields, "BodyClearance"),
            SlotLimiters = SlotLimiters.Select(x => x.Read(e)).ToList(),
            VSlots = VSlots.Select(x => x.Read(e)).ToList(),
            Instances = Instances.Where(x => !string.IsNullOrWhiteSpace(x.DefinitionId)).Select(x => x.Read(e)).ToList(),
            Settings = new SolverSettings(F(SettingsFields, "XyMin"), F(SettingsFields, "XyMax"), F(SettingsFields, "ZMin"), F(SettingsFields, "ZMax"),
                F(SettingsFields, "Segments"), Strategy == Strategies[0] ? PivotStrategy.MaximumFeasibleExtension : PivotStrategy.NominalClamped,
                F(SettingsFields, "NominalX")),
            AmmoLink = AmmoLink?.Code,
            M9 = new M9Reference(AmmoLink?.Pitch ?? 0, AmmoLink?.FanTipMax ?? 0, AmmoLink?.FanButtMax ?? 0, F(SettingsFields, "PitchX"), F(SettingsFields, "PitchZ")),
            TargetAngle = F(SettingsFields, "Target"),
        };
        var ids = doc.SlotLimiters.Select(x => x.Id).Concat(doc.VSlots.Select(x => x.Id)).ToList();
        if (ids.Any(string.IsNullOrWhiteSpace)) e.Add("Vsaka definicija potrebuje Id.");
        foreach (var dup in ids.Append(LinkInputDocument.BodyId).GroupBy(x => x).Where(g => g.Count() > 1)) e.Add($"Id {dup.Key} je podvojen.");
        foreach (var i in doc.Instances.Where(i => i.DefinitionId != LinkInputDocument.BodyId && !ids.Contains(i.DefinitionId)))
            e.Add($"Instanca »{i.Name}«: definicija {i.DefinitionId} ne obstaja.");
        if (!(doc.Body.HeightZ > 0 && doc.Body.WidthX > 0 && doc.Body.WidthY > 0)) e.Add("Telo: višina in širini morajo biti večje od 0.");
        if (!(doc.Settings.CoarseSegments > 0)) e.Add("Segmenti grobega iskanja morajo biti večji od 0.");
        if (e.Count == 0) return doc;
        Message = string.Join(Environment.NewLine, e.Distinct());
        return null;
    }

    private void ClearResults()
    {
        Directions.Clear(); M9Rows.Clear(); ExportRows.Clear(); GeometryRows.Clear(); ChartGroups.Clear();
    }

    private (LinkInputDocument Doc, LinkResult Result)? Calculate()
    {
        ClearResults();
        if (Read() is not { } doc) return null;
        var r = LinkCalculation.Run(doc.ToInput());
        foreach (var k in r.Kinematics)
        {
            var d = r.Directions.First(x => x.Direction == k.Direction);
            Directions.Add(new(k.Direction.Label, Num.Text(k.Angle, "0.####"), Num.Text(k.Radius), Num.Text(k.DeltaX), Num.Text(k.DeltaZ),
                k.Angle is null ? "–" : $"{Num.Text(k.CenterX)} / {Num.Text(k.CenterY)} / {Num.Text(k.CenterZ)}",
                k.LinksPer90 is null ? "–" : $"{k.LinksPer90} / {k.LinksPer180} / {k.LinksPer360}", d.OuterLimiter, d.Neutral, k.Angle is null ? "" : k.Motion));
        }
        if (doc.M9.Pitch > 0)
        {
            M9Rows.Add(new("Smer žleba", r.FanTip.ChuteDirection, r.FanButt.ChuteDirection));
            M9Rows.Add(new("Kot žleba / člen [°]", Num.Text(r.FanTip.ChuteAngle, "0.####"), Num.Text(r.FanButt.ChuteAngle, "0.####")));
            M9Rows.Add(new("Polmer žleba pri pitch liniji [mm]", Num.Text(r.FanTip.ChuteRadius), Num.Text(r.FanButt.ChuteRadius)));
            M9Rows.Add(new("Največji kot traku [°]", Num.Text(r.FanTip.AmmoMaxAngle), Num.Text(r.FanButt.AmmoMaxAngle)));
            M9Rows.Add(new("Najmanjši polmer traku [mm]", Num.Text(r.FanTip.AmmoMinRadius), Num.Text(r.FanButt.AmmoMinRadius)));
            M9Rows.Add(new("Ekvivalentni kot traku [°]", Num.Text(r.FanTip.EquivalentAngle, "0.####"), Num.Text(r.FanButt.EquivalentAngle, "0.####")));
            M9Rows.Add(new("Rezerva kota [°]", Num.Text(r.FanTip.AngleMargin, "0.####"), Num.Text(r.FanButt.AngleMargin, "0.####")));
            M9Rows.Add(new("Razmerje R traku / R žleba (> 1 = PASS)", Num.Text(r.FanTip.Ratio, "0.####"), Num.Text(r.FanButt.Ratio, "0.####")));
            M9Rows.Add(new("Rezultat", r.FanTip.Result, r.FanButt.Result));
        }
        foreach (var x in r.ILogicExport) ExportRows.Add(x);
        foreach (var g in r.Geometry) GeometryRows.Add(g);
        foreach (var group in LinkCharts.Build(doc.ToInput(), r).GroupBy(c => c.Group))
            ChartGroups.Add(new(group.Key, group.ToList()));
        var infeasible = r.Directions.Where(x => x.Angle is null).Select(x => x.Direction.Label).ToList();
        Message = "Izračunano (ni shranjeno)."
            + (infeasible.Count > 0 ? $" Brez izvedljivega kota: {string.Join(", ", infeasible)}." : "")
            + (doc.M9.Pitch > 0 ? $" Strelivni člen {doc.AmmoLink}: FAN TIP {r.FanTip.Result}, FAN BUTT {r.FanButt.Result}." : " Brez strelivnega člena.");
        return (doc, r);
    }

    private void Save()
    {
        if (Calculate() is not var (doc, r)) return;
        var saved = new CalculationService(_s.Database, _s.Audit, logger: _s.Logger)
            .SaveDocument(_project.ProjectID, LinkCalculatorInfo.CalculatorCode, doc.ToJson(), LinkCalculatorInfo.ToStored(r), Note, _s.User.Account);
        if (!saved.IsSuccess)
        {
            Message = saved.Error!.Message;
            return;
        }
        Note = "";
        Message = $"Shranjeno kot {saved.Value!.CalculationNumber}. Zapis se ne spreminja – za spremembo shrani nov izračun.";
        _saved(saved.Value.RecordID);
    }

    private string? ProjectFolder()
    {
        try
        {
            var folder = new ProjectRegisterService(_s.Paths, NumberingRules.FromConfiguration(_s.Configuration), _s.Storage, _s.Database, _s.Audit, _s.Logger)
                .ProjectFolder(_project);
            return folder is not null && Directory.Exists(folder) ? folder : null;
        }
        catch (Exception ex)
        {
            _s.Logger.Warning("App", "LinkCalculator", $"Mapa projekta ni dosegljiva: {ex.Message}");
            return null;
        }
    }

    private void Import()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Uvozi vhode iz Excela (generic_3D_link_geometry.xlsx)",
            Filter = "Excel (*.xlsx)|*.xlsx",
        };
        // dialog se odpre v mapi projekta (ne v zadnji uporabljeni mapi Windows)
        if (ProjectFolder() is { } folder) dlg.InitialDirectory = folder;
        if (dlg.ShowDialog() != true) return;
        var r = LinkExcelImporter.Read(dlg.FileName);
        if (r.Document is null)
        {
            Message = "Uvoz ni uspel:" + Environment.NewLine + string.Join(Environment.NewLine, r.Errors.Concat(r.Warnings));
            return;
        }
        r.Document.Description = $"{r.Document.Description} – {Path.GetFileName(dlg.FileName)}";
        Load(r.Document);
        var warnings = r.Warnings.Count > 0 ? Environment.NewLine + "Opozorila: " + string.Join(" ", r.Warnings) : "";
        Message = $"Vhodi uvoženi iz {Path.GetFileName(dlg.FileName)} (datoteka ni spremenjena).{warnings}"
            + (AmmoLink is null && r.Document.M9.Pitch > 0 ? Environment.NewLine + $"Strelivni člen iz Excela (korak {Num.Text(r.Document.M9.Pitch)} mm) ni v registru skupine {_project.GroupCode}." : "");
        Calculate();
    }

    private void LoadAmmoLinks()
    {
        var svc = new AmmoLinkService(_s.Database, _s.Audit);
        AmmoLinks.Clear();
        foreach (var a in svc.List(_project.GroupCode)) AmmoLinks.Add(a);
        AmmoRegister.Clear();
        foreach (var a in svc.List(_project.GroupCode, includeInactive: true)) AmmoRegister.Add(a);
        OnPropertyChanged(nameof(AmmoLinkInfo));
    }

    private void SaveAmmoLinks()
    {
        var svc = new AmmoLinkService(_s.Database, _s.Audit);
        var selected = AmmoLink?.Code;
        var errors = new List<string>();
        int saved = 0;
        var original = svc.List(_project.GroupCode, includeInactive: true).ToDictionary(a => a.AmmoLinkID);
        foreach (var row in AmmoRegister.ToList())
        {
            row.GroupCode = _project.GroupCode;
            if (original.TryGetValue(row.AmmoLinkID, out var o) && o.Code == row.Code && o.Name == row.Name && o.Pitch == row.Pitch
                && o.FanTipMax == row.FanTipMax && o.FanButtMax == row.FanButtMax && o.Source == row.Source && o.Note == row.Note && o.IsActive == row.IsActive)
                continue; // nespremenjen
            var r = svc.Save(row, _s.User.Account);
            if (r.IsSuccess) saved++;
            else errors.Add($"{row.Code}: {r.Error!.Message}");
        }
        LoadAmmoLinks();
        AmmoLink = AmmoLinks.FirstOrDefault(a => a.Code == selected) ?? AmmoLinks.FirstOrDefault();
        Message = errors.Count == 0 ? $"Register strelivnih členov skupine {_project.GroupCode}: shranjenih sprememb {saved}." : string.Join(Environment.NewLine, errors);
    }
}

/// <summary>double ↔ besedilo v tabelah: sprejme vejico ali piko (neodvisno od kulture WPF).</summary>
public sealed class FlexibleNumberConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double d ? Num.Text(d) : value?.ToString() ?? "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Num.TryParse(value as string, out var d) ? d : System.Windows.DependencyProperty.UnsetValue;
}
