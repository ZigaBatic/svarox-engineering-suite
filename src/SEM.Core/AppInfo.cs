using System.Reflection;

namespace SEM.Core;

/// <summary>Osnovni podatki o programu (verzija gre v vsako vrstico loga).</summary>
public static class AppInfo
{
    public const string Company = "SVAROX";
    public const string Product = "Engineering Suite";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? "0.0.0";
}

/// <summary>Trenutni Windows uporabnik (lokalna identifikacija – SRS 24).</summary>
public sealed record UserIdentity(string Account, string DisplayName)
{
    public static UserIdentity Current()
    {
        var domain = Environment.UserDomainName;
        var name = Environment.UserName;
        var account = string.IsNullOrWhiteSpace(domain) || string.Equals(domain, name, StringComparison.OrdinalIgnoreCase)
            ? name
            : $"{domain}\\{name}";
        return new UserIdentity(account, name);
    }
}

/// <summary>
/// Lokalne mape uporabnika (%LOCALAPPDATA%\SVAROX\Engineering Suite). Konstruktor sprejme
/// koren, da testi delajo v začasni mapi in ne posegajo v resnične nastavitve.
/// </summary>
public sealed class SemLocations
{
    public SemLocations(string localRoot) => LocalRoot = Path.GetFullPath(localRoot);

    public static SemLocations Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        AppInfo.Company, AppInfo.Product));

    public string LocalRoot { get; }
    public string ConfigurationDir => Path.Combine(LocalRoot, "Configuration");
    public string MachineConfigFile => Path.Combine(ConfigurationDir, "machine.json");
    public string UserConfigFile => Path.Combine(ConfigurationDir, "user.json");
    public string ConfigBackupDir => Path.Combine(ConfigurationDir, "Backup");
}
