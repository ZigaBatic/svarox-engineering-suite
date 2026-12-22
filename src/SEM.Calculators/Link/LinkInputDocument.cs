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

    /// <summary>Nevtralni primer (izmišljene vrednosti) – za shemo, dokler ni naložen izračun.</summary>
    public static LinkInputDocument Example() => new()
    {
        Description = "Nevtralni primer",
        Body = new LinkBody(120, 6, 25, 3.5, -65, 36, 18, 20),
        SlotLimiters = [new("SL01", "Slot Limiter", 10, 4, 8, 0, 0.5, 2.8, -3.5, 0, 7, 0.5), new("SL02", "Slot Limiter", 11, 4, 9, 0, 0.5, 2.8, -3.5, 0, 9, 0.5)],
        VSlots = [new("VS01", "V-Slot", 15, 14, 8, 8.5, 6, 0, 7, 0.5), new("VS02", "V-Slot", 15.5, 16, 7.5, 8.5, 8, 0, 7, 0.5)],
        Instances =
        [
            new(true, "Limiter 1", "SL01", 0, YPlacement.Both, 0), new(true, "Limiter 2", "SL02", 0, YPlacement.Both, -45),
            new(true, "V-slot 1", "VS01", 0, YPlacement.Both, 0), new(true, "V-slot 2", "VS02", 0, YPlacement.Both, -70),
        ],
    };

    public static LinkInputDocument Parse(string json) =>
        JsonSerializer.Deserialize<LinkInputDocument>(json, Json) ?? throw new JsonException("Prazen dokument vhodov linka.");

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public LinkInput ToInput() => new(
        Body,
        [new BodyContactDefinition(BodyId, "Body-Body", BodyClearance), .. SlotLimiters, .. VSlots],
        Instances, Settings, M9, TargetAngle);
}
