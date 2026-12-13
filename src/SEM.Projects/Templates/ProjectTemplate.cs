using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SEM.Core.Diagnostics;
using SEM.Core.Paths;
using SEM.Domain.Projects;

namespace SEM.Projects.Templates;

/// <summary>
/// Manifest projektne predloge (D26): datoteka template.json v korenu predloge (ProjectTemplateRoot).
/// Hierarhija map ni v kodi – je v predlogi; manifest pove le, kaj velja samo za eno vrsto projekta,
/// kateri IPJ uporabiti in katere datoteke preimenovati.
/// </summary>
public sealed class ProjectTemplateManifest
{
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Version { get; set; }

    /// <summary>Relativne poti (mape ali datoteke), ki se kopirajo samo za navedeno vrsto (ključ: Development / Customer).</summary>
    public Dictionary<string, List<string>> OnlyFor { get; set; } = [];

    /// <summary>Predložni IPJ po vrsti projekta (D27); kopira se kot {ProjectFolder}.ipj v isto mapo.</summary>
    public Dictionary<string, string> Ipj { get; set; } = [];

    /// <summary>Preimenovanje datotek: izvorna relativna pot → novo ime (žetona {ProjectNumber}, {ProjectFolder}).</summary>
    public Dictionary<string, string> Rename { get; set; } = [];

    /// <summary>Struktura sestava projekta (D36), ki jo zgradi Add-In. Neobvezno.</summary>
    public AssemblyTemplateManifest? Assembly { get; set; }
}

/// <summary>
/// Sestav projekta (D36): glavni sestav, chute (ponovi se 1..n, žetona {C} = 01, 02 … in {N} = 1, 2 …) in njegovi podsestavi.
/// Številke so tri polja <c>CC_LL_PP</c> za <c>{ProjectNumber}-</c>.
/// </summary>
public sealed class AssemblyTemplateManifest
{
    /// <summary>Predloga Inventorja v InventorTemplatesRoot.</summary>
    public string Template { get; set; } = "Assembly_SVAROX.iam";
    /// <summary>Mapa v projektu (relativno).</summary>
    public string Folder { get; set; } = "02_CAD";
    public AssemblyNodeManifest? Main { get; set; }
    public AssemblyNodeManifest? Chute { get; set; }
}

public sealed class AssemblyNodeManifest
{
    public string Number { get; set; } = "";
    public string? Description_SLO { get; set; }
    public string? Description_ENG { get; set; }
    public List<AssemblyNodeManifest> Children { get; set; } = [];
}

/// <summary>Ena postavka načrta kopiranja: izvor v predlogi → cilj v novem projektu (relativni poti, ločilo '/').</summary>
public sealed record TemplateCopyItem(string Source, string Target, bool IsDirectory);

/// <summary>Naložena in preverjena projektna predloga.</summary>
public sealed class ProjectTemplate
{
    public const string ManifestFileName = "template.json";
    public const string ProjectNumberToken = "{ProjectNumber}";
    public const string ProjectFolderToken = "{ProjectFolder}";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly List<string> _directories;
    private readonly List<string> _files;

    private ProjectTemplate(string root, ProjectTemplateManifest manifest, List<string> directories, List<string> files, List<DiagnosticItem> issues)
    {
        Root = root;
        Manifest = manifest;
        _directories = directories;
        _files = files;
        Checks = issues;
    }

    public string Root { get; }
    public ProjectTemplateManifest Manifest { get; }
    public string Code => Manifest.Code ?? "";
    public string Version => Manifest.Version ?? "";
    public string DisplayName => string.IsNullOrWhiteSpace(Manifest.Name) ? Code : Manifest.Name!;
    public IReadOnlyList<string> Directories => _directories;
    public IReadOnlyList<string> Files => _files;

    /// <summary>Rezultati preverjanja (tudi napake in opozorila). Predloga z napakami se ne sme uporabiti.</summary>
    public IReadOnlyList<DiagnosticItem> Checks { get; }
    public bool IsUsable => Checks.All(i => i.Severity != DiagnosticSeverity.Error);

    /// <summary>
    /// Prebere predlogo (samo branje). Vrne null in napako v <paramref name="checks"/>, če manifesta ni ali ga ni mogoče prebrati.
    /// </summary>
    public static ProjectTemplate? Load(string root, out IReadOnlyList<DiagnosticItem> checks)
    {
        var list = new List<DiagnosticItem>();
        checks = list;
        if (!Directory.Exists(root))
        {
            list.Add(Error("Mapa predloge", $"Mapa ne obstaja: {root}"));
            return null;
        }
        var manifestFile = Path.Combine(root, ManifestFileName);
        if (!File.Exists(manifestFile))
        {
            list.Add(Error(ManifestFileName, $"Manifest predloge ne obstaja: {manifestFile} (vzorec: assets/ProjectTemplate/template.json)."));
            return null;
        }

        ProjectTemplateManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<ProjectTemplateManifest>(File.ReadAllText(manifestFile), JsonOptions); }
        catch (JsonException ex)
        {
            list.Add(Error(ManifestFileName, $"Manifest ni veljaven JSON: {ex.Message}"));
            return null;
        }
        if (manifest is null)
        {
            list.Add(Error(ManifestFileName, "Manifest je prazen."));
            return null;
        }

        var (dirs, files) = Scan(root);
        var template = new ProjectTemplate(root, manifest, dirs, files, list);
        template.Validate(list);
        return template;
    }

    /// <summary>
    /// Načrt kopiranja za novo mapo projekta: mape najprej (po globini), nato datoteke.
    /// Upošteva OnlyFor, izbere IPJ za vrsto projekta in ga preimenuje, uporabi Rename.
    /// </summary>
    public IReadOnlyList<TemplateCopyItem> BuildCopyPlan(ProjectKind kind, ProjectNumber number, string projectFolderName)
    {
        if (!IsUsable) throw new InvalidOperationException("Predloga ima napake in je ni mogoče uporabiti.");
        var plan = new List<TemplateCopyItem>();
        foreach (var d in _directories.Where(d => AppliesTo(d, kind)).OrderBy(d => d.Count(c => c == '/')).ThenBy(d => d, StringComparer.Ordinal))
            plan.Add(new(d, d, true));

        // Ista IPJ je lahko predloga za obe vrsti (D27); kopira se, če je določena za vrsto tega projekta.
        var ipjByPath = Manifest.Ipj.GroupBy(p => Canonical(p.Value), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(p => ParseKind(p.Key)).ToHashSet(), StringComparer.OrdinalIgnoreCase);
        var renames = Manifest.Rename.ToDictionary(p => Canonical(p.Key), p => p.Value, StringComparer.OrdinalIgnoreCase);

        foreach (var f in _files.Where(f => AppliesTo(f, kind)))
        {
            var target = f;
            if (ipjByPath.TryGetValue(f, out var ipjKinds))
            {
                if (!ipjKinds.Contains(kind)) continue;
                target = Combine(Parent(f), projectFolderName + ".ipj");
            }
            else if (renames.TryGetValue(f, out var newName))
            {
                target = Combine(Parent(f), newName
                    .Replace(ProjectNumberToken, number.Value, StringComparison.Ordinal)
                    .Replace(ProjectFolderToken, projectFolderName, StringComparison.Ordinal));
            }
            plan.Add(new(f, target, false));
        }
        return plan;
    }

    /// <summary>
    /// Kontrolna vsota vsebine predloge (SHA-256): seznam map in datotek (relativne poti) z vsebino vsake datoteke, vključno z manifestom.
    /// Sprememba katerekoli datoteke ali mape spremeni vsoto; izključene datoteke (OldVersions, Thumbs.db …) ne.
    /// </summary>
    public string ComputeChecksum()
    {
        var sb = new StringBuilder();
        foreach (var d in _directories.Order(StringComparer.Ordinal)) sb.Append("D|").Append(d).Append('\n');
        foreach (var f in _files.Append(ManifestFileName).Order(StringComparer.Ordinal))
        {
            using var fs = File.OpenRead(Path.Combine(Root, PathResolver.ToNative(f)));
            sb.Append("F|").Append(f).Append('|').Append(Convert.ToHexStringLower(SHA256.HashData(fs))).Append('\n');
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>Datoteke, ki se nikoli ne kopirajo (sistemske, začasne, Inventorjeve OldVersions).</summary>
    public static bool IsExcluded(string name, bool isDirectory) =>
        isDirectory
            ? name.Equals("OldVersions", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".dropbox", StringComparison.OrdinalIgnoreCase)
            : name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
              || name.StartsWith("~$", StringComparison.Ordinal) || name.EndsWith(".lck", StringComparison.OrdinalIgnoreCase)
              || name.StartsWith(".dropbox", StringComparison.OrdinalIgnoreCase);

    private bool AppliesTo(string path, ProjectKind kind)
    {
        foreach (var (kindName, paths) in Manifest.OnlyFor)
        {
            if (ParseKind(kindName) == kind) continue;
            if (paths.Any(p => IsSameOrUnder(path, Canonical(p)))) return false;
        }
        return true;
    }

    private void Validate(List<DiagnosticItem> list)
    {
        if (string.IsNullOrWhiteSpace(Manifest.Code))
            list.Add(Error(ManifestFileName, "Manjka Code (koda predloge)."));
        if (!System.Version.TryParse(Manifest.Version, out var v) || v.Build < 0 || v.Revision >= 0)
            list.Add(Error(ManifestFileName, $"Version mora biti v obliki 1.0.0 (je »{Manifest.Version}«)."));

        foreach (var key in Manifest.OnlyFor.Keys.Concat(Manifest.Ipj.Keys))
            if (!Enum.TryParse<ProjectKind>(key, ignoreCase: false, out _))
                list.Add(Error(ManifestFileName, $"Neznana vrsta projekta »{key}« (dovoljeno: {string.Join(", ", Enum.GetNames<ProjectKind>())})."));
        if (list.Count > 0) return;

        foreach (var (kindName, paths) in Manifest.OnlyFor)
            foreach (var p in paths)
                if (!Exists(Canonical(p)))
                    list.Add(Error($"OnlyFor.{kindName}", $"V predlogi ne obstaja: {p}"));

        foreach (var kind in Enum.GetValues<ProjectKind>())
        {
            if (!Manifest.Ipj.TryGetValue(kind.ToString(), out var ipj) || string.IsNullOrWhiteSpace(ipj))
                list.Add(Error($"Ipj.{kind}", "IPJ za to vrsto projekta ni določen (D27)."));
            else if (!ipj.EndsWith(".ipj", StringComparison.OrdinalIgnoreCase))
                list.Add(Error($"Ipj.{kind}", $"Ni datoteka .ipj: {ipj}"));
            else if (!_files.Contains(Canonical(ipj), StringComparer.OrdinalIgnoreCase))
                list.Add(Error($"Ipj.{kind}", $"Datoteka ne obstaja v predlogi: {ipj}"));
            else
                list.Add(new(DiagnosticSeverity.Ok, $"Ipj.{kind}", ipj));
        }

        foreach (var (source, newName) in Manifest.Rename)
        {
            if (!_files.Contains(Canonical(source), StringComparer.OrdinalIgnoreCase))
                list.Add(Error("Rename", $"Datoteka ne obstaja v predlogi: {source}"));
            var probe = newName.Replace(ProjectNumberToken, "X", StringComparison.Ordinal).Replace(ProjectFolderToken, "X", StringComparison.Ordinal);
            if (string.IsNullOrWhiteSpace(probe) || probe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || probe.Contains('/') || probe.Contains('\\'))
                list.Add(Error("Rename", $"Neveljavno novo ime »{newName}« (samo ime datoteke, brez mape)."));
        }

        if (_files.Count == 0 && _directories.Count == 0)
            list.Add(Error("Vsebina predloge", "Predloga je prazna."));

        if (Manifest.Assembly is { } a)
        {
            if (a.Main is null || a.Chute is null)
                list.Add(Error("Assembly", "Manjka Main ali Chute (D36)."));
            else
            {
                foreach (var n in Flatten(a.Main).Concat(Flatten(a.Chute)))
                    if (!System.Text.RegularExpressions.Regex.IsMatch(n.Number.Replace(ChuteToken, "01", StringComparison.Ordinal), @"^\d\d_\d\d_\d\d$"))
                        list.Add(Error("Assembly", $"Številka »{n.Number}« mora imeti tri polja CC_LL_PP (D36)."));
                if (!a.Chute.Number.Contains(ChuteToken, StringComparison.Ordinal))
                    list.Add(Error("Assembly.Chute", $"Številka chuta mora vsebovati {ChuteToken}."));
            }
            if (!_directories.Contains(Canonical(a.Folder), StringComparer.OrdinalIgnoreCase))
                list.Add(Error("Assembly.Folder", $"Mapa ne obstaja v predlogi: {a.Folder}"));
            if (!a.Template.EndsWith(".iam", StringComparison.OrdinalIgnoreCase))
                list.Add(Error("Assembly.Template", $"Ni predloga sestava (.iam): {a.Template}"));
        }
    }

    public const string ChuteToken = "{C}";
    public const string ChuteNumberToken = "{N}";

    private static IEnumerable<AssemblyNodeManifest> Flatten(AssemblyNodeManifest n) => n.Children.SelectMany(Flatten).Prepend(n);

    private bool Exists(string path) =>
        _directories.Contains(path, StringComparer.OrdinalIgnoreCase) || _files.Contains(path, StringComparer.OrdinalIgnoreCase);

    private static (List<string> Dirs, List<string> Files) Scan(string root)
    {
        var dirs = new List<string>();
        var files = new List<string>();
        var stack = new Stack<string>([root]);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                if (IsExcluded(Path.GetFileName(d), isDirectory: true)) continue;
                dirs.Add(Relative(root, d));
                stack.Push(d);
            }
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var rel = Relative(root, f);
                if (rel == ManifestFileName || IsExcluded(Path.GetFileName(f), isDirectory: false)) continue;
                files.Add(rel);
            }
        }
        dirs.Sort(StringComparer.Ordinal);
        files.Sort(StringComparer.Ordinal);
        return (dirs, files);
    }

    private static ProjectKind ParseKind(string name) => Enum.Parse<ProjectKind>(name);
    private static string Relative(string root, string path) => PathResolver.ToCanonical(Path.GetRelativePath(root, path));
    private static string Canonical(string path) => PathResolver.ToCanonical(path).Trim('/');
    private static string Parent(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
    private static string Combine(string parent, string name) => parent.Length == 0 ? name : parent + "/" + name;

    private static bool IsSameOrUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);

    private static DiagnosticItem Error(string check, string detail) => new(DiagnosticSeverity.Error, check, detail);
}
