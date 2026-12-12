using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using SEM.Core.Configuration;
using SEM.Database;
using SEM.Domain.Projects;
using SEM.Projects;

namespace SEM.App.ViewModels;

/// <summary>
/// Uvoz obstoječega projekta (faza 02e): na mestu (samo register) ali z ureditvijo (suhi tek → ZIP → izvedba po potrditvi).
/// Vrsta in skupina izhajata iz številke.
/// </summary>
public sealed class ImportProjectViewModel : PageViewModel
{
    private readonly AppServices _s;
    private string _sourceFolder = "";
    private bool _reorganize = true;
    private string _projectNumber = "";
    private string _projectTitle = "";
    private CustomerOption? _selectedCustomer;
    private bool _isNewCustomer;
    private string _newCustomerName = "", _newCustomerCountry = "", _newCustomerContact = "";
    private string _folderTitle = "";
    private bool _addMissing = true, _createIpj = true;
    private string _kindInfo = "";
    private bool _isCustomer;
    private string _previewTarget = "", _previewIpj = "", _previewBackup = "";
    private bool _canImport, _isBusy;
    private string _result = "";
    private string? _importedFolder;

    public ImportProjectViewModel(AppServices services) : base("Uvoz projekta")
    {
        _s = services;
        BrowseCommand = new RelayCommand(Browse);
        PreviewCommand = new AsyncRelayCommand(PreviewAsync, () => !IsBusy);
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => CanImport && !IsBusy);
        OpenFolderCommand = new RelayCommand(() => SettingsViewModel.OpenFolder(_importedFolder!), () => _importedFolder is not null);
    }

    public ObservableCollection<CustomerOption> Customers { get; } = [];
    public ObservableCollection<string> Operations { get; } = [];
    public ObservableCollection<PreviewMessage> Messages { get; } = [];

    public IRelayCommand BrowseCommand { get; }
    public IAsyncRelayCommand PreviewCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }

    public string SourceFolder { get => _sourceFolder; set { if (SetProperty(ref _sourceFolder, value)) Changed(); } }
    public bool Reorganize { get => _reorganize; set { if (SetProperty(ref _reorganize, value)) { OnPropertyChanged(nameof(InPlace)); Changed(); } } }
    public bool InPlace { get => !_reorganize; set { if (value) Reorganize = false; } }
    public string ProjectNumber { get => _projectNumber; set { if (SetProperty(ref _projectNumber, value)) { UpdateKind(); Changed(); } } }
    public string ProjectTitle { get => _projectTitle; set { if (SetProperty(ref _projectTitle, value)) Changed(); } }
    public CustomerOption? SelectedCustomer { get => _selectedCustomer; set { if (SetProperty(ref _selectedCustomer, value)) Changed(); } }
    public bool IsNewCustomer { get => _isNewCustomer; set { if (SetProperty(ref _isNewCustomer, value)) Changed(); } }
    public string NewCustomerName { get => _newCustomerName; set { if (SetProperty(ref _newCustomerName, value)) Changed(); } }
    public string NewCustomerCountry { get => _newCustomerCountry; set { if (SetProperty(ref _newCustomerCountry, value)) Changed(); } }
    public string NewCustomerContact { get => _newCustomerContact; set { if (SetProperty(ref _newCustomerContact, value)) Changed(); } }
    public string FolderTitle { get => _folderTitle; set { if (SetProperty(ref _folderTitle, value)) Changed(); } }
    public bool AddMissing { get => _addMissing; set { if (SetProperty(ref _addMissing, value)) Changed(); } }
    public bool CreateIpj { get => _createIpj; set { if (SetProperty(ref _createIpj, value)) Changed(); } }

    public string KindInfo { get => _kindInfo; private set => SetProperty(ref _kindInfo, value); }
    public bool IsCustomer { get => _isCustomer; private set { if (SetProperty(ref _isCustomer, value)) OnPropertyChanged(nameof(IsDevelopment)); } }
    public bool IsDevelopment => !IsCustomer;
    public string PreviewTarget { get => _previewTarget; private set => SetProperty(ref _previewTarget, value); }
    public string PreviewIpj { get => _previewIpj; private set => SetProperty(ref _previewIpj, value); }
    public string PreviewBackup { get => _previewBackup; private set => SetProperty(ref _previewBackup, value); }
    public string Result { get => _result; private set => SetProperty(ref _result, value); }

    public bool CanImport
    {
        get => _canImport;
        private set { if (SetProperty(ref _canImport, value)) ImportCommand.NotifyCanExecuteChanged(); }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            PreviewCommand.NotifyCanExecuteChanged();
            ImportCommand.NotifyCanExecuteChanged();
        }
    }

    public override void OnActivated()
    {
        using var conn = _s.Database.OpenConnection();
        var id = SelectedCustomer?.Id;
        Customers.Clear();
        foreach (var c in new ProjectRepository().Customers(conn))
            Customers.Add(new(c.CustomerID, string.IsNullOrEmpty(c.Country) ? c.Name : $"{c.Name} ({c.Country})"));
        _selectedCustomer = Customers.FirstOrDefault(c => c.Id == id);
        OnPropertyChanged(nameof(SelectedCustomer));
        UpdateKind();
    }

    private void Changed()
    {
        // Vsaka sprememba zahteva nov suhi tek pred izvedbo.
        CanImport = false;
        Operations.Clear();
        Messages.Clear();
        PreviewTarget = PreviewIpj = PreviewBackup = "";
    }

    private void UpdateKind()
    {
        try
        {
            var parsed = NumberingRules.FromConfiguration(_s.Configuration).Parse(ProjectNumber.Trim());
            if (parsed.IsSuccess)
            {
                IsCustomer = parsed.Value.Kind == ProjectKind.Customer;
                KindInfo = $"{(IsCustomer ? "Strankin" : "Razvojni")} projekt, skupina {parsed.Value.GroupCode}";
            }
            else KindInfo = ProjectNumber.Length == 0 ? "Vpiši številko, npr. R30_0001 ali 30_0001." : parsed.Error!.Message;
        }
        catch (ConfigurationException ex) { KindInfo = ex.Message; }
    }

    private void Browse()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Izberi mapo obstoječega projekta (ali mapo skupine, v kateri projekt leži)" };
        if (Directory.Exists(SourceFolder)) dialog.InitialDirectory = SourceFolder;
        else if (_s.Configuration.StorageRoot is { } root) dialog.InitialDirectory = root;
        if (dialog.ShowDialog() == true) SourceFolder = dialog.FolderName;
    }

    private ProjectImportService Service() =>
        new(_s.Paths, NumberingRules.FromConfiguration(_s.Configuration), _s.Storage, _s.Database, _s.Audit,
            Path.Combine(_s.Locations.LocalRoot, "Backup"), _s.Logger);

    private ProjectImportRequest Request() => new(
        SourceFolder.Trim(), Reorganize ? ImportMode.Reorganize : ImportMode.InPlace, ProjectNumber.Trim(),
        Title: IsCustomer ? null : ProjectTitle,
        CustomerId: IsCustomer && !IsNewCustomer ? SelectedCustomer?.Id : null,
        NewCustomer: IsCustomer && IsNewCustomer ? new NewCustomer(NewCustomerName, NewCustomerCountry, NewCustomerContact) : null,
        FolderTitle: FolderTitle,
        AddMissingFromTemplate: AddMissing,
        CreateIpjIfMissing: CreateIpj);

    private async Task PreviewAsync()
    {
        Changed();
        IsBusy = true;
        try
        {
            var request = Request();
            var pv = await Task.Run(() => Service().Preview(request));
            PreviewTarget = pv.ProjectFolder ?? "";
            PreviewIpj = pv.IpjFile ?? "(brez IPJ)";
            PreviewBackup = pv.BackupFile ?? (request.Mode == ImportMode.InPlace ? "(ni potrebna – datoteke se ne spreminjajo)" : "");
            foreach (var o in pv.Operations) Operations.Add(o.Description);
            foreach (var e in pv.Errors) Messages.Add(new(true, e.Message));
            foreach (var w in pv.Warnings) Messages.Add(new(false, w));
            CanImport = pv.CanImport;
        }
        catch (ConfigurationException ex) { Messages.Add(new(true, ex.Message)); }
        finally { IsBusy = false; }
    }

    private async Task ImportAsync()
    {
        var mode = Reorganize ? $"UREDITEV ({Operations.Count} operacij, pred tem ZIP varnostna kopija)" : "vpis v register (datoteke ostanejo nespremenjene)";
        var confirm = MessageBox.Show(
            $"Uvozim projekt {ProjectNumber.Trim()}?\n\nNačin: {mode}\nCilj: {PreviewTarget}\nIPJ: {PreviewIpj}\n\nInventor mora biti zaprt. Nič se ne briše.",
            "Uvoz projekta", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        IsBusy = true;
        try
        {
            var request = Request();
            var r = await Task.Run(() => Service().Import(request, _s.User.Account));
            if (r.IsSuccess)
            {
                var p = r.Value!;
                _importedFolder = p.ProjectFolder;
                Result = $"Projekt {p.Number} »{p.Title}« je uvožen.\nMapa: {p.ProjectFolder}\nIPJ: {p.IpjFile ?? "(brez)"}\nOperacij: {p.Operations}"
                         + (p.BackupFile is null ? "" : $"\nVarnostna kopija: {p.BackupFile}")
                         + (p.CustomerCreated ? "\nNova stranka je dodana v register." : "")
                         + (p.Operations > 0 ? "\nV Inventorju dodaj IPJ (Projects → Browse) in odpri glavni sestav – preveri reference." : "");
                Changed();
            }
            else
            {
                _importedFolder = null;
                Result = $"Projekt NI uvožen.\n{r.Error!.Message}";
                if (r.Error.Code == "PROJECT_RECOVERY_REQUIRED")
                    MessageBox.Show(r.Error.Message, "Uvoz projekta – potrebna je ročna obnova", MessageBoxButton.OK, MessageBoxImage.Warning);
                CanImport = false;
            }
        }
        finally
        {
            IsBusy = false;
            OpenFolderCommand.NotifyCanExecuteChanged();
            OnActivated();
        }
    }
}
