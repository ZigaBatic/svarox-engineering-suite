using System.Reflection;
using System.Runtime.InteropServices;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Dostop do iLogic prek njegovega javnega Automation objekta (iLogic API: <c>IiLogicAutomation</c>):
/// <c>RunExternalRule(Document, ruleName)</c> in <c>RulesOnEventsEnabled</c>. iLogic je samostojen Add-In
/// (ClientId spodaj); njegov tipiziran vmesnik ni del Inventor interop, zato klic prek refleksije – brez reference na iLogic DLL.
/// </summary>
internal sealed class ILogic
{
    /// <summary>ClientId iLogic Add-Ina (Inventor: Tools → Add-Ins → iLogic).</summary>
    public const string ClientId = "{3BDD8D79-2179-4B11-8A5A-257B1C0263AC}";

    private readonly object _automation;

    private ILogic(object automation) => _automation = automation;

    /// <summary>iLogic, če je Add-In naložen; sicer null in razlog.</summary>
    public static ILogic? Find(global::Inventor.Application inventor, out string? problem)
    {
        problem = null;
        try
        {
            var addIn = inventor.ApplicationAddIns.ItemById[ClientId];
            if (!addIn.Activated) { problem = "iLogic Add-In ni aktiviran."; return null; }
            if (addIn.Automation is not { } automation) { problem = "iLogic ne vrne Automation objekta."; return null; }
            return new ILogic(automation);
        }
        catch (COMException ex)
        {
            problem = $"iLogic Add-In ni najden ({ex.Message}).";
            return null;
        }
    }

    public bool RulesOnEventsEnabled
    {
        get => (bool)Get("RulesOnEventsEnabled")!;
        set => _automation.GetType().InvokeMember("RulesOnEventsEnabled", BindingFlags.SetProperty, null, _automation, [value]);
    }

    /// <summary>Zažene zunanje pravilo (iz map External Rules v iLogic konfiguraciji) na danem dokumentu.</summary>
    public void RunExternalRule(global::Inventor.Document document, string ruleName)
    {
        try
        {
            _automation.GetType().InvokeMember("RunExternalRule", BindingFlags.InvokeMethod, null, _automation, [document, ruleName]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new InvalidOperationException($"iLogic pravilo {ruleName}: {ex.InnerException.Message}", ex.InnerException);
        }
    }

    private object? Get(string property) =>
        _automation.GetType().InvokeMember(property, BindingFlags.GetProperty, null, _automation, null);
}
