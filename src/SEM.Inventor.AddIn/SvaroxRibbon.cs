using System.Runtime.InteropServices;
using Inventor;
using SEM.Core;
using SEM.Logging;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Zavihek SVAROX (SRS 25). Doda se v ribbon brez dokumenta (ZeroDoc) ter v Part, Assembly in Drawing,
/// da je dostopen vedno. Ukazi poznejših faz so do takrat skriti (D30).
/// </summary>
internal sealed class SvaroxRibbon(global::Inventor.Application inventor, AddInContext context) : IDisposable
{
    private const string Module = AddInContext.Module;
    private const string TabId = "id_TabSvarox";
    private const string PanelId = "id_PanelSvaroxMain";

    // Imena ribbonov po Inventor API (UserInterfaceManager.Ribbons).
    private static readonly string[] RibbonNames = ["ZeroDoc", "Part", "Assembly", "Drawing"];

    private readonly List<(ButtonDefinition Button, ButtonDefinitionSink_OnExecuteEventHandler Handler)> _buttons = [];
    private readonly List<string> _ribbonsWithTab = [];

    public void Create()
    {
        var launch = AddButton("Engineering Manager", "id_SvaroxEngineeringManager",
            "Zažene Engineering Manager (ali ga prikliče, če že teče).", Icons.Logo(), _ => Commands.LaunchApplication(context));
        var open = AddButton("Odpri projekt", "id_SvaroxOpenProject",
            "Izberi projekt iz registra in ga aktiviraj v Inventorju (IPJ). Zahteva zaprte dokumente.",
            Icons.Create(Icons.OpenFolder, Icons.Gold, System.Drawing.Color.Black), _ => Commands.OpenProject(context));
        var assembly = AddButton("Sestav projekta", "id_SvaroxProjectAssembly",
            "Ustvari sestav aktivnega projekta iz predloge: glavni sestav, chute in link podsestavi (D36). Obstoječih datotek ne prepiše.",
            Icons.Create(Icons.Assembly, Icons.Gold, System.Drawing.Color.Black), _ => ProjectAssemblyCommands.CreateForActiveProject(context));
        var document = AddButton("Dokument", "id_SvaroxDocument",
            "Pregled aktivnega dokumenta: lokacija (projekt/knjižnica), Model States, material, iProperties. Samo branje.",
            Icons.Create(Icons.Document, Icons.Blue), _ => Commands.ShowDocument(context));
        var references = AddButton("Reference", "id_SvaroxReferences",
            "Reference sestava ali risbe: izvor datotek (projekt, knjižnica, Content Center, drugje), manjkajoče, drevo. Samo branje.",
            Icons.Create(Icons.Link, Icons.Purple), _ => Commands.ShowReferences(context));
        var register = AddButton("Registriraj", "id_SvaroxRegister",
            "Registriraj odprti sestav/kos in njegove reference v register dokumentov projekta. CAD datoteke se ne spreminjajo.",
            Icons.Create(Icons.Library, Icons.Teal), _ => Commands.RegisterDocuments(context));
        var release = AddButton("Izdaj", "id_SvaroxRelease",
            "Izdaj odprti razvojni kos v knjižnico: ERP številka, kopija modela in risbe v 01_Master_modeli. Razvojne datoteke se ne spremenijo.",
            Icons.Create(Icons.Lock, Icons.Red), _ => Commands.ReleaseDocument(context));
        var revision = AddButton("Nova revizija", "id_SvaroxRevision",
            "Začni novo revizijo izdanega razvojnega kosa (v registru nazaj v razvoj). Datoteke se ne spremenijo.",
            Icons.Create(Icons.Edit, Icons.Orange), _ => Commands.StartRevision(context));
        var linkDimensions = AddButton("Kote linka", "id_SvaroxLinkDimensions",
            "Povezovanje kot linka s parametri kalkulatorja (D40): seznam kot, osvetlitev, shema linka, predlogi po vrednostih iz izračuna ali Excela. Dokument se samo posodobi – shraniš ga sam.",
            Icons.Create(Icons.Ruler, Icons.Teal), _ => LinkDimensionCommands.Show(context));
        var diagnostics = AddButton("Diagnostika", "id_SvaroxDiagnostics",
            "Diagnostika Add-Ina: Inventor, konfiguracija, baza, aktivni projekt, Application Options.",
            Icons.Create(Icons.Diagnostics, Icons.Green), _ => Commands.ShowDiagnostics(context));

        var ui = inventor.UserInterfaceManager;
        foreach (var name in RibbonNames)
        {
            try
            {
                var ribbon = ui.Ribbons[name];
                var tab = FindTab(ribbon) ?? ribbon.RibbonTabs.Add(AppInfo.Profile is null ? "SVAROX" : $"SVAROX {AppInfo.Profile.ToUpperInvariant()}", TabId, AddInIds.ClientId, "", false, false);
                var panel = FindPanel(tab) ?? tab.RibbonPanels.Add("Engineering Manager", PanelId, AddInIds.ClientId, "", false);
                panel.CommandControls.AddButton(launch, true, true, "", false);
                panel.CommandControls.AddButton(open, true, true, "", false);
                panel.CommandControls.AddButton(assembly, true, true, "", false);
                panel.CommandControls.AddButton(document, true, true, "", false);
                panel.CommandControls.AddButton(references, true, true, "", false);
                panel.CommandControls.AddButton(register, true, true, "", false);
                panel.CommandControls.AddButton(release, true, true, "", false);
                panel.CommandControls.AddButton(revision, true, true, "", false);
                if (name is "Part" or "Assembly") panel.CommandControls.AddButton(linkDimensions, true, true, "", false);
                panel.CommandControls.AddButton(diagnostics, true, true, "", false);
                _ribbonsWithTab.Add(name);
            }
            catch (Exception ex)
            {
                context.Logger.Error(Module, "Ribbon", $"Zavihka SVAROX ni bilo mogoče dodati v ribbon »{name}«.", ex);
            }
        }
        context.Logger.Info(Module, "Ribbon", $"Zavihek SVAROX v: {string.Join(", ", _ribbonsWithTab)}.");
    }

    private ButtonDefinition AddButton(string displayName, string internalName, string description,
        (object Small, object Large) icons, Action<NameValueMap> execute)
    {
        var definitions = inventor.CommandManager.ControlDefinitions;
        ButtonDefinition button;
        try
        {
            button = (ButtonDefinition)definitions[internalName];
        }
        catch (COMException)
        {
            button = definitions.AddButtonDefinition(displayName, internalName, CommandTypesEnum.kNonShapeEditCmdType,
                AddInIds.ClientId, description, description, icons.Small, icons.Large,
                ButtonDisplayEnum.kAlwaysDisplayText);
        }

        ButtonDefinitionSink_OnExecuteEventHandler handler = ctx =>
        {
            try { execute(ctx); }
            catch (Exception ex)
            {
                context.Logger.Error(Module, internalName, "Napaka pri izvedbi ukaza.", ex);
                System.Windows.Forms.MessageBox.Show($"Napaka: {ex.Message}\n\nPodrobnosti so v logu.", "SVAROX",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            }
        };
        button.OnExecute += handler;
        _buttons.Add((button, handler));
        return button;
    }

    private static RibbonTab? FindTab(Ribbon ribbon)
    {
        foreach (RibbonTab tab in ribbon.RibbonTabs)
            if (tab.InternalName == TabId) return tab;
        return null;
    }

    private static RibbonPanel? FindPanel(RibbonTab tab)
    {
        foreach (RibbonPanel panel in tab.RibbonPanels)
            if (panel.InternalName == PanelId) return panel;
        return null;
    }

    public void Dispose()
    {
        foreach (var (button, handler) in _buttons)
        {
            try
            {
                button.OnExecute -= handler;
                button.Delete();
            }
            catch (Exception ex) { context.Logger.Warning(Module, "Ribbon", $"Gumb {button.InternalName}: {ex.Message}"); }
        }
        _buttons.Clear();

        foreach (var name in _ribbonsWithTab)
        {
            try
            {
                if (FindTab(inventor.UserInterfaceManager.Ribbons[name]) is { } tab)
                    tab.Delete();
            }
            catch (Exception ex) { context.Logger.Warning(Module, "Ribbon", $"Zavihek v »{name}«: {ex.Message}"); }
        }
        _ribbonsWithTab.Clear();
    }
}
