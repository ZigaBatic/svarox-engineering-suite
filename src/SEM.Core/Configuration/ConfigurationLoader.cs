using System.Text.Json;
using System.Text.Json.Nodes;
using SEM.Core.Paths;

namespace SEM.Core.Configuration;

/// <summary>
/// Prebere in združi plasti konfiguracije. Privzeta datoteka je obvezna, ostale ne.
/// Centralna datoteka je v knjižnici (StorageRoot), zato se jo poišče šele, ko je StorageRoot znan.
/// Nalagalnik ničesar ne zapisuje.
/// </summary>
public sealed class ConfigurationLoader(string defaultConfigFile, SemLocations locations, Func<string, string?>? environment = null)
{
    private static readonly JsonDocumentOptions JsonOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public SemConfiguration Load()
    {
        var sources = new List<ConfigSource>();

        var defaults = ReadObject(defaultConfigFile)
            ?? throw new ConfigurationException($"Privzeta konfiguracija ne obstaja: {defaultConfigFile}");
        sources.Add(new ConfigSource(ConfigLayer.Default, defaultConfigFile, true));

        var machine = ReadObject(locations.MachineConfigFile);
        var user = ReadObject(locations.UserConfigFile);

        // Za iskanje centralne datoteke: privzeto + računalnik (tam je StorageRoot).
        var preliminary = Merge((JsonObject)defaults.DeepClone(), machine);
        var centralPath = TryResolveCentral(preliminary);
        var central = centralPath is null ? null : ReadObject(centralPath);
        sources.Add(new ConfigSource(ConfigLayer.Central, centralPath, central is not null));
        sources.Add(new ConfigSource(ConfigLayer.Machine, locations.MachineConfigFile, machine is not null));
        sources.Add(new ConfigSource(ConfigLayer.User, locations.UserConfigFile, user is not null));

        var merged = defaults;
        Merge(merged, central);
        Merge(merged, machine);
        Merge(merged, user);

        return new SemConfiguration(merged, sources);
    }

    private string? TryResolveCentral(JsonObject preliminary)
    {
        var cfg = new SemConfiguration(preliminary, []);
        if (string.IsNullOrWhiteSpace(cfg.StorageRoot) || cfg.GetString("CentralConfigFile") is null)
            return null;
        try
        {
            return new PathResolver(cfg, environment).ResolveKey("CentralConfigFile");
        }
        catch (PathResolutionException)
        {
            return null;
        }
    }

    /// <summary>Prebere JSON objekt; vrne null, če datoteka ne obstaja. Neveljaven JSON je napaka.</summary>
    public static JsonObject? ReadObject(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: JsonOptions);
            return node as JsonObject ?? throw new ConfigurationException($"Konfiguracija ni JSON objekt: {path}");
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"Neveljaven JSON v {path}: {ex.Message}", ex);
        }
    }

    /// <summary>Globoko združevanje: objekti se združijo, ostale vrednosti (tudi null in tabele) se zamenjajo.</summary>
    public static JsonObject Merge(JsonObject target, JsonObject? overlay)
    {
        if (overlay is null) return target;
        foreach (var (key, value) in overlay)
        {
            if (value is JsonObject overlayObj && target[key] is JsonObject targetObj)
                Merge(targetObj, overlayObj);
            else
                target[key] = value?.DeepClone();
        }
        return target;
    }
}
