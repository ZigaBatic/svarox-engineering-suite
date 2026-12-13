using System.IO;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;
using SEM.Storage;

namespace SEM.App;

/// <summary>
/// Sestava servisov ob zagonu. Vrstni red: konfiguracija → log → baza → uporabnik → audit.
/// Aplikacija se zažene tudi brez osnovne lokacije (StorageRoot) – takrat jo uporabnik nastavi v Nastavitvah.
/// </summary>
public sealed class AppServices
{
    public const string Module = "App";

    private AppServices(SemLocations locations, string defaultConfigFile)
    {
        Locations = locations;
        DefaultConfigFile = defaultConfigFile;
        User = UserIdentity.Current();
        Storage = new LocalFileStorage();
        ConfigStore = new ConfigurationStore(locations);
    }

    public SemLocations Locations { get; }
    public string DefaultConfigFile { get; }
    public UserIdentity User { get; }
    public IStorageProvider Storage { get; }
    public ConfigurationStore ConfigStore { get; }

    public SemConfiguration Configuration { get; private set; } = null!;
    public PathResolver Paths { get; private set; } = null!;
    public FileLogger Logger { get; private set; } = null!;
    public SqliteDatabaseProvider Database { get; private set; } = null!;
    public IAuditTrail Audit { get; private set; } = null!;
    public DatabaseQueries Queries { get; private set; } = null!;
    public string UserId { get; private set; } = "";
    public MigrationReport? LastMigration { get; private set; }
    public string? ConfigurationError { get; private set; }

    public static AppServices Start()
    {
        var exeDir = AppContext.BaseDirectory;
        var services = new AppServices(SemLocations.Default(), Path.Combine(exeDir, "config", "default.json"));
        services.ReloadConfiguration();

        // Log: iz konfiguracije, ob napaki privzeta lokalna mapa.
        string logsDir;
        try { logsDir = services.Paths.ResolveKey("LogsRoot"); }
        catch (PathResolutionException) { logsDir = Path.Combine(services.Locations.LocalRoot, "Logs"); }
        services.Logger = new FileLogger(logsDir, services.User.Account, AppInfo.Version);
        services.Logger.Info(Module, "Startup", $"Engineering Manager {AppInfo.Version} – zagon ({Environment.OSVersion}).");
        if (services.ConfigurationError is not null)
            services.Logger.Error(Module, "Configuration", services.ConfigurationError);

        var archived = services.Logger.Housekeep(services.Configuration.LogRetentionDays);
        if (archived.Count > 0)
            services.Logger.Info(Module, "LogHousekeeping", $"Arhiviranih logov: {archived.Count}.");

        // Baza: lokalni disk (%LOCALAPPDATA%), ni odvisna od StorageRoot.
        var dbFile = services.Paths.Expand(services.Configuration.GetString("DatabaseLocation")
                                           ?? throw new ConfigurationException("Ključ DatabaseLocation manjka."));
        var profileError = AppInfo.ValidateProfile(AppInfo.Profile, services.Locations, PathResolver.ToNative(dbFile), services.Configuration.StorageRoot);
        if (profileError is not null)
        {
            services.Logger.Error(Module, "Profile", profileError);
            throw new InvalidOperationException(profileError);
        }
        services.Database = new SqliteDatabaseProvider(PathResolver.ToNative(dbFile));
        var (report, userId) = new DatabaseInitializer(services.Database, services.Logger).Initialize(services.User);
        services.LastMigration = report;
        services.UserId = userId;
        services.Audit = new SqliteAuditTrail(services.Database, () => services.UserId, services.Logger);
        services.Queries = new DatabaseQueries(services.Database);

        services.Audit.Record(new AuditEvent(Module, "APP_START", "OK")
        {
            Details = new { AppInfo.Version, Schema = report.VersionAfter, Migrated = report.Applied.Select(m => $"{m.Version:0000}_{m.Name}").ToArray() },
        });
        return services;
    }

    /// <summary>Ponovno prebere vse plasti konfiguracije (npr. po spremembi StorageRoot).</summary>
    public void ReloadConfiguration()
    {
        try
        {
            Configuration = new ConfigurationLoader(DefaultConfigFile, Locations).Load();
            ConfigurationError = null;
        }
        catch (ConfigurationException ex) when (File.Exists(DefaultConfigFile))
        {
            // Pokvarjena lokalna/centralna plast: zaženi s privzetimi vrednostmi in jasno sporoči.
            ConfigurationError = ex.Message;
            var defaults = ConfigurationLoader.ReadObject(DefaultConfigFile)!;
            Configuration = new SemConfiguration(defaults, [new ConfigSource(ConfigLayer.Default, DefaultConfigFile, true)]);
        }
        Paths = new PathResolver(Configuration);
    }
}
