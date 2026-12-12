using System.Runtime.InteropServices;
using Inventor;
using SEM.Logging;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Vstopna točka Add-Ina (SRS 25). Inventor ga naloži prek <c>SEM.Inventor.AddIn.addin</c> (ClassId = Guid spodaj).
/// Napaka v Add-Inu nikoli ne sme ustaviti Inventorja: vse je ujeto in zapisano v log.
/// </summary>
[Guid(AddInIds.ClassId)]
[ComVisible(true)]
public sealed class StandardAddInServer : ApplicationAddInServer
{
    private const string Module = "AddIn";

    private global::Inventor.Application? _inventor;
    private AddInContext? _context;
    private SvaroxRibbon? _ribbon;
    private PipeHost? _pipe;

    public void Activate(ApplicationAddInSite addInSiteObject, bool firstTime)
    {
        try
        {
            _inventor = addInSiteObject.Application;
            _context = AddInContext.Start(_inventor);
            _ribbon = new SvaroxRibbon(_inventor, _context);
            _ribbon.Create();
            _pipe = new PipeHost(_context);
            _context.Logger.Info(Module, "Activate",
                $"Add-In aktiviran (Inventor {_inventor.SoftwareVersion.DisplayVersion}, firstTime={firstTime}).");
        }
        catch (Exception ex)
        {
            AddInContext.LogStartupFailure(_context, ex);
        }
    }

    public void Deactivate()
    {
        try
        {
            _pipe?.Dispose();
            _ribbon?.Dispose();
            _context?.Logger.Info(Module, "Deactivate", "Add-In deaktiviran.");
        }
        catch (Exception ex)
        {
            _context?.Logger.Error(Module, "Deactivate", "Napaka pri deaktivaciji.", ex);
        }
        finally
        {
            _pipe = null;
            _ribbon = null;
            _context = null;
            if (_inventor is not null)
                Marshal.ReleaseComObject(_inventor);
            _inventor = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    // Zastarelo v API (nadomeščeno z ControlDefinitions) – Inventor ga kliče samo pri starih Add-Inih.
    public void ExecuteCommand(int commandID) { }

    public object? Automation => null;
}

internal static class AddInIds
{
    public const string ClassId = "1E2FA583-FE1B-46E4-83DD-BBC7C3CE1CA4";
    public const string ClientId = "{" + ClassId + "}";
}
