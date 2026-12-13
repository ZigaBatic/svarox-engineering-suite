using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using AssemblyDocument = Inventor.AssemblyDocument;
using Document = Inventor.Document;
using SEM.Database;
using SEM.Logging;
using SEM.Projects;
using DocumentTypeEnum = Inventor.DocumentTypeEnum;

namespace SEM.Inventor.AddIn;

/// <summary>Sestav projekta iz predloge (D36): gumb »Sestav projekta« in ponudba ob odprtju projekta brez glavnega sestava.</summary>
internal static class ProjectAssemblyCommands
{
    private const string Module = AddInContext.Module;

    private static ProjectAssemblyService? Service(AddInContext context, bool forWriting)
    {
        context.ReloadConfiguration();
        if (!DatabaseProbe.Probe(context.DatabaseFile).Ok) return null;
        IAuditTrail audit = forWriting ? context.AuditTrail() : NullAudit.Instance;
        return new ProjectAssemblyService(context.Configuration, context.Paths, context.ProjectService(), audit, context.Logger);
    }

    /// <summary>Po aktivaciji projekta: če predloga ima sestav in glavni sestav ne obstaja, ga ponudi (nič ne naredi brez potrditve).</summary>
    public static void OfferIfMissing(AddInContext context, string projectId)
    {
        try
        {
            var service = Service(context, forWriting: false);
            var project = context.ProjectService().Projects(includeClosed: true).FirstOrDefault(p => p.ProjectID == projectId);
            if (service is null || project is null) return;
            if (service.MainAssemblyFile(project) is not { } main || File.Exists(main)) return;
            if (Dialogs.Confirm($"Projekt {project.ProjectNumber} nima glavnega sestava ({System.IO.Path.GetFileName(main)}).\n\nUstvarim sestav projekta iz predloge?"))
                Create(context, project.ProjectID);
        }
        catch (Exception ex) { context.Logger.Error(Module, "ProjectAssembly", "Ponudba sestava projekta ni uspela.", ex); }
    }

    /// <summary>Gumb »Sestav projekta«: aktivni projekt Inventorja.</summary>
    public static void CreateForActiveProject(AddInContext context)
    {
        context.ReloadConfiguration();
        if (context.ProfileError is not null) { Dialogs.Warning(context.ProfileError); return; }
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok) { Dialogs.Warning($"Register ni dosegljiv.\n\n{probe.Error}"); return; }
        string? ipj = null;
        try { ipj = context.Inventor.DesignProjectManager.ActiveDesignProject?.FullFileName; } catch (COMException) { }
        var project = context.ProjectService().FindByIpj(ipj);
        if (project is null)
        {
            Dialogs.Info("Aktivni projekt Inventorja ni v registru.\n\nNajprej odpri projekt (gumb »Odpri projekt«).");
            return;
        }
        Create(context, project.ProjectID);
    }

    private static void Create(AddInContext context, string projectId)
    {
        var inv = context.Inventor;
        var service = Service(context, forWriting: true);
        if (service is null) { Dialogs.Warning("Register ni dosegljiv."); return; }
        var plan = service.Prepare(projectId);
        if (plan is null) { Dialogs.Warning("Projekt ni v registru."); return; }

        using (var form = new AssemblyForm(plan, n => service.Prepare(projectId, n)!))
        {
            if (form.ShowDialog(Dialogs.OwnerOf(inv.MainFrameHWND)) != DialogResult.OK) return;
            plan = form.Plan;
        }
        if (!plan.CanCreate) { Dialogs.Warning(string.Join("\n", plan.Errors)); return; }

        ILogic? ilogic = ILogic.Find(inv, out _);
        var r = service.Create(plan, new InventorAssemblyWriter(inv, ilogic), context.User.Account);
        if (!r.IsSuccess) { Dialogs.Warning(r.Error!.Message); return; }
        inv.Documents.Open(plan.Main!.File, true);
        Dialogs.Info($"Sestav projekta {plan.Project.ProjectNumber} je ustvarjen ({r.Value!.Count} sestavov, chutov {plan.Chutes}).\n\n" +
                     "Podsestavi so v izhodišču in fiksirani – položaje določiš sam.");
    }

    private sealed class NullAudit : IAuditTrail
    {
        public static readonly NullAudit Instance = new();
        public void Record(AuditEvent auditEvent) { }
    }

    /// <summary>Okno: število chutov in predogled strukture.</summary>
    private sealed class AssemblyForm : Form
    {
        private readonly Func<int, ProjectAssemblyPlan> _prepare;
        private readonly TextBox _preview = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
        private readonly NumericUpDown _chutes = new() { Minimum = 1, Maximum = ProjectAssemblyService.MaxChutes, Width = 60 };
        private readonly Button _ok = new() { Text = "Ustvari", DialogResult = DialogResult.OK, AutoSize = true };

        public AssemblyForm(ProjectAssemblyPlan plan, Func<int, ProjectAssemblyPlan> prepare)
        {
            _prepare = prepare;
            Plan = plan;
            Text = $"Sestav projekta – {plan.Project.ProjectNumber}";
            Size = new Size(760, 520);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8) };
            top.Controls.Add(new Label { Text = "Število chutov:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            _chutes.Value = plan.Chutes;
            _chutes.ValueChanged += (_, _) => { Plan = _prepare((int)_chutes.Value); Show(); };
            top.Controls.Add(_chutes);
            top.Controls.Add(new Label
            {
                Text = plan.Project.TypeCode == "DEV" ? "(razvojni projekt: 1, dual feed 2)" : "(strankin projekt: po številu orožij)",
                AutoSize = true, Margin = new Padding(12, 6, 0, 0),
            });
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
            buttons.Controls.Add(new Button { Text = "Prekliči", DialogResult = DialogResult.Cancel, AutoSize = true });
            buttons.Controls.Add(_ok);
            Controls.Add(_preview);
            Controls.Add(top);
            Controls.Add(buttons);
            AcceptButton = _ok;
            Show();
        }

        public ProjectAssemblyPlan Plan { get; private set; }

        private new void Show()
        {
            var sb = new StringBuilder();
            if (Plan.Errors.Count > 0)
            {
                sb.AppendLine("NI MOGOČE USTVARITI:");
                foreach (var e in Plan.Errors) sb.AppendLine("  • " + e);
                sb.AppendLine();
            }
            if (Plan.Main is { } main)
            {
                sb.AppendLine($"Mapa: {System.IO.Path.GetDirectoryName(main.File)}");
                sb.AppendLine($"Predloga: {Plan.TemplateFile}");
                sb.AppendLine();
                void Line(AssemblyNode n, int depth)
                {
                    sb.Append(new string(' ', depth * 4)).Append(System.IO.Path.GetFileName(n.File)).Append("   ").AppendLine(n.DescriptionSlo);
                    foreach (var c in n.Children) Line(c, depth + 1);
                }
                Line(main, 0);
                sb.AppendLine();
                sb.AppendLine("Strankin model (postaja, kupola) dodaš v glavni sestav sam.");
            }
            _preview.Text = sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
            _ok.Enabled = Plan.CanCreate;
        }
    }
}

/// <summary>
/// Ustvari sestave iz predloge prek Inventorja (D36): Documents.Add(predloga) → podsestavi (Occurrences.Add v izhodišče, Grounded)
/// → iProperties (Part Number, Description = Description_SLO, Description_SLO/ENG) → SaveAs. Med ustvarjanjem so iLogic dogodki izklopljeni.
/// </summary>
internal sealed class InventorAssemblyWriter(global::Inventor.Application inventor, ILogic? ilogic) : IAssemblyCadWriter
{
    private const string DesignTracking = "Design Tracking Properties";
    private const string Custom = "Inventor User Defined Properties";

    public void Create(string templateFile, IReadOnlyList<AssemblyNode> bottomUp)
    {
        var silent = inventor.SilentOperation;
        bool? events = null;
        try { events = ilogic?.RulesOnEventsEnabled; } catch (Exception) { }
        inventor.SilentOperation = true;
        if (events is not null) ilogic!.RulesOnEventsEnabled = false;
        try
        {
            foreach (var node in bottomUp)
            {
                var doc = (AssemblyDocument)inventor.Documents.Add(DocumentTypeEnum.kAssemblyDocumentObject, templateFile, false);
                try
                {
                    foreach (var child in node.Children)
                    {
                        var occ = doc.ComponentDefinition.Occurrences.Add(child.File, inventor.TransientGeometry.CreateMatrix());
                        occ.Grounded = true;
                    }
                    var tracking = doc.PropertySets[DesignTracking];
                    tracking["Part Number"].Value = node.PartNumber;
                    tracking["Description"].Value = node.DescriptionSlo ?? "";
                    Set(doc, "Description_SLO", node.DescriptionSlo ?? "");
                    Set(doc, "Description_ENG", node.DescriptionEng ?? "");
                    doc.SaveAs(node.File, false);
                }
                finally { doc.Close(true); }
            }
        }
        finally
        {
            inventor.SilentOperation = silent;
            if (events is not null) ilogic!.RulesOnEventsEnabled = events.Value;
        }
    }

    private static void Set(AssemblyDocument doc, string name, string value)
    {
        var ps = doc.PropertySets[Custom];
        try { ps[name].Value = value; }
        catch (COMException) { ps.Add(value, name); }
    }
}
