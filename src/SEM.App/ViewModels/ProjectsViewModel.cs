using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using SEM.Core.Configuration;
using SEM.Core.Ipc;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Logging;
using SEM.Projects;

namespace SEM.App.ViewModels;

public sealed record FilterOption(string Code, string Display);

/// <summary>Vrstica seznama projektov.</summary>
public sealed record ProjectItem(ProjectListRow Row)
{
    public string Number => Row.ProjectNumber;
    public string Title => Row.Title;
    public string Customer => Row.CustomerName ?? "";
    public string Group => $"{Row.GroupCode} – {Row.GroupName}";
    public string Type => Row.TypeName;
    public string Status => Row.StatusName;
}

/// <summary>
/// Register projektov (faza 02d): seznam, iskanje, filtri, podrobnosti, urejanje (naziv, stranka, status),
/// podatki stranke, »Odpri mapo« in »Preimenuj mapo« (D29). Vsaka sprememba gre v Audit.
/// </summary>
public sealed class ProjectsViewModel : PageViewModel
{
    private const string All = "";
    private readonly AppServices _s;
    private List<ProjectListRow> _all = [];
    private string _search = "";
    private FilterOption? _groupFilter, _typeFilter, _statusFilter;
    private ProjectItem? _selected;
    private string _editTitle = "";
    private CustomerOption? _editCustomer;
    private FilterOption? _editStatus;
    private string _customerName = "", _customerCountry = "", _customerContact = "";
    private string _renameFolderTitle = "";
    private string _renameOld = "", _renameNew = "", _renameIpj = "";
    private bool _canRename;
    private string _message = "";

    public ProjectsViewModel(AppServices services) : base("Projekti")
    {
        _s = services;
        RefreshCommand = new RelayCommand(Load);
        SaveDetailsCommand = new RelayCommand(SaveDetails, () => Selected is not null);
        SaveCustomerCommand = new RelayCommand(SaveCustomer, () => Selected?.Row.CustomerID is not null);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => Selected is not null);
        PreviewRenameCommand = new RelayCommand(PreviewRename, () => Selected is not null);
        RenameCommand = new RelayCommand(Rename, () => CanRename);
        OpenInInventorCommand = new AsyncRelayCommand(OpenInInventor, () => Selected is not null && !IsBusy);
    }

    public ObservableCollection<ProjectItem> Items { get; } = [];
    public ObservableCollection<FilterOption> GroupFilters { get; } = [];
    public ObservableCollection<FilterOption> TypeFilters { get; } = [];
    public ObservableCollection<FilterOption> StatusFilters { get; } = [];
    public ObservableCollection<FilterOption> Statuses { get; } = [];
    public ObservableCollection<CustomerOption> Customers { get; } = [];
    public ObservableCollection<PreviewMessage> RenameMessages { get; } = [];

    public IRelayCommand RefreshCommand { get; }
    public IRelayCommand SaveDetailsCommand { get; }
    public IRelayCommand SaveCustomerCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public IRelayCommand PreviewRenameCommand { get; }
    public IRelayCommand RenameCommand { get; }
    public IAsyncRelayCommand OpenInInventorCommand { get; }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set { if (SetProperty(ref _isBusy, value)) OpenInInventorCommand.NotifyCanExecuteChanged(); }
    }

    public string Search { get => _search; set { if (SetProperty(ref _search, value)) ApplyFilter(); } }
    public FilterOption? GroupFilter { get => _groupFilter; set { if (SetProperty(ref _groupFilter, value)) ApplyFilter(); } }
    public FilterOption? TypeFilter { get => _typeFilter; set { if (SetProperty(ref _typeFilter, value)) ApplyFilter(); } }
    public FilterOption? StatusFilter { get => _statusFilter; set { if (SetProperty(ref _statusFilter, value)) ApplyFilter(); } }
    public string Summary => $"Prikazanih {Items.Count} od {_all.Count} projektov";

    public ProjectItem? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            LoadSelected();
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(Details));
            OnPropertyChanged(nameof(IsCustomerProject));
            SaveDetailsCommand.NotifyCanExecuteChanged();
            SaveCustomerCommand.NotifyCanExecuteChanged();
            OpenFolderCommand.NotifyCanExecuteChanged();
            PreviewRenameCommand.NotifyCanExecuteChanged();
            OpenInInventorCommand.NotifyCanExecuteChanged();
        }
    }

    public bool HasSelection => Selected is not null;
    public bool IsCustomerProject => Selected?.Row.TypeCode == ProjectKind.Customer.Code();

    public string EditTitle { get => _editTitle; set => SetProperty(ref _editTitle, value); }
    public CustomerOption? EditCustomer { get => _editCustomer; set => SetProperty(ref _editCustomer, value); }
    public FilterOption? EditStatus { get => _editStatus; set => SetProperty(ref _editStatus, value); }
    public string CustomerName { get => _customerName; set => SetProperty(ref _customerName, value); }
    public string CustomerCountry { get => _customerCountry; set => SetProperty(ref _customerCountry, value); }
    public string CustomerContact { get => _customerContact; set => SetProperty(ref _customerContact, value); }
    public string RenameFolderTitle { get => _renameFolderTitle; set { if (SetProperty(ref _renameFolderTitle, value)) ResetRename(); } }
    public string RenameOld { get => _renameOld; private set => SetProperty(ref _renameOld, value); }
    public string RenameNew { get => _renameNew; private set => SetProperty(ref _renameNew, value); }
    public string RenameIpj { get => _renameIpj; private set => SetProperty(ref _renameIpj, value); }
    public string Message { get => _message; private set => SetProperty(ref _message, value); }

    public bool CanRename
    {
        get => _canRename;
        private set { if (SetProperty(ref _canRename, value)) RenameCommand.NotifyCanExecuteChanged(); }
    }

    public IReadOnlyList<InfoRow> Details
    {
        get
        {
            if (Selected is null) return [];
            var p = Selected.Row;
            var reg = Service();
            return
            [
                new("Številka", p.ProjectNumber),
                new("Vrsta", p.TypeName),
                new("Skupina", $"{p.GroupCode} – {p.GroupName}"),
                new("Status", p.StatusName),
                new("Mapa", reg.ProjectFolder(p) is { } f ? (System.IO.Directory.Exists(f) ? f : $"{f}  ⚠ MAPA NE OBSTAJA") : "(ni zapisana)"),
                new("IPJ", reg.IpjFile(p) ?? "(ni zapisan)"),
                new("Predloga", p.TemplateCode is null ? "–" : $"{p.TemplateCode} v{p.TemplateVersion}"),
                new("Ustvaril", $"{p.CreatedBy}, {p.CreatedAt}"),
                new("Spremenil", p.ModifiedAt is null ? "–" : $"{p.ModifiedBy}, {p.ModifiedAt}"),
            ];
        }
    }

    public override void OnActivated() => Load();

    private ProjectRegisterService Service() =>
        new(_s.Paths, NumberingRules.FromConfiguration(_s.Configuration), _s.Storage, _s.Database, _s.Audit, _s.Logger);

    private void Load()
    {
        ProjectRegisterService reg;
        try { reg = Service(); }
        catch (ConfigurationException ex)
        {
            Message = $"Napaka v nastavitvah številčenja: {ex.Message}";
            return;
        }

        var selectedId = Selected?.Row.ProjectID;
        _all = reg.Projects().ToList();

        if (GroupFilters.Count == 0)
        {
            using var conn = _s.Database.OpenConnection();
            GroupFilters.Add(new(All, "Vse skupine"));
            foreach (var g in new ProjectRepository().Groups(conn, activeOnly: false))
                GroupFilters.Add(new(g.GroupCode, $"{g.GroupCode} – {g.Name_SLO}"));
            TypeFilters.Add(new(All, "Vse vrste"));
            TypeFilters.Add(new(ProjectKind.Development.Code(), "Razvojni"));
            TypeFilters.Add(new(ProjectKind.Customer.Code(), "Strankin"));
            StatusFilters.Add(new(All, "Vsi statusi"));
            foreach (var s in reg.Statuses())
            {
                StatusFilters.Add(new(s.Code, s.Name_SLO));
                Statuses.Add(new(s.Code, s.Name_SLO));
            }
            _groupFilter = GroupFilters[0];
            _typeFilter = TypeFilters[0];
            _statusFilter = StatusFilters[0];
            OnPropertyChanged(nameof(GroupFilter));
            OnPropertyChanged(nameof(TypeFilter));
            OnPropertyChanged(nameof(StatusFilter));
        }

        Customers.Clear();
        foreach (var c in reg.Customers())
            Customers.Add(new(c.CustomerID, string.IsNullOrEmpty(c.Country) ? c.Name : $"{c.Name} ({c.Country})"));

        ApplyFilter();
        Selected = Items.FirstOrDefault(i => i.Row.ProjectID == selectedId);
        if (Selected is not null) LoadSelected(); // osveži podrobnosti tudi, če je izbran isti projekt
        OnPropertyChanged(nameof(Details));
    }

    private void ApplyFilter()
    {
        var q = Search.Trim();
        var rows = _all.Where(p =>
            (GroupFilter is null || GroupFilter.Code == All || p.GroupCode == GroupFilter.Code)
            && (TypeFilter is null || TypeFilter.Code == All || p.TypeCode == TypeFilter.Code)
            && (StatusFilter is null || StatusFilter.Code == All || p.StatusCode == StatusFilter.Code)
            && (q.Length == 0
                || p.ProjectNumber.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || p.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || (p.CustomerName?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)));
        var selectedId = Selected?.Row.ProjectID;
        Items.Clear();
        foreach (var r in rows) Items.Add(new(r));
        if (selectedId is not null && Items.All(i => i.Row.ProjectID != selectedId)) Selected = null;
        OnPropertyChanged(nameof(Summary));
    }

    private void LoadSelected()
    {
        var p = Selected?.Row;
        EditTitle = p?.Title ?? "";
        EditCustomer = p?.CustomerID is null ? null : Customers.FirstOrDefault(c => c.Id == p.CustomerID);
        EditStatus = p is null ? null : Statuses.FirstOrDefault(s => s.Code == p.StatusCode);
        CustomerName = p?.CustomerName ?? "";
        CustomerCountry = p?.CustomerCountry ?? "";
        CustomerContact = p?.CustomerContact ?? "";
        _renameFolderTitle = "";
        OnPropertyChanged(nameof(RenameFolderTitle));
        ResetRename();
    }

    private void SaveDetails()
    {
        var p = Selected!.Row;
        var reg = Service();
        var r = reg.UpdateDetails(p.ProjectID, EditTitle, EditCustomer?.Id, _s.User.Account);
        if (r.IsSuccess && EditStatus is not null)
            r = reg.ChangeStatus(p.ProjectID, EditStatus.Code, _s.User.Account);
        Message = r.IsSuccess ? $"{p.ProjectNumber}: shranjeno. Ime mape ostane – za mapo uporabi »Preimenuj mapo«." : r.Error!.Message;
        Load();
    }

    private void SaveCustomer()
    {
        var p = Selected!.Row;
        var r = Service().UpdateCustomer(p.CustomerID!, CustomerName, CustomerCountry, CustomerContact, _s.User.Account);
        Message = r.IsSuccess ? $"Stranka »{CustomerName.Trim()}« shranjena (velja za vse njene projekte)." : r.Error!.Message;
        Load();
    }

    private void OpenFolder()
    {
        var folder = Service().ProjectFolder(Selected!.Row);
        if (folder is not null && System.IO.Directory.Exists(folder)) SettingsViewModel.OpenFolder(folder);
        else Message = $"Mapa projekta ne obstaja: {folder ?? "(ni zapisana)"}";
    }

    /// <summary>
    /// 03e (D31): zahteva Add-Inu v Inventorju, da aktivira projekt (preverjanje IPJ, zaprti dokumenti, Audit).
    /// Aplikacija Inventorja ne referencira in ga ne zaganja.
    /// </summary>
    private async Task OpenInInventor()
    {
        var p = Selected!.Row;
        IsBusy = true;
        Message = $"{p.ProjectNumber}: pošiljam zahtevo Inventorju …";
        try
        {
            var pipe = LocalPipe.InventorPipeName(_s.User.Account);
            var response = await LocalPipe.SendAsync(pipe, new PipeRequest(PipeCommands.ActivateProject, p.ProjectID),
                TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
            if (response is null)
            {
                Message = "Inventor ne teče ali Add-In SVAROX ni naložen. Zaženi Inventor 2027 in poskusi znova.";
                return;
            }
            if (response.Status == PipeStatus.NeedsConfirmation)
            {
                if (MessageBox.Show(response.Message, "Odpri v Inventorju", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                        MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    Message = $"{p.ProjectNumber}: aktivacija preklicana.";
                    return;
                }
                response = await LocalPipe.SendAsync(pipe, new PipeRequest(PipeCommands.ActivateProject, p.ProjectID, Force: true),
                    TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
                if (response is null)
                {
                    Message = "Inventor se ni odzval.";
                    return;
                }
            }
            Message = response.Message.Replace("\n\n", " ").Replace("\n", " ");
            if (response.Status != PipeStatus.Ok)
                MessageBox.Show(response.Message, "Odpri v Inventorju", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is System.IO.IOException or TimeoutException or OperationCanceledException or System.Text.Json.JsonException)
        {
            _s.Logger.Error(AppServices.Module, "OpenInInventor", ex.Message, ex);
            Message = $"Povezava z Inventorjem ni uspela: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Prikaže projekt (zahteva iz Inventorja ali argument --project): ponastavi filtre in ga izbere.</summary>
    public void ShowProject(string? projectId)
    {
        _search = "";
        OnPropertyChanged(nameof(Search));
        if (GroupFilters.Count > 0)
        {
            _groupFilter = GroupFilters[0]; _typeFilter = TypeFilters[0]; _statusFilter = StatusFilters[0];
            OnPropertyChanged(nameof(GroupFilter)); OnPropertyChanged(nameof(TypeFilter)); OnPropertyChanged(nameof(StatusFilter));
        }
        Load();
        if (projectId is not null)
        {
            Selected = Items.FirstOrDefault(i => i.Row.ProjectID == projectId);
            if (Selected is null) Message = "Aktivni projekt Inventorja ni v registru.";
        }
    }

    private void ResetRename()
    {
        RenameMessages.Clear();
        RenameOld = RenameNew = RenameIpj = "";
        CanRename = false;
    }

    private void PreviewRename()
    {
        ResetRename();
        var pv = Service().PreviewRename(Selected!.Row.ProjectID, RenameFolderTitle);
        RenameOld = pv.OldFolder ?? "";
        RenameNew = pv.NewFolder ?? "";
        RenameIpj = pv.NewIpj is null ? "(ostane)" : $"{System.IO.Path.GetFileName(pv.OldIpj)} → {System.IO.Path.GetFileName(pv.NewIpj)}";
        foreach (var e in pv.Errors) RenameMessages.Add(new(true, e.Message));
        foreach (var w in pv.Warnings) RenameMessages.Add(new(false, w));
        CanRename = pv.CanRename;
    }

    private void Rename()
    {
        var p = Selected!.Row;
        var confirm = MessageBox.Show(
            $"Preimenujem mapo projekta {p.ProjectNumber}?\n\n{RenameOld}\n→ {RenameNew}\n\nIPJ: {RenameIpj}\n\nInventor mora biti zaprt. Nič se ne briše.",
            "Preimenuj mapo", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        var r = Service().RenameFolder(p.ProjectID, RenameFolderTitle, _s.User.Account);
        if (r.IsSuccess)
            Message = $"Mapa preimenovana: {r.Value!.NewFolder}" + (r.Value.NewIpj is null ? "" : $"\nIPJ: {r.Value.NewIpj}")
                      + "\nV Inventorju projekt ponovno dodaj (Projects → Browse).";
        else
        {
            Message = r.Error!.Message;
            if (r.Error.Code == "PROJECT_RECOVERY_REQUIRED")
                MessageBox.Show(r.Error.Message, "Preimenuj mapo – potrebna je ročna obnova", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Load();
    }
}
