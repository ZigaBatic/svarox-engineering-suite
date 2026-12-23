using System.Text.Json.Serialization;

namespace SEM.Calculators.Link;

// Vhodi kalkulatorja linka – prenos Excela generic_3D_link_geometry.xlsx V8.38 (D37/D38).
// Poimenovanja sledijo Excelu; v komentarjih je celica izvora.

/// <summary>Telo člena (Geometry_3D). KS člena: izhodišče = center, X = smer verige, Z = proti konicam nabojev.</summary>
public sealed record LinkBody(
    double HeightZ,          // B3 Body height Z
    double WidthX,           // B4 Body width X
    double TopTaperHeightXZ, // B5 Top taper height XZ
    double TopWidthX,        // B6 Top width X
    double BottomZ,          // B7 Bottom Z
    double WidthY,           // E3 Body width Y
    double TopWidthY,        // E5 Top width Y
    double TaperYZStart)     // E6 Taper YZ start
{
    [JsonIgnore] public double ZBottom => BottomZ;                      // H3
    [JsonIgnore] public double ZTaperXZ => ZTop - TopTaperHeightXZ;     // H4
    [JsonIgnore] public double ZTaperYZ => TaperYZStart;                // H5
    [JsonIgnore] public double ZTop => BottomZ + HeightZ;               // H6

    /// <summary>Profil XZ P1..P6 (Geometry_3D B10:C15).</summary>
    public (double X, double Z)[] ProfileXZ() =>
    [
        (-WidthX / 2, ZBottom), (WidthX / 2, ZBottom), (WidthX / 2, ZTaperXZ),
        (TopWidthX / 2, ZTop), (-TopWidthX / 2, ZTop), (-WidthX / 2, ZTaperXZ),
    ];

    /// <summary>Profil YZ (spodaj polna širina, od Z_Taper_YZ linearno do vrha; Geometry_3D F10:G15).</summary>
    public (double Y, double Z)[] ProfileYZ() =>
    [
        (-WidthY / 2, ZBottom), (WidthY / 2, ZBottom), (WidthY / 2, ZTaperYZ),
        (TopWidthY / 2, ZTop), (-TopWidthY / 2, ZTop), (-WidthY / 2, ZTaperYZ),
    ];

    /// <summary>Polovična širina v X pri višini Z (profil XZ).</summary>
    public double HalfWidthXAt(double z) =>
        z <= ZTaperXZ ? WidthX / 2
        : z >= ZTop ? TopWidthX / 2
        : WidthX / 2 + (z - ZTaperXZ) / (ZTop - ZTaperXZ) * (TopWidthX / 2 - WidthX / 2);

    /// <summary>Polovična širina v Y pri višini Z (profil YZ, Solver_Adaptive BF).</summary>
    public double HalfWidthYAt(double z) =>
        z <= ZTaperYZ ? WidthY / 2
        : z >= ZTop ? TopWidthY / 2
        : WidthY / 2 + (z - ZTaperYZ) / (ZTop - ZTaperYZ) * (TopWidthY / 2 - WidthY / 2);
}

public enum ContactKind { Body, SlotLimiter, VSlot }

/// <summary>Definicija kontakta (Calculator, popis kontaktov). Id mora biti enolična.</summary>
public abstract record ContactDefinition(string Id, string Name)
{
    [JsonIgnore] public abstract ContactKind Kind { get; }
}

/// <summary>Body-Body (Calculator vrstica 3).</summary>
public sealed record BodyContactDefinition(string Id, string Name, double Clearance) : ContactDefinition(Id, Name)
{
    [JsonIgnore] public override ContactKind Kind => ContactKind.Body;
}

/// <summary>Slot limiter (Calculator vrstice 7–8, stolpci D–M, O).</summary>
public sealed record SlotLimiterDefinition(string Id, string Name,
    double SlotX, double SlotZ, double SlotOffsetX, double SlotOffsetZ,
    double LimiterX, double LimiterZ, double LimiterOffsetX, double LimiterOffsetZ,
    double DY, double Thickness) : ContactDefinition(Id, Name)
{
    [JsonIgnore] public override ContactKind Kind => ContactKind.SlotLimiter;
}

/// <summary>V-slot (Calculator vrstice 11–12, stolpci D–I, L, O).</summary>
public sealed record VSlotDefinition(string Id, string Name,
    double OuterX, double OuterZ, double InnerDistance, double InnerX, double InnerZ, double Clearance,
    double DY, double Thickness) : ContactDefinition(Id, Name)
{
    [JsonIgnore] public override ContactKind Kind => ContactKind.VSlot;
}

public enum YPlacement { Both, PlusY, MinusY }

/// <summary>Instanca kontakta (Calculator »Kontakti«, vrstice 16–25).</summary>
public sealed record ContactInstance(bool Active, string Name, string DefinitionId, double RefX, YPlacement Placement, double RefZ);

public enum PivotStrategy { MaximumFeasibleExtension, NominalClamped }

/// <summary>Nastavitve reševalnika (Solver_Adaptive B3:B10).</summary>
public sealed record SolverSettings(
    double XySearchMin = -20, double XySearchMax = 20,
    double ZSearchMin = -45, double ZSearchMax = 45,
    double CoarseSegments = 32,
    PivotStrategy Strategy = PivotStrategy.MaximumFeasibleExtension,
    double NominalPivotX = 18.2)
{
    /// <summary>Excel ima fiksno 33 vrstic grobega iskanja (0..32) in 14 vrstic bisekcije (13 vmesnih točk).</summary>
    public const int CoarseRows = 33;
    public const int BisectionEvaluations = 13;
}

/// <summary>M9 referenca (Calculator C31:C36).</summary>
public sealed record M9Reference(double Pitch, double FanTipMax, double FanButtMax, double PitchLineX = 0, double PitchLineZ = 0);

public sealed record LinkInput(
    LinkBody Body,
    IReadOnlyList<ContactDefinition> Definitions,
    IReadOnlyList<ContactInstance> Instances,
    SolverSettings Settings,
    M9Reference M9,
    double TargetAngle = 90); // iLogic_Export B2
