using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using SEM.Core.Ipc;
using SEM.Logging;
using SEM.Projects.Documents;

namespace SEM.App.ViewModels;

public sealed record LibraryListItem(LibraryItem Item)
{
    public string Erp => Item.Row.ErpNumber;
    public string Revision => Item.Row.RevisionNumber.ToString();
    public string DescriptionSlo => Item.Row.Description_SLO ?? "";
    public string DescriptionEng => Item.Row.Description_ENG ?? "";
    public string Gabariti => Item.Row.Gabariti ?? "";
    public string Material => Item.Row.Material ?? "";
    public string Process => Item.Row.PostopekIzdelave ?? "";
    public string Group => Item.Group;
    public string Released => Item.Row.ReleasedAt is { Length: >= 10 } d ? d[..10] : "";
    public string State => Item.IsValid ? "" : $"nadomeščen z {Item.Row.SupersededBy ?? "?"}";
    public bool IsSuperseded => !Item.IsValid;
}

/// <summary>
/// Knjižnica (04d-2): izdani kosi iz registra. Vstavljanje in odpiranje samo za veljavne kose; nadomeščeni so vidni
/// samo s stikalom in samo za ogled (D17). Inventor se kliče prek Add-Ina (D31) – aplikacija Inventorja ne referencira.
/// </summary>
public sealed class LibraryViewModel : PageViewModel
{
    private const string All = "";
    private readonly AppServices _s;
    private List<LibraryItem> _all = [];
    private string _search = "";
    private FilterOption? _groupFilter;
    private bool _showSuperseded;
    private LibraryListItem? _selected;
    private string _message = "";
    private bool _isBusy;

    public LibraryViewModel(AppServices services) : base("Knjižnica")
    {
        _s = services;
        RefreshCommand = new RelayCommand(Load);
        PlaceCommand = new AsyncRelayCommand(() => Send(PipeCommands.PlaceComponent, Selected!.Item.Model!, "Vstavi v sestav"),
            () => !IsBusy && Selected is { IsSuperseded: false, Item.Model: not null });
        OpenModelCommand = new AsyncRelayCommand(() => Send(PipeCommands.OpenLibraryDocument, Selected!.Item.Model!, "Odpri v Inventorju"),
            () => !IsBusy && Selected is { IsSuperseded: false, Item.Model: not null });
        OpenDrawingCommand = new AsyncRelayCommand(() => Send(PipeCommands.OpenLibraryDocument, Selected!.Item.Drawing!, "Odpri risbo"),
            () => !IsBusy && Selected is { IsSuperseded: false, Item.Drawing: not null });
        OpenFolderCommand = new RelayCommand(() => SettingsViewModel.OpenFolder(System.IO.Path.GetDirectoryName(Selected!.Item.Model)!),
            () => Selected?.Item.Model is not null);
    }

    public ObservableCollection<LibraryListItem> Items { get; } = [];
    public ObservableCollection<FilterOption> GroupFilters { get; } = [];
    public ObservableCollection<InfoRow> Details { get; } = [];

    public IRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand PlaceCommand { get; }
    public IAsyncRelayCommand OpenModelCommand { get; }
    public IAsyncRelayCommand OpenDrawingCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }

    public string Search { get => _search; set { if (SetProperty(ref _search, value)) ApplyFilter(); } }
    public FilterOption? GroupFilter { get => _groupFilter; set { if (SetProperty(ref _groupFilter, value)) ApplyFilter(); } }
    public bool ShowSuperseded { get => _showSuperseded; set { if (SetProperty(ref _showSuperseded, value)) Load(); } }
    public string Message { get => _message; private set => SetProperty(ref _message, value); }
    public string Summary => $"Prikazanih {Items.Count} od {_all.Count} kosov";
    public bool HasSelection => Selected is not null;

    private bool IsBusy
    {
        get => _isBusy;
        set { _isBusy = value; NotifyCommands(); }
    }

    public LibraryListItem? Selected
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

    private LibraryService Service() => new(_s.Paths, _s.Database);

    private void Load()
    {
        var selectedId = Selected?.Item.Row.DocumentID;
        _all = Service().Items(ShowSuperseded).ToList();

        var current = GroupFilter?.Code;
        GroupFilters.Clear();
        GroupFilters.Add(new(All, "Vse skupine"));
        foreach (var g in _all.Select(i => i.Group).Where(g => g.Length > 0).Distinct().Order())
            GroupFilters.Add(new(g, g));
        _groupFilter = GroupFilters.FirstOrDefault(f => f.Code == current) ?? GroupFilters[0];
        OnPropertyChanged(nameof(GroupFilter));

        ApplyFilter();
        Selected = Items.FirstOrDefault(i => i.Item.Row.DocumentID == selectedId);
        if (_all.Count == 0)
            Message = "Knjižnica je prazna. Kose izdaš v Inventorju: zavihek SVAROX → Registriraj → Izdaj.";
    }

    private void ApplyFilter()
    {
        var q = Search.Trim();
        bool Has(string? s) => s?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false;
        var rows = _all.Where(i =>
            (GroupFilter is null || GroupFilter.Code == All || i.Group == GroupFilter.Code)
            && (q.Length == 0 || Has(i.Row.ErpNumber) || Has(i.Row.Description_SLO) || Has(i.Row.Description_ENG)
                || Has(i.Row.Gabariti) || Has(i.Row.Material) || Has(i.Row.PostopekIzdelave) || Has(i.Row.DevelopmentNumber)));
        var selectedId = Selected?.Item.Row.DocumentID;
        Items.Clear();
        foreach (var r in rows) Items.Add(new(r));
        if (selectedId is not null && Items.All(i => i.Item.Row.DocumentID != selectedId)) Selected = null;
        OnPropertyChanged(nameof(Summary));
    }

    private void LoadSelected()
    {
        Details.Clear();
        var i = Selected?.Item;
        if (i is not null)
        {
            var r = i.Row;
            if (!i.IsValid)
                Details.Add(new("POZOR", $"Nadomeščen z {r.SupersededBy ?? "?"} – ne uporabljaj v novih sestavih (samo ogled)."));
            Details.Add(new("ERP", $"{r.ErpNumber}  rev. {r.RevisionNumber}"));
            Details.Add(new("Opis SLO", r.Description_SLO ?? "–"));
            Details.Add(new("Opis ENG", r.Description_ENG ?? "–"));
            Details.Add(new("Gabariti", r.Gabariti ?? "– (izdan pred 04d-2)"));
            Details.Add(new("Material", r.Material ?? "–"));
            Details.Add(new("Postopek", r.PostopekIzdelave ?? "–"));
            Details.Add(new("Vrsta", r.TypeCode));
            Details.Add(new("Skupina", i.Group));
            Details.Add(new("Razvojna št.", r.DevelopmentNumber ?? "–"));
            Details.Add(new("Projekt", r.OriginProjectNumber ?? "–"));
            Details.Add(new("Izdal", $"{r.ReleasedBy ?? "–"}  {r.ReleasedAt}"));
            Details.Add(new("Potrdil", $"konstr.: {r.ApprovedBy ?? "–"},  proizv.: {r.MfgApprovedBy ?? "–"}"));
            if (r.Supersedes is not null) Details.Add(new("Nadomešča", r.Supersedes));
            var service = Service();
            foreach (var h in service.History(r.DocumentID))
                Details.Add(new($"Rev. {h.RevisionNumber}", $"{h.StatusName}  {h.ReleasedAt?[..Math.Min(10, h.ReleasedAt.Length)]}  {h.ChangeDescription}"));
            foreach (var ch in service.Changes(r.DocumentID))
                Details.Add(new(ch.ChangeNumber, $"{(ch.Kind == "INTERCHANGEABLE" ? "zamenljiva (II)" : "nezamenljiva (I)")} – {ch.Reason}: {ch.Description}"));
            Details.Add(new("Model", i.Model ?? "–"));
            Details.Add(new("Risba", i.Drawing ?? "–"));
        }
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        PlaceCommand.NotifyCanExecuteChanged();
        OpenModelCommand.NotifyCanExecuteChanged();
        OpenDrawingCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Zahteva Add-Inu (D31). Add-In še enkrat preveri, da je kos veljaven, in prikaže Inventor.</summary>
    private async Task Send(string command, string path, string title)
    {
        IsBusy = true;
        Message = $"{System.IO.Path.GetFileName(path)}: pošiljam zahtevo Inventorju …";
        try
        {
            AllowSetForegroundWindow(-1); // ASFW_ANY: Add-In sme Inventor prikazati v ospredju
            var response = await LocalPipe.SendAsync(LocalPipe.InventorPipeName(_s.User.Account), new PipeRequest(command, Path: path),
                TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
            if (response is null)
            {
                Message = "Inventor ne teče ali Add-In SVAROX ni naložen. Zaženi Inventor 2027 in poskusi znova.";
                return;
            }
            Message = response.Message.Replace("\n\n", " ").Replace("\n", " ");
            if (response.Status != PipeStatus.Ok)
                MessageBox.Show(response.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is System.IO.IOException or TimeoutException or OperationCanceledException or System.Text.Json.JsonException)
        {
            _s.Logger.Error(AppServices.Module, "Library", ex.Message, ex);
            Message = $"Povezava z Inventorjem ni uspela: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
}
