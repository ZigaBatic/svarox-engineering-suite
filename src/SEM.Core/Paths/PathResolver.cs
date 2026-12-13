using System.Text.RegularExpressions;
using SEM.Core.Configuration;

namespace SEM.Core.Paths;

public sealed class PathResolutionException(string message) : Exception(message);

/// <summary>Registrirana datoteka: koren iz konfiguracije + relativna pot (kot v bazi).</summary>
public sealed record RegisteredFile(string RootKey, string RelativePath, string? Sha256);

/// <summary>
/// Razrešuje poti iz konfiguracije: {Ključ} (tudi gnezdeno), %OKOLJSKE% spremenljivke in
/// relativne poti glede na StorageRoot. V bazo se zapisuje RootKey + RelativePath (ločilo '/').
/// </summary>
public sealed partial class PathResolver
{
    public const string StorageRootKey = "StorageRoot";
    private const int MaxDepth = 16;

    private readonly IReadOnlyDictionary<string, string?> _keys;
    private readonly Func<string, string?> _environment;

    public PathResolver(SemConfiguration configuration, Func<string, string?>? environment = null)
        : this(configuration.TopLevelStrings(), environment) { }

    public PathResolver(IReadOnlyDictionary<string, string?> keys, Func<string, string?>? environment = null)
    {
        _keys = keys;
        _environment = environment ?? DefaultEnvironment;
    }

    /// <summary>Primerjava poti: na Windows ne loči velikih/malih črk.</summary>
    public static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9_]*)\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"%([A-Za-z_][A-Za-z0-9_()]*)%")]
    private static partial Regex EnvironmentRegex();

    /// <summary>%LOCALAPPDATA% in %APPDATA% delujeta tudi izven Windows (testi); %SEM_LOCALROOT% = lokalna mapa profila (D33).</summary>
    public static string? DefaultEnvironment(string name) => name.ToUpperInvariant() switch
    {
        "LOCALAPPDATA" => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "SEM_LOCALROOT" => SemLocations.Default().LocalRoot,
        "APPDATA" => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        _ => Environment.GetEnvironmentVariable(name),
    };

    public bool HasKey(string key) => _keys.ContainsKey(key);

    /// <summary>Zamenja {Ključ} in %SPREMENLJIVKA% v predlogi. Ne doda StorageRoot.</summary>
    public string Expand(string template, IReadOnlyDictionary<string, string>? variables = null)
    {
        var result = template;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            var before = result;
            result = PlaceholderRegex().Replace(result, m =>
            {
                var name = m.Groups[1].Value;
                if (variables is not null && variables.TryGetValue(name, out var v)) return v;
                if (_keys.TryGetValue(name, out var k))
                    return k ?? throw new PathResolutionException($"Ključ {{{name}}} nima vrednosti.");
                throw new PathResolutionException($"Neznan ključ {{{name}}} v »{template}«.");
            });
            result = EnvironmentRegex().Replace(result, m =>
                _environment(m.Groups[1].Value) ?? throw new PathResolutionException($"Okoljska spremenljivka %{m.Groups[1].Value}% ni nastavljena."));
            if (result == before) return result;
        }
        throw new PathResolutionException($"Krožno sklicevanje v »{template}«.");
    }

    /// <summary>Absolutna pot ključa (npr. "MasterModelsRoot"). Relativne vrednosti so glede na StorageRoot.</summary>
    public string ResolveKey(string key, IReadOnlyDictionary<string, string>? variables = null)
    {
        if (!_keys.TryGetValue(key, out var raw))
            throw new PathResolutionException($"Ključ {key} ne obstaja v konfiguraciji.");
        if (string.IsNullOrWhiteSpace(raw))
            throw new PathResolutionException(key == StorageRootKey
                ? "Osnovna lokacija (StorageRoot) ni nastavljena."
                : $"Ključ {key} nima vrednosti.");

        var expanded = ToNative(Expand(raw, variables));
        if (Path.IsPathFullyQualified(expanded))
            return Normalize(expanded);
        if (key == StorageRootKey)
            throw new PathResolutionException($"StorageRoot mora biti absolutna pot: {expanded}");

        return Normalize(Path.Combine(ResolveKey(StorageRootKey), expanded));
    }

    /// <summary>Absolutna pot iz zapisa v bazi.</summary>
    public string Resolve(string rootKey, string relativePath) =>
        Normalize(Path.Combine(ResolveKey(rootKey), ToNative(relativePath)));

    /// <summary>
    /// Pretvori absolutno pot v (RootKey, RelativePath) – izbere najbolj specifičen koren.
    /// Ključi, ki potrebujejo spremenljivke projekta ({GroupFolder}), se preskočijo.
    /// </summary>
    public (string RootKey, string RelativePath)? Relativize(string absolutePath)
    {
        var target = Normalize(absolutePath);
        (string Key, string Root)? best = null;
        foreach (var key in _keys.Keys.Where(IsRootKey))
        {
            string root;
            try { root = ResolveKey(key); }
            catch (PathResolutionException) { continue; }

            if (IsSameOrUnder(target, root) && (best is null || root.Length > best.Value.Root.Length))
                best = (key, root);
        }
        if (best is null) return null;
        var rel = Path.GetRelativePath(best.Value.Root, target);
        return (best.Value.Key, rel == "." ? "" : ToCanonical(rel));
    }

    public static bool IsRootKey(string key) => key.EndsWith("Root", StringComparison.Ordinal);

    public static bool IsSameOrUnder(string path, string root)
    {
        if (string.Equals(path, root, PathComparison)) return true;
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, PathComparison);
    }

    /// <summary>Ločila v sistemska (\ na Windows, / drugje).</summary>
    public static string ToNative(string path) =>
        path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    /// <summary>Kanonična oblika relativne poti v bazi: ločilo '/'.</summary>
    public static string ToCanonical(string relativePath) => relativePath.Replace('\\', '/');

    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(ToNative(path));
        var root = Path.GetPathRoot(full);
        return full.Length > (root?.Length ?? 0) ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
    }
}
