using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SEM.Core;
using SEM.Core.Configuration;

namespace SEM.Domain.Projects;

/// <summary>
/// Pravila številčenja in poimenovanja projektov iz konfiguracije (CONFIGURATION.md, Numbering.*).
/// Vzorec ni zapisan v kodi (SRS 10): podprti so žetoni {TypePrefix}, {GroupCode}, {Seq:0000}
/// v ProjectNumberPattern ter {ProjectNumber}, {Title} v ProjectFolderPattern.
/// </summary>
public sealed partial class NumberingRules
{
    private const string TypePrefixToken = "{TypePrefix}";
    private const string GroupCodeToken = "{GroupCode}";
    private const string ProjectNumberToken = "{ProjectNumber}";
    private const string TitleToken = "{Title}";

    private readonly string _seqFormat;
    private readonly Regex _parser;

    public NumberingRules(string projectNumberPattern, IReadOnlyDictionary<ProjectKind, string> typePrefixes,
        string projectFolderPattern, int folderTitleMaxLength = FolderNameSanitizer.DefaultMaxLength)
    {
        ProjectNumberPattern = projectNumberPattern ?? throw new ArgumentNullException(nameof(projectNumberPattern));
        ProjectFolderPattern = projectFolderPattern ?? throw new ArgumentNullException(nameof(projectFolderPattern));
        FolderTitleMaxLength = folderTitleMaxLength >= 1
            ? folderTitleMaxLength
            : throw new ConfigurationException("Numbering.FolderTitleMaxLength mora biti vsaj 1.");

        TypePrefixes = Enum.GetValues<ProjectKind>().ToDictionary(k => k,
            k => typePrefixes.TryGetValue(k, out var p) ? p ?? "" : throw new ConfigurationException($"Numbering.TypePrefix.{k.ConfigName()} manjka."));
        if (TypePrefixes.Values.Distinct(StringComparer.Ordinal).Count() != TypePrefixes.Count)
            throw new ConfigurationException("Predpone vrst projektov (Numbering.TypePrefix) morajo biti različne, sicer vrste ni mogoče razbrati iz številke.");
        foreach (var p in TypePrefixes.Values)
            if (!p.All(char.IsAsciiLetterOrDigit))
                throw new ConfigurationException($"Predpona »{p}« sme vsebovati samo črke in številke.");

        if (!projectFolderPattern.Contains(ProjectNumberToken, StringComparison.Ordinal))
            throw new ConfigurationException($"Numbering.ProjectFolderPattern mora vsebovati {ProjectNumberToken}.");

        (_seqFormat, _parser) = CompilePattern(projectNumberPattern, TypePrefixes);
    }

    public string ProjectNumberPattern { get; }
    public string ProjectFolderPattern { get; }
    public int FolderTitleMaxLength { get; }
    public IReadOnlyDictionary<ProjectKind, string> TypePrefixes { get; }

    public static NumberingRules FromConfiguration(SemConfiguration configuration)
    {
        string Required(string key) => configuration.GetString(key) ?? throw new ConfigurationException($"Ključ {key} manjka.");
        var prefixes = Enum.GetValues<ProjectKind>().ToDictionary(k => k,
            k => configuration.GetString($"Numbering.TypePrefix.{k.ConfigName()}")
                 ?? throw new ConfigurationException($"Ključ Numbering.TypePrefix.{k.ConfigName()} manjka."));
        return new NumberingRules(
            Required("Numbering.ProjectNumberPattern"),
            prefixes,
            Required("Numbering.ProjectFolderPattern"),
            configuration.GetInt("Numbering.FolderTitleMaxLength") ?? FolderNameSanitizer.DefaultMaxLength);
    }

    public ProjectNumber Format(ProjectKind kind, string groupCode, int sequence)
    {
        if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence), "Zaporedna številka se začne z 1.");
        if (string.IsNullOrEmpty(groupCode) || !groupCode.All(char.IsAsciiDigit))
            throw new ArgumentException($"Koda skupine mora biti številka: »{groupCode}«.", nameof(groupCode));

        var value = SeqToken().Replace(
            ProjectNumberPattern.Replace(TypePrefixToken, TypePrefixes[kind], StringComparison.Ordinal)
                                .Replace(GroupCodeToken, groupCode, StringComparison.Ordinal),
            _ => sequence.ToString(_seqFormat, CultureInfo.InvariantCulture));
        return new ProjectNumber(kind, groupCode, sequence, value);
    }

    public Result<ProjectNumber> Parse(string? text)
    {
        var m = text is null ? Match.Empty : _parser.Match(text.Trim());
        if (!m.Success)
            return Result.Failure<ProjectNumber>("PROJECT_NUMBER_INVALID",
                $"»{text}« ni veljavna številka projekta (vzorec {ProjectNumberPattern}, npr. {Format(ProjectKind.Customer, "30", 1)} ali {Format(ProjectKind.Development, "30", 1)}).");

        var prefix = m.Groups["prefix"].Value;
        var kind = TypePrefixes.First(p => p.Value == prefix).Key;
        var seq = int.Parse(m.Groups["seq"].Value, CultureInfo.InvariantCulture);
        if (seq < 1)
            return Result.Failure<ProjectNumber>("PROJECT_NUMBER_INVALID", $"»{text}«: zaporedna številka se začne z 1.");
        return Result.Success(Format(kind, m.Groups["group"].Value, seq));
    }

    /// <summary>Ime mape projekta (D13): {ProjectNumber}-{Title}; naziv se zapiše po D25.</summary>
    public Result<string> FolderName(ProjectNumber number, string title)
    {
        var sanitized = FolderNameSanitizer.Sanitize(title, FolderTitleMaxLength);
        if (sanitized.IsFailure) return sanitized;
        return Result.Success(ProjectFolderPattern
            .Replace(ProjectNumberToken, number.Value, StringComparison.Ordinal)
            .Replace(TitleToken, sanitized.Value, StringComparison.Ordinal));
    }

    private static (string SeqFormat, Regex Parser) CompilePattern(string pattern, IReadOnlyDictionary<ProjectKind, string> prefixes)
    {
        string? seqFormat = null;
        var regex = new StringBuilder("^");
        var tokens = TokenRegex().Matches(pattern);
        var pos = 0;
        foreach (Match t in tokens)
        {
            regex.Append(Regex.Escape(pattern[pos..t.Index]));
            pos = t.Index + t.Length;
            switch (t.Groups["name"].Value)
            {
                case "TypePrefix":
                    var alts = prefixes.Values.OrderByDescending(p => p.Length).Select(Regex.Escape);
                    regex.Append("(?<prefix>").Append(string.Join('|', alts)).Append(')');
                    break;
                case "GroupCode":
                    regex.Append("(?<group>[0-9]+)");
                    break;
                case "Seq":
                    var fmt = t.Groups["fmt"].Value;
                    if (seqFormat is not null || fmt.Length == 0 || !fmt.All(c => c == '0'))
                        throw new ConfigurationException($"Numbering.ProjectNumberPattern: žeton {{Seq:…}} mora biti enkrat, v obliki {{Seq:0000}} (»{pattern}«).");
                    seqFormat = fmt;
                    regex.Append("(?<seq>[0-9]{").Append(fmt.Length).Append(",})");
                    break;
                default:
                    throw new ConfigurationException($"Numbering.ProjectNumberPattern: neznan žeton {t.Value} (»{pattern}«).");
            }
        }
        regex.Append(Regex.Escape(pattern[pos..])).Append('$');

        foreach (var required in new[] { TypePrefixToken, GroupCodeToken })
            if (!pattern.Contains(required, StringComparison.Ordinal))
                throw new ConfigurationException($"Numbering.ProjectNumberPattern mora vsebovati {required} (»{pattern}«).");
        if (seqFormat is null)
            throw new ConfigurationException($"Numbering.ProjectNumberPattern mora vsebovati {{Seq:0000}} (»{pattern}«).");

        return (seqFormat, new Regex(regex.ToString(), RegexOptions.CultureInvariant));
    }

    [GeneratedRegex(@"\{(?<name>[A-Za-z]+)(:(?<fmt>[^}]*))?\}")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"\{Seq:[^}]*\}")]
    private static partial Regex SeqToken();
}
