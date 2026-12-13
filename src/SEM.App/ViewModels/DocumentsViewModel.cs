using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using SEM.Database;
using SEM.Projects;
using SEM.Projects.Documents;

namespace SEM.App.ViewModels;

public sealed record DocumentItem(DocumentListRow Row)
{
    public string Number => Row.DocumentNumber;
    public string Type => Row.TypeCode;
    public string Description => Row.Description_SLO ?? "";
    public string Revision => Row.RevisionNumber.ToString();
    public string Status => Row.StatusName;
    public string Project => Row.OriginProjectNumber ?? "";
    public string Erp => Row.ErpNumber ?? "";
}

public sealed record DocumentFileItem(string FileName, string Path, string State, bool IsProblem);

/// <summary>
/// Register dokumentov (faza 04a): seznam po projektu, podrobnosti, datoteke in kontrolne vsote (SRS 17 – zaznava spremembe).
/// Samo branje – dokumente registrira Add-In (gumb »Registriraj« v Inventorju).
/// </summary>
public sealed class DocumentsViewModel : PageViewModel
{
    private const string All = "";
    private readonly AppServices _s;
    private List<DocumentListRow> _all = [];
    private string _search = "";
    private FilterOption? _projectFilter;
    private DocumentItem? _selected;
    private string _message = "";

    public DocumentsViewModel(AppServices services) : base("Dokumenti")
    {
        _s = services;
        RefreshCommand = new RelayCommand(Load);
        CheckAllCommand = new RelayCommand(CheckAll);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => Files.Count > 0);
        StartRevisionCommand = new RelayCommand(StartRevision, () => Selected?.Row is { ErpNumber: null, StatusCode: "RELEASED" });
    }

    public ObservableCollection<DocumentItem> Items { get; } = [];
    public ObservableCollection<FilterOption> ProjectFilters { get; } = [];
    public ObservableCollection<DocumentFileItem> Files { get; } = [];
    public ObservableCollection<InfoRow> Details { get; } = [];

    public IRelayCommand RefreshCommand { get; }
    public IRelayCommand CheckAllCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public IRelayCommand StartRevisionCommand { get; }

    public string Search { get => _search; set { if (SetProperty(ref _search, value)) ApplyFilter(); } }
    public FilterOption? ProjectFilter { get => _projectFilter; set { if (SetProperty(ref _projectFilter, value)) ApplyFilter(); } }
    public string Message { get => _message; private set => SetProperty(ref _message, value); }
    public string Summary => $"Prikazanih {Items.Count} od {_all.Count} dokumentov";
    public bool HasSelection => Selected is not null;

    public DocumentItem? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            LoadSelected();
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public override void OnActivated() => Load();

    private DocumentRegisterService Service()
    {
        var projects = new ProjectOpenService(_s.Paths, _s.Database);
        return new DocumentRegisterService(_s.Paths, _s.Database, projects, _s.Audit, _s.Logger);
    }

    private void Load()
    {
        var selectedId = Selected?.Row.DocumentID;
        _all = Service().Documents().ToList();

        var current = ProjectFilter?.Code;
        ProjectFilters.Clear();
        ProjectFilters.Add(new(All, "Vsi projekti"));
        foreach (var p in _all.Where(d => d.OriginProjectNumber is not null)
                     .Select(d => (d.OriginProjectID!, d.OriginProjectNumber!)).Distinct().OrderBy(p => p.Item2))
            ProjectFilters.Add(new(p.Item1, p.Item2));
        _projectFilter = ProjectFilters.FirstOrDefault(f => f.Code == current) ?? ProjectFilters[0];
        OnPropertyChanged(nameof(ProjectFilter));

        ApplyFilter();
        Selected = Items.FirstOrDefault(i => i.Row.DocumentID == selectedId);
        if (_all.Count == 0)
            Message = "Register je prazen. Dokumente registriraš v Inventorju: odpri sestav ali kos projekta → zavihek SVAROX → Registriraj.";
    }

    private void ApplyFilter()
    {
        var q = Search.Trim();
        var rows = _all.Where(d =>
            (ProjectFilter is null || ProjectFilter.Code == All || d.OriginProjectID == ProjectFilter.Code)
            && (q.Length == 0
                || d.DocumentNumber.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || (d.Description_SLO?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)
                || (d.Description_ENG?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)
                || (d.ErpNumber?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)));
        var selectedId = Selected?.Row.DocumentID;
        Items.Clear();
        foreach (var r in rows) Items.Add(new(r));
        if (selectedId is not null && Items.All(i => i.Row.DocumentID != selectedId)) Selected = null;
        OnPropertyChanged(nameof(Summary));
    }

    private void LoadSelected()
    {
        Details.Clear();
        Files.Clear();
        var d = Selected?.Row;
        if (d is not null)
        {
            var service = Service();
            Details.Add(new("Številka", d.DocumentNumber));
            Details.Add(new("ERP", d.ErpNumber ?? "– (dodeli se ob izdaji)"));
            Details.Add(new("Vrsta", d.TypeCode));
            Details.Add(new("Opis SLO", d.Description_SLO ?? "–"));
            Details.Add(new("Opis ENG", d.Description_ENG ?? "–"));
            Details.Add(new("Revizija", $"{d.RevisionNumber} – {d.StatusName}"));
            if (d.DevelopmentNumber is not null) Details.Add(new("Razvojna št.", d.DevelopmentNumber));
            if (d.ErpNumber is null && service.ReleasedAs(d.DocumentNumber) is { Count: > 0 } released)
                Details.Add(new("Izdan kot", string.Join(", ", released)));
            if (d.LockedForNewUse) Details.Add(new("Zaklenjen", "da – nadomeščen, ne uporabljaj v novih projektih"));
            foreach (var ch in service.Changes(d.DocumentID))
                Details.Add(new(ch.ChangeNumber, $"{(ch.Kind == "INTERCHANGEABLE" ? "zamenljiva (II)" : "nezamenljiva (I)")} – {ch.Reason}: {ch.Description}  [{ch.CreatedAt[..10]}]"));
            Details.Add(new("Projekt", d.OriginProjectNumber ?? "–"));
            var states = service.ModelStates(d.RevisionID);
            Details.Add(new("Model States", states.Count == 0 ? "–" : string.Join(", ", states)));
            Details.Add(new("Registriran", d.CreatedAt + (d.ModifiedAt is null ? "" : $"  (osvežen {d.ModifiedAt})")));
            foreach (var f in service.Files(d.RevisionID))
                Files.Add(ToItem(service, f));
        }
        OpenFolderCommand.NotifyCanExecuteChanged();
        StartRevisionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>04c: izdan razvojni dokument nazaj v razvoj (enako kot gumb »Nova revizija« v Inventorju; datoteke se ne spremenijo).</summary>
    private void StartRevision()
    {
        var d = Selected?.Row;
        if (d is null) return;
        if (System.Windows.MessageBox.Show($"Začnem novo revizijo kosa {d.DocumentNumber}?\n\nV registru se kos vrne v razvoj. Datoteke se ne spremenijo.\n" +
                "Nato kos v Inventorju popravi, shrani, Registriraj in Izdaj (vprašalnik spremembe).", "Nova revizija",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        var projects = new ProjectOpenService(_s.Paths, _s.Database);
        var service = new DocumentReleaseService(_s.Configuration, _s.Paths, _s.Database, projects, _s.Audit, _s.Logger);
        var r = service.StartRevision(d.DocumentNumber, _s.User.Account);
        Message = r.IsSuccess ? $"{d.DocumentNumber}: revizija {r.Value} je v razvoju." : r.Error!.Message;
        Load();
    }

    private static DocumentFileItem ToItem(DocumentRegisterService service, DocumentFileRow f)
    {
        var state = service.Check(f, out var path);
        var text = state switch
        {
            DocumentIntegrity.Ok => "OK – nespremenjena",
            DocumentIntegrity.Changed => "SPREMENJENA po registraciji",
            DocumentIntegrity.Missing => "MANJKA",
            _ => "brez kontrolne vsote",
        };
        return new(f.FileName, path ?? $"{f.RootKey}:{f.RelativePath}", text, state is DocumentIntegrity.Changed or DocumentIntegrity.Missing);
    }

    /// <summary>Kontrolne vsote vseh prikazanih dokumentov (zaznava sprememb – SRS 17).</summary>
    private void CheckAll()
    {
        var service = Service();
        int ok = 0, changed = 0, missing = 0;
        var problems = new List<string>();
        foreach (var d in Items)
            foreach (var f in service.Files(d.Row.RevisionID))
            {
                switch (service.Check(f, out _))
                {
                    case DocumentIntegrity.Ok: ok++; break;
                    case DocumentIntegrity.Changed: changed++; problems.Add($"spremenjena: {f.FileName}"); break;
                    case DocumentIntegrity.Missing: missing++; problems.Add($"manjka: {f.FileName}"); break;
                }
            }
        Message = $"Preverjenih datotek: {ok + changed + missing} – nespremenjenih {ok}, spremenjenih {changed}, manjka {missing}."
                  + (problems.Count > 0 ? "  " + string.Join("; ", problems.Take(20)) : "")
                  + (changed > 0 ? "  (Spremenjene datoteke v razvoju so pričakovane – ponovno registriraj.)" : "");
        LoadSelected();
    }

    private void OpenFolder()
    {
        var folder = Files.Select(f => System.IO.Path.GetDirectoryName(f.Path)).FirstOrDefault(System.IO.Directory.Exists);
        if (folder is not null) SettingsViewModel.OpenFolder(folder);
    }
}
