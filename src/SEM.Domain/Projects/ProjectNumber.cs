namespace SEM.Domain.Projects;

/// <summary>Vrsta projekta (D1, SRS 11). Koda ustreza ProjectTypes.Code v bazi.</summary>
public enum ProjectKind { Development, Customer }

public static class ProjectKindExtensions
{
    /// <summary>Koda v šifrantu ProjectTypes (DEV / CUS).</summary>
    public static string Code(this ProjectKind kind) => kind switch
    {
        ProjectKind.Development => "DEV",
        ProjectKind.Customer => "CUS",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Ime ključa v konfiguraciji Numbering.TypePrefix.</summary>
    public static string ConfigName(this ProjectKind kind) => kind.ToString();

    public static ProjectKind FromCode(string code) => code switch
    {
        "DEV" => ProjectKind.Development,
        "CUS" => ProjectKind.Customer,
        _ => throw new ArgumentException($"Neznana vrsta projekta: {code}", nameof(code)),
    };
}

/// <summary>
/// Uporabniško vidna številka projekta, npr. »30_0001« (strankin) ali »R30_0001« (razvojni) – D1.
/// Nastane samo prek <see cref="NumberingRules"/>, ki pozna konfiguriran vzorec.
/// </summary>
public readonly record struct ProjectNumber(ProjectKind Kind, string GroupCode, int Sequence, string Value)
{
    public override string ToString() => Value;
}
