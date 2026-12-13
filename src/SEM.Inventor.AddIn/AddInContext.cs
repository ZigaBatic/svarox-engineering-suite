using System.Diagnostics;
using System.Text.Json;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;
using SEM.Projects;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Servisi Add-Ina: ista konfiguracija, log in baza kot v Engineering Managerju.
/// Add-In baze ne ustvarja in ne migrira (to naredi aplikacija ob zagonu) – samo bere.
/// </summary>
internal sealed class AddInContext
{
    public const string Module = "AddIn";
    public const string SettingsFileName = "addin.settings.json";
    public const string ApplicationExeName = "EngineeringManager.exe";

    private AddInContext(string addInDirectory, global::Inventor.Application inventor)
    {
        AddInDirectory = addInDirectory;
        Inventor = inventor;
        Locations = SemLocations.Default();
        User = UserIdentity.Current();
    }

    public string AddInDirectory { get; }
    public global::Inventor.Application Inventor { get; }
    public SemLocations Locations { get; }
    public UserIdentity User { get; }
    public SemConfiguration Configuration { get; private set; } = null!;
    public PathResolver Paths { get; private set; } = null!;
    public string? ConfigurationError { get; private set; }
    public FileLogger Logger { get; private set; } = null!;

    public string DefaultConfigFile => Path.Combine(AddInDirectory, "config", "default.json");

    public static string AssemblyDirectory => Path.GetDirectoryName(typeof(AddInContext).Assembly.Location)!;

    public static AddInContext Start(global::Inventor.Application inventor)
    {
        var context = new AddInContext(AssemblyDirectory, inventor);
        context.ReloadConfiguration();

        string logsDir;
        try { logsDir = context.Paths.ResolveKey("LogsRoot"); }
        catch (PathResolutionException) { logsDir = Path.Combine(context.Locations.LocalRoot, "Logs"); }
        context.Logger = new FileLogger(logsDir, context.User.Account, AppInfo.Version);
        if (context.ConfigurationError is not null)
            context.Logger.Error(Module, "Configuration", context.ConfigurationError);
        return context;
    }

    /// <summary>Konfiguracija se bere ob vsakem ukazu znova – uporabnik jo lahko spremeni v aplikaciji med delom.</summary>
    public void ReloadConfiguration()
    {
        try
        {
            Configuration = new ConfigurationLoader(DefaultConfigFile, Locations).Load();
            ConfigurationError = null;
        }
        catch (ConfigurationException ex) when (File.Exists(DefaultConfigFile))
        {
            ConfigurationError = ex.Message;
            var defaults = ConfigurationLoader.ReadObject(DefaultConfigFile)!;
            Configuration = new SemConfiguration(defaults, [new ConfigSource(ConfigLayer.Default, DefaultConfigFile, true)]);
        }
        Paths = new PathResolver(Configuration);
        try { ProfileError = AppInfo.ValidateProfile(AppInfo.Profile, Locations, DatabaseFile, Configuration.StorageRoot); }
        catch (Exception ex) when (ex is ConfigurationException or PathResolutionException) { ProfileError = null; }
    }

    /// <summary>Napaka testnega profila (D33) – pisanje v bazo je takrat onemogočeno.</summary>
    public string? ProfileError { get; private set; }

    public string DatabaseFile => PathResolver.ToNative(Paths.Expand(
        Configuration.GetString("DatabaseLocation") ?? throw new ConfigurationException("Ključ DatabaseLocation manjka.")));

    /// <summary>Register projektov samo za branje (D30: Add-In baze ne spreminja).</summary>
    public ProjectOpenService ProjectService() => new(Paths, new SqliteDatabaseProvider(DatabaseFile, readOnly: true));

    /// <summary>Baza za pisanje (faza 04: register dokumentov). Shema mora biti preverjena (DatabaseProbe) – Add-In ne migrira.</summary>
    public SqliteDatabaseProvider WritableDatabase() =>
        ProfileError is null ? new(DatabaseFile) : throw new InvalidOperationException(ProfileError);

    public SqliteAuditTrail AuditTrail()
    {
        var db = WritableDatabase();
        var userId = new UserRegistry(db).EnsureUser(User);
        return new SqliteAuditTrail(db, () => userId, Logger);
    }

    /// <summary>
    /// Zapis v Audit (samo dodajanje). Edino pisanje Add-Ina v bazo; shema mora biti preverjena (DatabaseProbe),
    /// Add-In ne migrira. Napaka zapisa ne ustavi Inventorja – gre v log.
    /// </summary>
    public void Audit(AuditEvent auditEvent)
    {
        try
        {
            AuditTrail().Record(auditEvent);
        }
        catch (Exception ex)
        {
            Logger.Error(Module, "Audit", $"Audit {auditEvent.Operation} ni zapisan.", ex);
        }
    }

    /// <summary>
    /// Pot do Engineering Managerja: 1) <c>addin.settings.json</c> (razvojna namestitev),
    /// 2) ista mapa kot Add-In, 3) nadrejena mapa (namestitveni paket, faza 08).
    /// </summary>
    public string? FindApplicationExe()
    {
        var settings = Path.Combine(AddInDirectory, SettingsFileName);
        if (File.Exists(settings))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(settings));
                if (doc.RootElement.TryGetProperty("EngineeringManagerExe", out var p) && p.GetString() is { Length: > 0 } exe)
                {
                    var full = Environment.ExpandEnvironmentVariables(exe);
                    if (File.Exists(full))
                        return full;
                    Logger.Warning(Module, "FindApplication", $"{SettingsFileName}: datoteka ne obstaja: {full}");
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException)
            {
                Logger.Warning(Module, "FindApplication", $"{SettingsFileName} ni berljiv: {ex.Message}");
            }
        }

        foreach (var dir in new[] { AddInDirectory, Path.GetDirectoryName(AddInDirectory) })
        {
            if (dir is null) continue;
            var candidate = Path.Combine(dir, ApplicationExeName);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    public static bool ApplicationRunning() =>
        Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ApplicationExeName)).Length > 0;

    /// <summary>Če log še ni na voljo, gre napaka v lokalno mapo Logs (nikoli izjema proti Inventorju).</summary>
    public static void LogStartupFailure(AddInContext? context, Exception ex)
    {
        try
        {
            if (context?.Logger is { } log)
            {
                log.Error(Module, "Activate", "Add-In se ni aktiviral.", ex);
                return;
            }
            var logger = new FileLogger(Path.Combine(SemLocations.Default().LocalRoot, "Logs"),
                UserIdentity.Current().Account, AppInfo.Version);
            logger.Error(Module, "Activate", "Add-In se ni aktiviral (pred zagonom loga).", ex);
        }
        catch
        {
            // Zadnja možnost: brez loga, Inventor mora delati naprej.
        }
    }
}
