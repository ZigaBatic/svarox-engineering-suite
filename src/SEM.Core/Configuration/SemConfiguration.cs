using System.Text.Json.Nodes;

namespace SEM.Core.Configuration;

public enum ConfigLayer { Default, Central, Machine, User }

/// <summary>Ena plast konfiguracije: od kod je prebrana in ali datoteka obstaja.</summary>
public sealed record ConfigSource(ConfigLayer Layer, string? Path, bool Loaded);

public sealed class ConfigurationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Združena konfiguracija (uporabnik &gt; računalnik &gt; centralno &gt; privzeto).
/// Dostop s ključem v obliki "Numbering.ProjectNumberPattern".
/// </summary>
public sealed class SemConfiguration
{
    public SemConfiguration(JsonObject root, IReadOnlyList<ConfigSource> sources)
    {
        Root = root;
        Sources = sources;
    }

    public JsonObject Root { get; }
    public IReadOnlyList<ConfigSource> Sources { get; }

    public string? StorageRoot => GetString("StorageRoot");
    public int LogRetentionDays => GetInt("LogRetentionDays") ?? 30;

    public JsonNode? GetNode(string key)
    {
        JsonNode? node = Root;
        foreach (var part in key.Split('.'))
        {
            if (node is not JsonObject obj || !obj.TryGetPropertyValue(part, out node))
                return null;
        }
        return node;
    }

    public string? GetString(string key)
    {
        var node = GetNode(key);
        return node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }

    public int? GetInt(string key)
    {
        var node = GetNode(key);
        return node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    }

    public IReadOnlyList<string> GetStringList(string key) =>
        GetNode(key) is JsonArray arr
            ? arr.OfType<JsonValue>().Select(x => x.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList()
            : [];

    /// <summary>Vsi string ključi najvišje ravni (za PathResolver).</summary>
    public IReadOnlyDictionary<string, string?> TopLevelStrings()
    {
        var d = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (k, v) in Root)
        {
            if (v is null) d[k] = null;
            else if (v is JsonValue jv && jv.TryGetValue<string>(out var s)) d[k] = s;
        }
        return d;
    }
}
