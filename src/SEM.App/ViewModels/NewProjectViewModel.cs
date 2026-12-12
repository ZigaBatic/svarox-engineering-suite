using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using SEM.Core.Configuration;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;

namespace SEM.App.ViewModels;

public sealed record GroupOption(string Code, string Display);
public sealed record CustomerOption(string Id, string Display);
public sealed record PreviewMessage(bool IsError, string Text);

/// <summary>
/// New Project Wizard (faza 02c): vrsta → skupina → naziv ali stranka → ime mape → predogled → ustvari.
/// Številka v predogledu je samo predlog; prava se dodeli ob ustvarjanju (ARCHITECTURE §5).
/// </summary>
public sealed class NewProjectViewModel : PageViewModel
{
    private readonly AppServices _s;
    private readonly DispatcherTimer _previewTimer;
    private bool _isCustomer;
    private GroupOption? _selectedGroup;
    private string _title = "";
    private CustomerOption? _selectedCustomer;
    private bool _isNewCustomer;
    private string _newCustomerName = "", _newCustomerCountry = "", _newCustomerContact = "";
    private string _folderTitle = "";
    private string _previewNumber = "", _previewFolder = "", _previewPath = "", _previewIpj = "", _previewTemplate = "";
    private string _autoFolderTitle = "";
    private bool _canCreate;
    private string _result = "";
    private string? _createdFolder;

    public NewProjectViewModel(AppServices services) : base("Nov projekt")
    {
        _s = services;
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); UpdatePreview(); };
        CreateCommand = new RelayCommand(Create, () => CanCreate);
        OpenCreatedFolderCommand = new RelayCommand(() => SettingsViewModel.OpenFolder(_createdFolder!), () => _createdFolder is not null);
        ClearFolderTitleCommand = new RelayCommand(() => FolderTitle = "");
    }

    public ObservableCollection<GroupOption> Groups { get; } = [];
    public ObservableCollection<CustomerOption> Customers { get; } = [];
    public ObservableCollection<PreviewMessage> Messages { get; } = [];

    public IRelayCommand CreateCommand { get; }
    public IRelayCommand OpenCreatedFolderCommand { get; }
    public IRelayCommand ClearFolderTitleCommand { get; }

    public bool IsDevelopment
    {
        get => !_isCustomer;
        set { if (value) IsCustomer = false; }
    }

    public bool IsCustomer
    {
        get => _isCustomer;
        set
        {
            if (!SetProperty(ref _isCustomer, value)) return;
            OnPropertyChanged(nameof(IsDevelopment));
            Changed();
        }
    }

    public GroupOption? SelectedGroup { get => _selectedGroup; set { if (SetProperty(ref _selectedGroup, value)) Changed(); } }
    public string ProjectTitle { get => _title; set { if (SetProperty(ref _title, value)) Changed(); } }
    public CustomerOption? SelectedCustomer { get => _selectedCustomer; set { if (SetProperty(ref _selectedCustomer, value)) Changed(); } }
    public bool IsNewCustomer { get => _isNewCustomer; set { if (SetProperty(ref _isNewCustomer, value)) Changed(); } }
    public string NewCustomerName { get => _newCustomerName; set { if (SetProperty(ref _newCustomerName, value)) Changed(); } }
    public string NewCustomerCountry { get => _newCustomerCountry; set { if (SetProperty(ref _newCustomerCountry, value)) Changed(); } }
    public string NewCustomerContact { get => _newCustomerContact; set { if (SetProperty(ref _newCustomerContact, value)) Changed(); } }

    /// <summary>Ročno skrajšan zapis naziva v imenu mape (D25); prazno = samodejno iz naziva.</summary>
    public string FolderTitle { get => _folderTitle; set { if (SetProperty(ref _folderTitle, value)) Changed(); } }

    public string AutoFolderTitle { get => _autoFolderTitle; private set => SetProperty(ref _autoFolderTitle, value); }
    public string PreviewNumber { get => _previewNumber; private set => SetProperty(ref _previewNumber, value); }
    public string PreviewFolder { get => _previewFolder; private set => SetProperty(ref _previewFolder, value); }
    public string PreviewPath { get => _previewPath; private set => SetProperty(ref _previewPath, value); }
    public string PreviewIpj { get => _previewIpj; private set => SetProperty(ref _previewIpj, value); }
    public string PreviewTemplate { get => _previewTemplate; private set => SetProperty(ref _previewTemplate, value); }
    public string Result { get => _result; private set => SetProperty(ref _result, value); }

    public bool CanCreate
    {
        get => _canCreate;
        private set { if (SetProperty(ref _canCreate, value)) CreateCommand.NotifyCanExecuteChanged(); }
    }

    public override void OnActivated()
    {
        LoadLists();
        UpdatePreview();
    }

    private void LoadLists()
    {
        using var conn = _s.Database.OpenConnection();
        var repo = new ProjectRepository();

        var group = SelectedGroup?.Code;
        Groups.Clear();
        foreach (var g in repo.Groups(conn))
            Groups.Add(new(g.GroupCode, $"{g.GroupCode} – {g.Name_SLO}  ({g.FolderName})"));
        _selectedGroup = Groups.FirstOrDefault(g => g.Code == group);
        OnPropertyChanged(nameof(SelectedGroup));

        var customer = SelectedCustomer?.Id;
        Customers.Clear();
        foreach (var c in repo.Customers(conn))
            Customers.Add(new(c.CustomerID, string.IsNullOrEmpty(c.Country) ? c.Name : $"{c.Name} ({c.Country})"));
        _selectedCustomer = Customers.FirstOrDefault(c => c.Id == customer);
        OnPropertyChanged(nameof(SelectedCustomer));
        if (Customers.Count == 0 && !_isNewCustomer)
        {
            _isNewCustomer = true;
            OnPropertyChanged(nameof(IsNewCustomer));
        }
    }

    private void Changed()
    {
        CanCreate = false;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private ProjectCreationService NewService() =>
        new(_s.Paths, NumberingRules.FromConfiguration(_s.Configuration), _s.Storage, _s.Database, _s.Audit, _s.Logger);

    private ProjectCreationRequest BuildRequest() => IsCustomer
        ? IsNewCustomer
            ? new(ProjectKind.Customer, SelectedGroup?.Code ?? "", NewCustomer: new NewCustomer(NewCustomerName, NewCustomerCountry, NewCustomerContact), FolderTitle: FolderTitle)
            : new(ProjectKind.Customer, SelectedGroup?.Code ?? "", CustomerId: SelectedCustomer?.Id, FolderTitle: FolderTitle)
        : new(ProjectKind.Development, SelectedGroup?.Code ?? "", Title: ProjectTitle, FolderTitle: FolderTitle);

    private void UpdatePreview()
    {
        Messages.Clear();
        PreviewNumber = PreviewFolder = PreviewPath = PreviewIpj = PreviewTemplate = AutoFolderTitle = "";
        CanCreate = false;

        var titleForFolder = IsCustomer ? (IsNewCustomer ? NewCustomerName : SelectedCustomer is null ? "" : CustomerName(SelectedCustomer.Id)) : ProjectTitle;
        if (!string.IsNullOrWhiteSpace(titleForFolder))
        {
            var auto = FolderNameSanitizer.Sanitize(titleForFolder);
            AutoFolderTitle = auto.IsSuccess ? auto.Value! : "";
        }

        if (SelectedGroup is null)
        {
            Messages.Add(new(true, "Izberi projektno skupino."));
            return;
        }

        try
        {
            var preview = NewService().Preview(BuildRequest());
            PreviewNumber = preview.Number is { } n ? $"{n}  (predlog – dokončna številka se dodeli ob ustvarjanju)" : "";
            PreviewFolder = preview.FolderName ?? "";
            PreviewPath = preview.ProjectFolder ?? "";
            PreviewIpj = preview.IpjFile ?? "";
            PreviewTemplate = preview.TemplateVersion is null ? "" : $"v{preview.TemplateVersion}";
            foreach (var e in preview.Errors) Messages.Add(new(true, e.Message));
            foreach (var w in preview.Warnings) Messages.Add(new(false, w));
            CanCreate = preview.CanCreate;
        }
        catch (ConfigurationException ex)
        {
            Messages.Add(new(true, $"Napaka v nastavitvah številčenja: {ex.Message}"));
        }
    }

    private string CustomerName(string id)
    {
        using var conn = _s.Database.OpenConnection();
        return new ProjectRepository().FindCustomer(conn, id)?.Name ?? "";
    }

    private void Create()
    {
        UpdatePreview();
        if (!CanCreate) return;
        var kind = IsCustomer ? "strankin" : "razvojni";
        var confirm = MessageBox.Show(
            $"Ustvarim {kind} projekt?\n\nMapa: {PreviewPath}\nIPJ: {PreviewIpj}\nPredloga: {PreviewTemplate}\n\nŠtevilka se dodeli ob ustvarjanju.",
            "Nov projekt", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        var result = NewService().Create(BuildRequest(), _s.User.Account);
        if (result.IsFailure)
        {
            Result = $"Projekt NI ustvarjen.\n{result.Error!.Message}";
            _createdFolder = null;
            if (result.Error.Code == "PROJECT_RECOVERY_REQUIRED")
                MessageBox.Show(result.Error.Message, "Nov projekt – potrebna je ročna obnova", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            var p = result.Value!;
            _createdFolder = p.ProjectFolder;
            Result = $"Projekt {p.Number} »{p.Title}« je ustvarjen.\nMapa: {p.ProjectFolder}\nIPJ: {p.IpjFile}\nPredloga: v{p.TemplateVersion}"
                     + (p.CustomerCreated ? "\nNova stranka je dodana v register." : "")
                     + (p.GroupFolderCreated ? "\nMapa skupine je bila ustvarjena." : "");
            ProjectTitle = NewCustomerName = NewCustomerCountry = NewCustomerContact = FolderTitle = "";
            IsNewCustomer = false;
            LoadLists();
            if (p.CustomerId is not null) SelectedCustomer = Customers.FirstOrDefault(c => c.Id == p.CustomerId);
        }
        OpenCreatedFolderCommand.NotifyCanExecuteChanged();
        UpdatePreview();
    }
}
