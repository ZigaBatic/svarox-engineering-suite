using System.Reflection;

namespace SEM.Core;

/// <summary>Osnovni podatki o programu (verzija gre v vsako vrstico loga).</summary>
public static class AppInfo
{
    public const string Company = "SVAROX";
    public const string Product = "Engineering Suite";

    /// <summary>Okoljska spremenljivka profila (D33). Prazno = običajni profil, »Test« = testni profil.</summary>
    public const string ProfileVariable = "SVAROX_SEM_PROFILE";

    /// <summary>Datoteka v korenu testnega StorageRoot – brez nje testni profil ne dela (zaščita pred pravimi podatki).</summary>
    public const string TestRootMarker = "SVAROX_TEST_ROOT.txt";

    /// <summary>Ime profila ali null. Dovoljene so samo črke (gre v imena map, pipe-ov in mutexa).</summary>
    public static string? Profile { get; } = ReadProfile(Environment.GetEnvironmentVariable(ProfileVariable));

    public static bool IsTestProfile => Profile is not null;

    /// <summary>Ime lokalne mape: »Engineering Suite« ali »Engineering Suite (Test)«.</summary>
    public static string ProductFolder => Profile is null ? Product : $"{Product} ({Profile})";

    public static string? ReadProfile(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (!v.All(char.IsAsciiLetter))
            throw new InvalidOperationException($"Neveljaven profil »{v}« v {ProfileVariable} (dovoljene so samo črke).");
        return char.ToUpperInvariant(v[0]) + v[1..].ToLowerInvariant();
    }

    /// <summary>
    /// Zaščita testnega profila (D33): baza mora biti v lokalni mapi profila, StorageRoot (če je nastavljen) mora
    /// vsebovati oznako <see cref="TestRootMarker"/>. Vrne napako ali null.
    /// </summary>
    public static string? ValidateProfile(string? profile, SemLocations locations, string databaseFile, string? storageRoot)
    {
        if (profile is null) return null;
        var local = Path.GetFullPath(locations.LocalRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(databaseFile).StartsWith(local, StringComparison.OrdinalIgnoreCase))
            return $"Profil {profile}: baza {databaseFile} ni v mapi profila {locations.LocalRoot}.";
        if (!string.IsNullOrWhiteSpace(storageRoot) && !File.Exists(Path.Combine(storageRoot, TestRootMarker)))
            return $"Profil {profile}: StorageRoot {storageRoot} nima oznake {TestRootMarker} – testni profil ne sme delati s pravimi podatki.";
        return null;
    }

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
/// Lokalne mape uporabnika (%LOCALAPPDATA%\SVAROX\Engineering Suite, v testnem profilu »Engineering Suite (Test)« – D33). Konstruktor sprejme
/// koren, da testi delajo v začasni mapi in ne posegajo v resnične nastavitve.
/// </summary>
public sealed class SemLocations
{
    public SemLocations(string localRoot) => LocalRoot = Path.GetFullPath(localRoot);

    public static SemLocations Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        AppInfo.Company, AppInfo.ProductFolder));

    public string LocalRoot { get; }
    public string ConfigurationDir => Path.Combine(LocalRoot, "Configuration");
    public string MachineConfigFile => Path.Combine(ConfigurationDir, "machine.json");
    public string UserConfigFile => Path.Combine(ConfigurationDir, "user.json");
    public string ConfigBackupDir => Path.Combine(ConfigurationDir, "Backup");
}
