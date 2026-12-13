using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SEM.Calculators;
using SEM.Calculators.Link;
using SEM.Database;
using SEM.Projects;

namespace SEM.App.ViewModels;

/// <summary>Vhodno polje v obrazcu (besedilo, da sprejme vejico ali piko).</summary>
public sealed class CalcInputItem(CalculatorField field, double value) : ObservableObject
{
    private string _text = Format(value);
    public CalculatorField Field { get; } = field;
    public string Section => Field.Section;
    public string Label => Field.Label;
    public string Unit => Field.Unit;
    public string Text { get => _text; set => SetProperty(ref _text, value); }

    public bool TryGet(out double value) =>
        double.TryParse(Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public static string Format(double v) => v.ToString("0.##########", CultureInfo.CurrentCulture);
}

public sealed record CalcResultItem(string Label, string Value, string Unit);
public sealed record CalcCheckItem(string Label, string State, string Detail, bool Pass);

public sealed record CalcRecordItem(CalculationRecordRow Row)
{
    public string Number => Row.CalculationNumber;
    public string Calculator => $"{Row.CalculatorName} {Row.Version}";
    public string Created => Row.CreatedAt.Length >= 16 ? Row.CreatedAt[..16].Replace('T', ' ') : Row.CreatedAt;
    public string Note => Row.Note ?? "";
    public override string ToString() => Number;
}

public sealed record CalcCompareItem(string Kind, string Label, string A, string B, string Unit, bool Differs);

/// <summary>
/// Kalkulatorji (05a, D37/D38): izbira projekta in kalkulatorja (samo za vrsto projekta), vhodi, izračun, shranjevanje
/// kot nov zapis <c>&lt;Projekt&gt;-IZnn</c>, zgodovina in primerjava. Shranjeni izračuni se ne spreminjajo.
/// </summary>
public sealed class CalculatorsViewModel : PageViewModel
{
    private readonly AppServices _s;
    private ProjectListRow? _project;
    private ICalculatorInfo? _calculator;
    private LinkEditorViewModel? _link;
    private CalcRecordItem? _selectedRecord;
    private CalcRecordItem? _compareWith;
    private string _note = "";
    private string _message = "";
    private string _description = "";

    public CalculatorsViewModel(AppServices services) : base("Kalkulatorji")
    {
        _s = services;
        CalculateCommand = new RelayCommand(() => Calculate(), () => Generic is not null);
        SaveCommand = new RelayCommand(Save, () => Generic is not null && Project is not null);
        ResetCommand = new RelayCommand(Reset, () => Generic is not null);
        LoadInputsCommand = new RelayCommand(LoadInputs, () => SelectedRecord is not null);
    }

    public ObservableCollection<ProjectListRow> Projects { get; } = [];
    public ObservableCollection<ICalculatorInfo> AvailableCalculators { get; } = [];
    public ObservableCollection<CalcInputItem> Inputs { get; } = [];
    public ObservableCollection<CalcResultItem> Results { get; } = [];
    public ObservableCollection<CalcCheckItem> Checks { get; } = [];
    public ObservableCollection<CalcRecordItem> Records { get; } = [];
    public ObservableCollection<CalcResultItem> RecordDetails { get; } = [];
    public ObservableCollection<CalcCompareItem> Comparison { get; } = [];

    public IRelayCommand CalculateCommand { get; }
    public IRelayCommand SaveCommand { get; }
    public IRelayCommand ResetCommand { get; }
    public IRelayCommand LoadInputsCommand { get; }

    public string Note { get => _note; set => SetProperty(ref _note, value); }
    public string Message { get => _message; private set => SetProperty(ref _message, value); }
    public string Description { get => _description; private set => SetProperty(ref _description, value); }

    public ProjectListRow? Project
    {
        get => _project;
        set
        {
            if (!SetProperty(ref _project, value)) return;
            AvailableCalculators.Clear();
            if (value is not null)
                foreach (var c in Service().ForProjectType(value.TypeCode)) AvailableCalculators.Add(c);
            Calculator = AvailableCalculators.FirstOrDefault();
            LoadRecords();
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Kalkulator s splošnim obrazcem (številski vhodi); null pri kalkulatorju linka.</summary>
    public ICalculator? Generic => _calculator as ICalculator;
    public bool IsGeneric => Generic is not null;

    /// <summary>Urejevalnik kalkulatorja linka (D39), ko je izbran.</summary>
    public LinkEditorViewModel? Link { get => _link; private set => SetProperty(ref _link, value); }

    public ICalculatorInfo? Calculator
    {
        get => _calculator;
        set
        {
            if (!SetProperty(ref _calculator, value)) return;
            Description = value is null ? "" : $"{value.Description}  (verzija {value.Version})";
            OnPropertyChanged(nameof(Generic));
            OnPropertyChanged(nameof(IsGeneric));
            Link = value is LinkCalculatorInfo && Project is { } p ? CreateLink(p) : null;
            Reset();
            CalculateCommand.NotifyCanExecuteChanged();
            SaveCommand.NotifyCanExecuteChanged();
            ResetCommand.NotifyCanExecuteChanged();
        }
    }

    public CalcRecordItem? SelectedRecord
    {
        get => _selectedRecord;
        set
        {
            if (!SetProperty(ref _selectedRecord, value)) return;
            ShowRecord();
            UpdateComparison();
            LoadInputsCommand.NotifyCanExecuteChanged();
        }
    }

    public CalcRecordItem? CompareWith
    {
        get => _compareWith;
        set { if (SetProperty(ref _compareWith, value)) UpdateComparison(); }
    }

    public override void OnActivated()
    {
        var current = Project?.ProjectID;
        Projects.Clear();
        foreach (var p in new ProjectOpenService(_s.Paths, _s.Database).Projects(includeClosed: false)) Projects.Add(p);
        Project = Projects.FirstOrDefault(p => p.ProjectID == current) ?? Projects.FirstOrDefault();
    }

    private CalculationService Service() => new(_s.Database, _s.Audit, logger: _s.Logger);

    /// <summary>Nov urejevalnik linka; začne z vhodi zadnjega shranjenega izračuna linka v projektu.</summary>
    private LinkEditorViewModel CreateLink(ProjectListRow project)
    {
        var editor = new LinkEditorViewModel(_s, project, recordId =>
        {
            LoadRecords();
            SelectedRecord = Records.FirstOrDefault(x => x.Row.RecordID == recordId);
        });
        var last = Service().Records(project.ProjectID).LastOrDefault(r => r.CalculatorCode == LinkCalculatorInfo.CalculatorCode);
        if (last?.InputsJson is { } json)
        {
            editor.Load(LinkInputDocument.Parse(json));
            Message = $"Vhodi zadnjega izračuna linka ({last.CalculationNumber}) so v obrazcu.";
        }
        return editor;
    }

    private void Reset()
    {
        Inputs.Clear();
        if (Generic is not null)
            foreach (var f in Generic.Fields) Inputs.Add(new(f, f.Default));
        Results.Clear();
        Checks.Clear();
        Message = "";
    }

    private Dictionary<string, double>? ReadInputs()
    {
        var values = new Dictionary<string, double>();
        var bad = new List<string>();
        foreach (var i in Inputs)
        {
            if (i.TryGet(out var v)) values[i.Field.Key] = v;
            else bad.Add(i.Label);
        }
        if (bad.Count == 0) return values;
        Message = "Ni število: " + string.Join(", ", bad);
        return null;
    }

    private CalculationResult? Calculate()
    {
        Results.Clear();
        Checks.Clear();
        if (Generic is null || ReadInputs() is not { } inputs) return null;
        var r = Generic.Calculate(inputs);
        if (!r.IsValid)
        {
            Message = string.Join("  ", r.Errors);
            return r;
        }
        foreach (var v in r.Values) Results.Add(new(v.Label, v.Text, v.Unit));
        foreach (var c in r.Checks) Checks.Add(new(c.Label, c.Pass ? "PASS" : "FAIL", c.Detail, c.Pass));
        Message = r.AllPass ? "Izračun: vsa preverjanja PASS (ni shranjeno)." : "Izračun: nekatera preverjanja FAIL (ni shranjeno).";
        return r;
    }

    private void Save()
    {
        if (Project is null || Generic is null) return;
        if (Calculate() is not { IsValid: true } || ReadInputs() is not { } inputs) return;
        var r = Service().Save(Project.ProjectID, Generic.Code, inputs, Note, _s.User.Account);
        if (!r.IsSuccess)
        {
            Message = r.Error!.Message;
            return;
        }
        Note = "";
        LoadRecords();
        SelectedRecord = Records.FirstOrDefault(x => x.Row.RecordID == r.Value!.RecordID);
        Message = $"Shranjeno kot {r.Value!.CalculationNumber}. Zapis se ne spreminja – za spremembo shrani nov izračun.";
    }

    private void LoadRecords()
    {
        Records.Clear();
        if (Project is not null)
            foreach (var r in Service().Records(Project.ProjectID).Reverse()) Records.Add(new(r));
        SelectedRecord = null;
        CompareWith = null;
    }

    private void ShowRecord()
    {
        RecordDetails.Clear();
        if (SelectedRecord is null || Service().Load(SelectedRecord.Row.RecordID) is not { } saved) return;
        var calc = Service().Info(saved.Row.CalculatorCode);
        var fields = (calc as ICalculator)?.Fields;
        RecordDetails.Add(new("Številka", saved.Row.CalculationNumber, ""));
        RecordDetails.Add(new("Kalkulator", $"{saved.Row.CalculatorName} {saved.Row.Version}", ""));
        RecordDetails.Add(new("Shranil", $"{saved.Row.CreatedBy}  {SelectedRecord.Created}", ""));
        if (saved.Row.Note is not null) RecordDetails.Add(new("Opomba", saved.Row.Note, ""));
        foreach (var (k, v) in saved.Inputs)
        {
            var f = fields?.FirstOrDefault(x => x.Key == k);
            RecordDetails.Add(new("▸ " + (f?.Label ?? k), CalcInputItem.Format(v), f?.Unit ?? ""));
        }
        foreach (var v in saved.Results.Values) RecordDetails.Add(new("= " + v.Label, v.Text, v.Unit));
        foreach (var c in saved.Results.Checks) RecordDetails.Add(new("✓ " + c.Label, c.Pass ? "PASS" : "FAIL", c.Detail));
        if (calc is not null && calc.Version != saved.Row.Version)
            RecordDetails.Add(new("Opomba", $"Izračunano z verzijo {saved.Row.Version}; zdaj velja {calc.Version}.", ""));
    }

    /// <summary>Vhodi izbranega zapisa v obrazec (za nov izračun); zapis ostane nespremenjen.</summary>
    private void LoadInputs()
    {
        if (SelectedRecord is null || Service().Load(SelectedRecord.Row.RecordID) is not { } saved) return;
        var calc = AvailableCalculators.FirstOrDefault(c => c.Code == saved.Row.CalculatorCode);
        if (calc is null)
        {
            Message = "Kalkulator tega zapisa ni na voljo za ta projekt.";
            return;
        }
        Calculator = calc;
        if (Link is not null)
        {
            Link.Load(LinkInputDocument.Parse(saved.Row.InputsJson ?? "{}"));
            Message = $"Vhodi iz {saved.Row.CalculationNumber} so v obrazcu linka. Ob shranjevanju nastane nov zapis.";
            return;
        }
        foreach (var i in Inputs)
            if (saved.Inputs.TryGetValue(i.Field.Key, out var v)) i.Text = CalcInputItem.Format(v);
        Calculate();
        Message = $"Vhodi iz {saved.Row.CalculationNumber} so v obrazcu. Ob shranjevanju nastane nov zapis.";
    }

    private void UpdateComparison()
    {
        Comparison.Clear();
        if (SelectedRecord is null || CompareWith is null || SelectedRecord == CompareWith) return;
        var svc = Service();
        var a = svc.Load(SelectedRecord.Row.RecordID);
        var b = svc.Load(CompareWith.Row.RecordID);
        if (a is null || b is null) return;
        if (a.Row.CalculatorCode != b.Row.CalculatorCode)
        {
            Comparison.Add(new("", "Različna kalkulatorja – primerjava ni mogoča.", "", "", "", true));
            return;
        }
        foreach (var r in CalculationService.Compare(a, b, svc.Info(a.Row.CalculatorCode)))
            Comparison.Add(new(r.Kind, r.Label, r.A is { } x ? CalcInputItem.Format(Math.Round(x, 6)) : "–",
                r.B is { } y ? CalcInputItem.Format(Math.Round(y, 6)) : "–", r.Unit, r.Differs));
    }
}
