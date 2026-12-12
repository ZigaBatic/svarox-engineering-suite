using System.Globalization;
using System.Text;
using SEM.Core;

namespace SEM.Domain.Projects;

/// <summary>
/// Zapis naziva v imenu mape (D25): ASCII, presledki in vezaji → '_', dovoljeni samo A–Z a–z 0–9 _,
/// zaporedni '_' združeni, brez '_' na začetku/koncu, omejena dolžina. Pravi naziv ostane v bazi.
/// </summary>
public static class FolderNameSanitizer
{
    public const int DefaultMaxLength = 40;

    private static readonly Dictionary<char, string> Transliteration = new()
    {
        ['č'] = "c", ['ć'] = "c", ['š'] = "s", ['ž'] = "z", ['đ'] = "d",
        ['Č'] = "C", ['Ć'] = "C", ['Š'] = "S", ['Ž'] = "Z", ['Đ'] = "D",
        ['ß'] = "ss", ['æ'] = "ae", ['Æ'] = "AE", ['ø'] = "o", ['Ø'] = "O", ['ł'] = "l", ['Ł'] = "L",
    };

    public static Result<string> Sanitize(string? title, int maxLength = DefaultMaxLength)
    {
        if (maxLength < 1)
            throw new ArgumentOutOfRangeException(nameof(maxLength), "Največja dolžina mora biti vsaj 1.");
        if (string.IsNullOrWhiteSpace(title))
            return Result.Failure<string>("FOLDER_TITLE_EMPTY", "Naziv ni vnesen.");

        var sb = new StringBuilder(title.Length);
        foreach (var ch in title.Normalize(NormalizationForm.FormC))
        {
            if (Transliteration.TryGetValue(ch, out var t)) { sb.Append(t); continue; }
            if (char.IsWhiteSpace(ch) || ch is '-' or '_' or '–' or '—') { AppendUnderscore(sb); continue; }

            // Ostali diakritiki: razstavi (é → e + ´) in obdrži samo osnovno ASCII črko.
            foreach (var d in ch.ToString().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(d) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsAsciiLetterOrDigit(d)) sb.Append(d);
            }
        }

        var result = sb.ToString().Trim('_');
        if (result.Length > maxLength)
            result = result[..maxLength].TrimEnd('_');

        return result.Length == 0
            ? Result.Failure<string>("FOLDER_TITLE_INVALID", $"Iz naziva »{title}« ni mogoče sestaviti imena mape (ostane prazno).")
            : Result.Success(result);
    }

    /// <summary>Ali je niz že veljaven zapis po D25 (npr. ročno skrajšan naziv v wizardu).</summary>
    public static bool IsValid(string? value, int maxLength = DefaultMaxLength) =>
        !string.IsNullOrEmpty(value) && value.Length <= maxLength
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && value[0] != '_' && value[^1] != '_' && !value.Contains("__", StringComparison.Ordinal);

    private static void AppendUnderscore(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
    }
}
