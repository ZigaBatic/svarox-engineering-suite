using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Diagnostics;
using SEM.Logging;
using SEM.Projects.Templates;
using SEM.Storage;

namespace SEM.App.ViewModels;

/// <summary>Stran v levem meniju.</summary>
public abstract class PageViewModel(string title) : ObservableObject
{
    public string Title { get; } = title;
    public virtual void OnActivated() { }
}

public sealed class MainViewModel : ObservableObject
{
    private PageViewModel _selectedPage;
    private readonly AppServices _services;

    public MainViewModel(AppServices services)
    {
        _services = services;
        Overview = new OverviewViewModel(services);
        Settings = new SettingsViewModel(services);
        Projects = new ProjectsViewModel(services);
        Documents = new DocumentsViewModel(services);
        Library = new LibraryViewModel(services);
        Calculators = new CalculatorsViewModel(services);
        NewProject = new NewProjectViewModel(services);
        ImportProject = new ImportProjectViewModel(services);
        Diagnostics = new DiagnosticsViewModel(services);
        Log = new LogViewModel(services);
        Pages = [Overview, Projects, Documents, Library, Calculators, NewProject, ImportProject, Settings, Diagnostics, Log];

        // Brez osnovne lokacije uporabnika takoj usmerimo v Nastavitve.
        _selectedPage = string.IsNullOrWhiteSpace(services.Configuration.StorageRoot) ? Settings : Overview;
        _selectedPage.OnActivated();
        Settings.StorageRootChanged += () => { Overview.Refresh(); Diagnostics.Refresh(); };
    }

    public string WindowTitle => $"SVAROX Engineering Manager {AppInfo.Version}" + (AppInfo.Profile is null ? "" : $"   –   PROFIL {AppInfo.Profile.ToUpperInvariant()}");
    public OverviewViewModel Overview { get; }
    public SettingsViewModel Settings { get; }
    public NewProjectViewModel NewProject { get; }
    public ProjectsViewModel Projects { get; }
    public DocumentsViewModel Documents { get; }
    public LibraryViewModel Library { get; }
    public CalculatorsViewModel Calculators { get; }
    public ImportProjectViewModel ImportProject { get; }
    public DiagnosticsViewModel Diagnostics { get; }
    public LogViewModel Log { get; }
    public ObservableCollection<PageViewModel> Pages { get; }

    /// <summary>Stran Projekti z izbranim projektom (03e: gumb v Inventorju, argument --project).</summary>
    public void ShowProject(string? projectId)
    {
        if (string.IsNullOrWhiteSpace(_services.Configuration.StorageRoot)) return; // brez osnovne lokacije ostane Nastavitve
        _selectedPage = Projects;
        OnPropertyChanged(nameof(SelectedPage));
        Projects.ShowProject(projectId);
    }

    public PageViewModel SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (value is not null && SetProperty(ref _selectedPage, value))
                value.OnActivated();
        }
    }
}

public sealed record InfoRow(string Name, string Value);

public sealed class OverviewViewModel : PageViewModel
{
    private readonly AppServices _s;

    public OverviewViewModel(AppServices services) : base("Pregled")
    {
        _s = services;
        Refresh();
    }

    public ObservableCollection<InfoRow> Rows { get; } = [];
    public ObservableCollection<InfoRow> Groups { get; } = [];
    public ObservableCollection<InfoRow> ConfigSources { get; } = [];

    public override void OnActivated() => Refresh();

    public void Refresh()
    {
        Rows.Clear();
        Rows.Add(new("Verzija", AppInfo.Version));
        Rows.Add(new("Uporabnik", _s.User.Account));
        Rows.Add(new("Osnovna lokacija", _s.Configuration.StorageRoot ?? "(ni nastavljena)"));
        Rows.Add(new("Baza", _s.Database.Describe()));
        Rows.Add(new("Shema baze", $"v{_s.LastMigration?.VersionAfter:0000}"));
        Rows.Add(new("Log", _s.Logger.CurrentFile));
        if (_s.ConfigurationError is not null)
            Rows.Add(new("Napaka konfiguracije", _s.ConfigurationError));

        Groups.Clear();
        foreach (var (code, name, folder) in _s.Queries.ProjectGroups())
            Groups.Add(new($"{code} – {name}", folder));

        ConfigSources.Clear();
        foreach (var src in _s.Configuration.Sources)
            ConfigSources.Add(new(src.Layer.ToString(), $"{(src.Loaded ? "✓" : "–")}  {src.Path ?? "(ni določena)"}"));
    }
}

public sealed class SettingsViewModel : PageViewModel
{
    private readonly AppServices _s;
    private string _newStorageRoot;
    private string _status = "";

    public SettingsViewModel(AppServices services) : base("Nastavitve")
    {
        _s = services;
        _newStorageRoot = services.Configuration.StorageRoot ?? "";
        BrowseCommand = new RelayCommand(Browse);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync);
        OpenConfigFolderCommand = new RelayCommand(() => OpenFolder(_s.Locations.ConfigurationDir));
    }

    public event Action? StorageRootChanged;

    public string CurrentStorageRoot => _s.Configuration.StorageRoot ?? "(ni nastavljena)";
    public bool IsStorageRootMissing => string.IsNullOrWhiteSpace(_s.Configuration.StorageRoot);

    public string NewStorageRoot
    {
        get => _newStorageRoot;
        set => SetProperty(ref _newStorageRoot, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string MachineConfigFile => _s.Locations.MachineConfigFile;

    public IRelayCommand BrowseCommand { get; }
    public IAsyncRelayCommand ApplyCommand { get; }
    public IRelayCommand OpenConfigFolderCommand { get; }

    private void Browse()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Izberi osnovno lokacijo (mapa, ki vsebuje 01_Projekti in 02_Knjižnica)",
        };
        if (Directory.Exists(NewStorageRoot)) dialog.InitialDirectory = NewStorageRoot;
        if (dialog.ShowDialog() == true) NewStorageRoot = dialog.FolderName;
    }

    private async Task ApplyAsync()
    {
        using var op = _s.Logger.BeginOperation(AppServices.Module, "ChangeStorageRoot");
        var result = new StorageRootService(_s.ConfigStore, _s.Storage).Change(NewStorageRoot, _s.Configuration);
        if (result.IsFailure)
        {
            Status = result.Error!.Message;
            op.Fail(result.ToString());
            _s.Audit.Record(new AuditEvent(AppServices.Module, "STORAGE_ROOT_CHANGE", "FAILED") { Details = new { NewStorageRoot, result.Error } });
            return;
        }

        var change = result.Value!;
        _s.ReloadConfiguration();

        // Relink: ali so registrirane datoteke dosegljive na novi lokaciji (samo branje).
        var relink = await new RelinkChecker(_s.Storage, _s.Paths).CheckAsync(_s.Queries.RegisteredFiles(), verifyChecksums: false);

        _s.Audit.Record(new AuditEvent(AppServices.Module, "STORAGE_ROOT_CHANGE", "OK")
        {
            Details = new { change.OldRoot, change.NewRoot, change.MachineConfigBackup, change.Warnings, RelinkChecked = relink.Checked, RelinkIssues = relink.Issues.Count },
        });

        var lines = new List<string> { $"Osnovna lokacija nastavljena: {change.NewRoot}" };
        if (change.MachineConfigBackup is not null) lines.Add($"Varnostna kopija nastavitev: {change.MachineConfigBackup}");
        lines.AddRange(change.Warnings.Select(w => "Opozorilo – " + w));
        lines.Add($"Preverjenih registriranih datotek: {relink.Checked}, težav: {relink.Issues.Count}.");
        lines.AddRange(relink.Issues.Take(20).Select(i => $"{i.Kind}: {i.File.RootKey}/{i.File.RelativePath}"));
        Status = string.Join(Environment.NewLine, lines);
        op.Complete($"{change.OldRoot ?? "(prazno)"} → {change.NewRoot}; opozoril {change.Warnings.Count}; relink težav {relink.Issues.Count}.");

        OnPropertyChanged(nameof(CurrentStorageRoot));
        OnPropertyChanged(nameof(IsStorageRootMissing));
        StorageRootChanged?.Invoke();
    }

    internal static void OpenFolder(string folder)
    {
        if (Directory.Exists(folder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }
}

public sealed class DiagnosticsViewModel : PageViewModel
{
    private readonly AppServices _s;

    public DiagnosticsViewModel(AppServices services) : base("Diagnostika")
    {
        _s = services;
        RefreshCommand = new RelayCommand(Refresh);
    }

    public ObservableCollection<DiagnosticItem> Items { get; } = [];
    public IRelayCommand RefreshCommand { get; }

    public override void OnActivated() => Refresh();

    public void Refresh()
    {
        Items.Clear();
        foreach (var item in new StartupValidator(_s.Configuration, _s.Paths).Run())
            Items.Add(item);

        // Projektna predloga (D26, D27) – samo branje; verzija se vpiše v register ob prvem novem projektu.
        try
        {
            using var conn = _s.Database.OpenConnection();
            foreach (var item in new ProjectTemplateService(_s.Paths).Inspect(conn).Checks)
                Items.Add(item with { Check = "Predloga: " + item.Check });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Items.Add(new DiagnosticItem(DiagnosticSeverity.Error, "Predloga", ex.Message));
            _s.Logger.Error(AppServices.Module, "Diagnostics", "Branje projektne predloge ni uspelo.", ex);
        }
        var errors = Items.Count(i => i.Severity == DiagnosticSeverity.Error);
        var warnings = Items.Count(i => i.Severity == DiagnosticSeverity.Warning);
        _s.Logger.Info(AppServices.Module, "Diagnostics", $"Preverjanj: {Items.Count}, napak: {errors}, opozoril: {warnings}.");
    }
}

public sealed class LogViewModel : PageViewModel
{
    private readonly AppServices _s;

    public LogViewModel(AppServices services) : base("Log")
    {
        _s = services;
        RefreshCommand = new RelayCommand(Refresh);
        OpenFolderCommand = new RelayCommand(() => SettingsViewModel.OpenFolder(_s.Logger.LogsDirectory));
    }

    public ObservableCollection<string> Lines { get; } = [];
    public ObservableCollection<string> AuditLines { get; } = [];
    public IRelayCommand RefreshCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public string LogFile => _s.Logger.CurrentFile;

    public override void OnActivated() => Refresh();

    public void Refresh()
    {
        Lines.Clear();
        foreach (var line in _s.Logger.ReadTail(500).Reverse())
            Lines.Add(line);
        AuditLines.Clear();
        foreach (var a in _s.Queries.RecentAuditEvents(100))
            AuditLines.Add($"{a.OccurredAt} | {a.WindowsAccount ?? "-"} | {a.Module} | {a.Operation} | {a.Result} | {a.DetailsJson}");
    }
}
