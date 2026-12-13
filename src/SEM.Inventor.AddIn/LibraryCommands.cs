using System.Runtime.InteropServices;
using SEM.Core.Ipc;
using SEM.Database;
using SEM.Logging;
using SEM.Projects.Documents;
using DocumentTypeEnum = Inventor.DocumentTypeEnum;
using PrivateEventTypeEnum = Inventor.PrivateEventTypeEnum;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Ukazi strani »Knjižnica« v Engineering Managerju (04d-2, D31). Add-In še enkrat preveri v registru, da je datoteka
/// veljaven knjižnični kos – nadomeščeni kosi se ne vstavljajo (D17).
/// </summary>
internal static class LibraryCommands
{
    private const string Module = AddInContext.Module;
    private const string PlaceComponentCmd = "AssemblyPlaceComponentCmd";

    /// <summary>
    /// Place Component z izbrano datoteko: CommandManager.PostPrivateEvent(kFileNameEvent) poda ime datoteke ukazu
    /// (dokumentirano: ukaz najprej pogleda Inventorjev interni odložišče), Execute2(false) ga zažene asinhrono –
    /// kos ostane na kurzorju, uporabnik ga postavi.
    /// </summary>
    public static PipeResponse PlaceComponent(AddInContext context, string path)
    {
        var item = Validate(context, path, modelOnly: true, out var error);
        if (item is null) return error!;

        var inv = context.Inventor;
        var doc = inv.ActiveDocument;
        if (doc is null || doc.DocumentType != DocumentTypeEnum.kAssemblyDocumentObject)
            return new(PipeStatus.Blocked, "V Inventorju ni aktivnega sestava.\n\nOdpri sestav, v katerega želiš vstaviti kos, in poskusi znova.");

        inv.CommandManager.PostPrivateEvent(PrivateEventTypeEnum.kFileNameEvent, item.Model);
        inv.CommandManager.ControlDefinitions[PlaceComponentCmd].Execute2(false);
        Foreground(inv);
        context.Logger.Info(Module, "PlaceComponent", $"{item.Row.ErpNumber} rev. {item.Row.RevisionNumber} → {doc.DisplayName}");
        return new(PipeStatus.Ok, $"{item.Row.ErpNumber} je na kurzorju v sestavu {doc.DisplayName} – postavi ga v Inventorju.");
    }

    /// <summary>Odpre knjižnični model ali risbo; datoteka je samo za branje (D32), zato je ni mogoče shraniti.</summary>
    public static PipeResponse Open(AddInContext context, string path)
    {
        var item = Validate(context, path, modelOnly: false, out var error);
        if (item is null) return error!;

        var inv = context.Inventor;
        var doc = inv.Documents.Open(Path.GetFullPath(path), true);
        doc.Activate();
        Foreground(inv);
        context.Logger.Info(Module, "OpenLibrary", path);
        return new(PipeStatus.Ok, $"Odprto v Inventorju: {Path.GetFileName(path)} (samo za branje).");
    }

    private static LibraryItem? Validate(AddInContext context, string path, bool modelOnly, out PipeResponse? error)
    {
        error = null;
        context.ReloadConfiguration();
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok)
        {
            error = new(PipeStatus.Error, $"Register ni dosegljiv. {probe.Error}");
            return null;
        }
        var library = new LibraryService(context.Paths, new SqliteDatabaseProvider(context.DatabaseFile, readOnly: true));
        var r = library.Validate(path, modelOnly);
        if (r.IsSuccess) return r.Value;
        context.Logger.Warning(Module, "Library", r.Error!.Message);
        error = new(PipeStatus.Blocked, r.Error.Message);
        return null;
    }

    private static void Foreground(global::Inventor.Application inv)
    {
        try
        {
            var hwnd = (IntPtr)inv.MainFrameHWND;
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
            SetForegroundWindow(hwnd);
        }
        catch (COMException) { }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
}
