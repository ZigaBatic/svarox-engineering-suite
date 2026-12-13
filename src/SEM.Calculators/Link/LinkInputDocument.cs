using System.Text.Json;
using System.Text.Json.Serialization;

namespace SEM.Calculators.Link;

/// <summary>
/// Vhodi kalkulatorja linka kot JSON (oblika referenčnih primerov in shranjenih izračunov). Definicija Body-Body ima
/// fiksen Id <see cref="BodyId"/> (kot v Excelu V8.38); slot limiterji in V-sloti se naštejejo po vrsti.
/// </summary>
public sealed class LinkInputDocument
{
    public const string BodyId = "BODY01";

    public string? Description { get; set; }
    public LinkBody Body { get; set; } = new(0, 0, 0, 0, 0, 0, 0, 0);
    public double BodyClearance { get; set; }
    public List<SlotLimiterDefinition> SlotLimiters { get; set; } = [];
    public List<VSlotDefinition> VSlots { get; set; } = [];
    public List<ContactInstance> Instances { get; set; } = [];
    public SolverSettings Settings { get; set; } = new();
    /// <summary>Koda strelivnega člena iz registra (npr. M9); njegove vrednosti so kopirane v <see cref="M9"/>.</summary>
    public string? AmmoLink { get; set; }
    public M9Reference M9 { get; set; } = new(0, 0, 0);
    public double TargetAngle { get; set; } = 90;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public static LinkInputDocument Parse(string json) =>
        JsonSerializer.Deserialize<LinkInputDocument>(json, Json) ?? throw new JsonException("Prazen dokument vhodov linka.");

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public LinkInput ToInput() => new(
        Body,
        [new BodyContactDefinition(BodyId, "Body-Body", BodyClearance), .. SlotLimiters, .. VSlots],
        Instances, Settings, M9, TargetAngle);
}
