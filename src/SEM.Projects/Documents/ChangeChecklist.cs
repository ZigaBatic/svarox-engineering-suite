namespace SEM.Projects.Documents;

public enum ChangeKind { Interchangeable, NonInterchangeable }

public enum ChangeAnswer { Unanswered, No, Yes, Unknown }

/// <summary>Vprašanje kontrolnega seznama. <see cref="Decisive"/> = »Da« ali »Ni znano« pomeni nezamenljivo spremembo (pravilo G).</summary>
public sealed record ChangeQuestion(string Code, string Section, string Text, bool Decisive);

/// <summary>
/// Kontrolni seznam spremembe (docs/CHANGE_CHECKLIST.md v0.1 – osnutek za preizkus, D17/D35).
/// Pravilo G: vsak »Da« ali »Ni znano« pri odločilnem vprašanju (B1, C, D) → nezamenljiva sprememba (nova ERP številka, razred I);
/// sicer zamenljiva (revizija +1, razred II). Drugačna odločitev potrjevalca zahteva utemeljitev.
/// </summary>
public static class ChangeChecklist
{
    public const string Version = "0.1";

    public static readonly IReadOnlyList<string> Reasons =
        ["Napaka na risbi", "Izboljšava", "Zahteva stranke", "Proizvodnja", "Dobavitelj", "Drugo"];

    public static readonly IReadOnlyList<string> StockDispositions =
        ["Ni zaloge", "Porabi", "Predelaj", "Izloči"];

    public static readonly IReadOnlyList<ChangeQuestion> Questions =
    [
        new("B1", "B. Oblika (Form)", "Ali se spremenijo zunanje mere (gabariti)?", true),
        new("B2", "B. Oblika (Form)", "Ali se spremeni videz, pomemben za naročnika (oznake, barva)?", false),
        new("C3", "C. Prileganje (Fit)", "Ali se spremenijo stične ploskve, luknje, navoji ali njihove lege?", true),
        new("C4", "C. Prileganje (Fit)", "Ali se spremenijo tolerance na stičnih merah?", true),
        new("C5", "C. Prileganje (Fit)", "Ali stari kos NE gre na mesto novega (ali obratno) v kateremkoli sestavu?", true),
        new("C6", "C. Prileganje (Fit)", "Ali se spremenijo orodja ali priprave za izdelavo ali montažo?", true),
        new("D7", "D. Funkcija (Function)", "Ali se spremeni material?", true),
        new("D8", "D. Funkcija (Function)", "Ali se spremeni toplotna obdelava ali površinska zaščita?", true),
        new("D9", "D. Funkcija (Function)", "Ali se spremenijo mere, pomembne za trdnost ali delovanje (dovod streliva)?", true),
        new("D10", "D. Funkcija (Function)", "Ali sprememba vpliva na varnost?", true),
        new("D11", "D. Funkcija (Function)", "Ali so potrebni ponovni preizkusi (funkcionalni, trdnostni)?", true),
    ];

    public static string AnswerText(ChangeAnswer a) => a switch
    {
        ChangeAnswer.Yes => "Da",
        ChangeAnswer.No => "Ne",
        ChangeAnswer.Unknown => "Ni znano",
        _ => "–",
    };

    public static string KindCode(ChangeKind k) => k == ChangeKind.Interchangeable ? "INTERCHANGEABLE" : "NON_INTERCHANGEABLE";

    public static string KindText(ChangeKind k) =>
        k == ChangeKind.Interchangeable ? "zamenljiva – ista ERP številka, nova revizija (razred II)" : "nezamenljiva – nova ERP številka (razred I)";

    /// <summary>Predlog po pravilu G; null, dokler niso odgovorjena vsa vprašanja.</summary>
    public static ChangeKind? Propose(IReadOnlyDictionary<string, ChangeAnswer> answers)
    {
        if (Questions.Any(q => !answers.TryGetValue(q.Code, out var a) || a == ChangeAnswer.Unanswered)) return null;
        return Questions.Any(q => q.Decisive && answers[q.Code] is ChangeAnswer.Yes or ChangeAnswer.Unknown)
            ? ChangeKind.NonInterchangeable
            : ChangeKind.Interchangeable;
    }
}

/// <summary>Izpolnjen vprašalnik (vnos uporabnika ob izdaji spremembe).</summary>
public sealed record ChangeInput(
    string Reason,
    string Description,
    IReadOnlyDictionary<string, ChangeAnswer> Answers,
    ChangeKind Decision,
    string? OverrideJustification,
    string? StockDisposition,
    string? CustomerImpact,
    string? CustomerApprovalRef,
    string? Verification)
{
    public ChangeKind? Proposed => ChangeChecklist.Propose(Answers);

    /// <summary>Napake vnosa (prazno = vprašalnik je popoln).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Reason)) errors.Add("Izberi razlog spremembe.");
        if (string.IsNullOrWhiteSpace(Description)) errors.Add("Vpiši opis spremembe.");
        var proposed = Proposed;
        if (proposed is null) errors.Add("Odgovori na vsa vprašanja kontrolnega seznama.");
        else if (proposed != Decision && string.IsNullOrWhiteSpace(OverrideJustification))
            errors.Add($"Odločitev se razlikuje od predloga ({ChangeChecklist.KindText(proposed.Value)}) – vpiši utemeljitev.");
        return errors;
    }
}
