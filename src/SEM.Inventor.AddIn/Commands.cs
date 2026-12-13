using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using DocumentTypeEnum = Inventor.DocumentTypeEnum;
using SEM.Core;
using SEM.Core.Ipc;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;
using SEM.Projects.Documents;

namespace SEM.Inventor.AddIn;

/// <summary>Ukazi zavihka SVAROX (03a). Samo branje – Add-In v tej fazi ničesar ne spreminja (D30).</summary>
internal static class Commands
{
    private const string Module = AddInContext.Module;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    /// <summary>
    /// Engineering Manager na aktivnem projektu (03e): če teče, mu prek pipe-a pošlje projekt in prikaže okno;
    /// sicer ga zažene z argumentom <c>--project &lt;ProjectID&gt;</c>.
    /// </summary>
    public static void LaunchApplication(AddInContext context)
    {
        string? projectId = null;
        try
        {
            context.ReloadConfiguration();
            if (DatabaseProbe.Probe(context.DatabaseFile).Ok)
                projectId = context.ProjectService().FindByIpj(ActiveIpj(context.Inventor))?.ProjectID;
        }
        catch (Exception ex) { context.Logger.Warning(Module, "LaunchApplication", $"Aktivni projekt ni določen: {ex.Message}"); }

        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AddInContext.ApplicationExeName))
            .FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (running is not null)
        {
            var response = Task.Run(() => LocalPipe.SendAsync(LocalPipe.ApplicationPipeName(context.User.Account),
                new PipeRequest(PipeCommands.ShowProject, projectId), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5))).GetAwaiter().GetResult();
            ShowWindow(running.MainWindowHandle, SW_RESTORE);
            SetForegroundWindow(running.MainWindowHandle);
            context.Logger.Info(Module, "LaunchApplication",
                $"Engineering Manager že teče – okno prikazano, projekt {projectId ?? "–"} ({response?.Status ?? "brez odgovora"}).");
            return;
        }

        var exe = context.FindApplicationExe();
        if (exe is null)
        {
            context.Logger.Warning(Module, "LaunchApplication", "EngineeringManager.exe ni najden.");
            Dialogs.Warning(
                "Engineering Manager ni najden.\n\n" +
                $"Iskano: {AddInContext.SettingsFileName} (EngineeringManagerExe), mapa Add-Ina in nadrejena mapa:\n{context.AddInDirectory}");
            return;
        }

        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        if (projectId is not null)
        {
            start.ArgumentList.Add("--project");
            start.ArgumentList.Add(projectId);
        }
        Process.Start(start);
        context.Logger.Info(Module, "LaunchApplication", $"Zagnan {exe} (projekt {projectId ?? "–"}).");
    }

    /// <summary>
    /// 03b: izbira projekta iz registra → preverjanje IPJ (D27) → dodajanje na seznam projektov (DesignProjects.AddExisting,
    /// enako kot Browse) → aktivacija (DesignProject.Activate). Privzeti projekt Inventorja se ne spremeni.
    /// Dokumentov Add-In nikoli ne zapira (SRS 14).
    /// </summary>
    public static void OpenProject(AddInContext context)
    {
        context.ReloadConfiguration();
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok)
        {
            Dialogs.Warning($"Register projektov ni dosegljiv.\n\n{probe.Error}");
            return;
        }

        var inv = context.Inventor;
        var service = context.ProjectService();
        var activeIpj = ActiveIpj(inv);
        var active = service.FindByIpj(activeIpj);

        ProjectListRow? selected;
        using (var form = new ProjectPickerForm(service.Projects, active?.ProjectID))
        {
            if (form.ShowDialog(Dialogs.OwnerOf(inv.MainFrameHWND)) != System.Windows.Forms.DialogResult.OK) return;
            selected = form.Selected;
        }
        if (selected is null) return;

        var result = ActivateProject(context, selected.ProjectID, force: false, source: "Ribbon");
        if (result.Status == PipeStatus.NeedsConfirmation && Dialogs.Confirm(result.Message))
            result = ActivateProject(context, selected.ProjectID, force: true, source: "Ribbon");
        if (result.Status == PipeStatus.Ok)
        {
            Dialogs.Info(result.Message);
            ProjectAssemblyCommands.OfferIfMissing(context, selected.ProjectID);
        }
        else if (result.Status != PipeStatus.NeedsConfirmation) Dialogs.Warning(result.Message);
    }

    /// <summary>
    /// Aktivacija projekta (03b/03e) – skupna za gumb in zahtevo iz aplikacije (D31). Brez oken:
    /// opozorila IPJ vrne kot CONFIRM (klicatelj vpraša uporabnika in ponovi s <paramref name="force"/>).
    /// Ob odprtih dokumentih BLOCKED – dokumentov nikoli ne zapira.
    /// </summary>
    public static PipeResponse ActivateProject(AddInContext context, string projectId, bool force, string source)
    {
        context.ReloadConfiguration();
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok) return new(PipeStatus.Error, $"Register projektov ni dosegljiv. {probe.Error}");

        var inv = context.Inventor;
        var plan = context.ProjectService().Prepare(projectId);
        if (plan is null) return new(PipeStatus.Error, "Projekt ni v registru.");

        var name = $"{plan.Project.ProjectNumber} – {plan.Project.Title}";
        if (!plan.CanOpen)
        {
            context.Logger.Warning(Module, "OpenProject", $"{name}: {string.Join(" | ", plan.Errors.Select(e => e.Detail))}");
            return new(PipeStatus.Blocked, $"Projekta {name} ni mogoče odpreti:\n\n• " + string.Join("\n• ", plan.Errors.Select(e => e.Detail)));
        }
        var warnings = plan.Warnings.ToList();
        if (warnings.Count > 0 && !force)
            return new(PipeStatus.NeedsConfirmation,
                $"IPJ projekta {name} ima opozorila:\n\n• " + string.Join("\n• ", warnings.Select(w => w.Detail)) + "\n\nVseeno aktiviram?");

        var activeIpj = ActiveIpj(inv);
        if (activeIpj is not null && SamePath(activeIpj, plan.IpjFile!))
            return new(PipeStatus.Ok, $"Projekt {name} je že aktiven v Inventorju.");

        var open = inv.Documents.Count;
        if (open > 0)
        {
            context.Logger.Info(Module, "OpenProject", $"{name}: ustavljeno – odprtih dokumentov {open}.");
            return new(PipeStatus.Blocked,
                $"V Inventorju je odprtih dokumentov: {open}.\n\nZapri vse dokumente in poskusi znova.\n(Add-In dokumentov ne zapira sam.)");
        }

        using var op = context.Logger.BeginOperation(Module, "OpenProject", project: plan.Project.ProjectNumber);
        var designProject = inv.DesignProjectManager.DesignProjects.AddExisting(plan.IpjFile!);
        designProject.Activate(false); // SetAsDefaultProject = false (dogovor 03b)
        var now = ActiveIpj(inv);
        if (now is null || !SamePath(now, plan.IpjFile!))
        {
            op.Fail($"Aktivni IPJ po aktivaciji: {now ?? "–"}");
            return new(PipeStatus.Error, $"Aktivacija ni uspela. Aktivni projekt: {now ?? "–"}");
        }
        op.Complete($"Aktiviran {plan.IpjFile} (prej {activeIpj ?? "–"}, vir {source}).");
        context.Audit(new AuditEvent(Module, "PROJECT_ACTIVATE", "OK")
        {
            EntityType = "Project",
            EntityId = plan.Project.ProjectID,
            ProjectId = plan.Project.ProjectID,
            Details = new { plan.Project.ProjectNumber, Ipj = plan.IpjFile, Previous = activeIpj, SetAsDefault = false, Source = source },
        });
        return new(PipeStatus.Ok, $"Projekt {name} je aktiven v Inventorju.\n\n{plan.IpjFile}");
    }

    /// <summary>03c: pregled aktivnega dokumenta – lokacija, Model States, material, iProperties (samo branje, D30).</summary>
    public static void ShowDocument(AddInContext context)
    {
        var inv = context.Inventor;
        var doc = inv.ActiveEditDocument ?? inv.ActiveDocument;
        if (doc is null)
        {
            Dialogs.Info("Ni odprtega dokumenta.");
            return;
        }

        context.ReloadConfiguration();
        using var op = context.Logger.BeginOperation(Module, "ShowDocument", document: doc.FullFileName);
        var snapshot = DocumentReader.Read(doc);
        var r = new Report();
        r.Raw($"{doc.DisplayName}   {DateTime.Now:dd. MM. yyyy HH:mm}");
        if (inv.ActiveDocument is { } top && !ReferenceEquals(top, doc) && top.FullFileName != doc.FullFileName)
            r.Raw($"(urejanje na mestu v sestavu {top.DisplayName})");

        r.Section("Dokument");
        r.Info("Vrsta", KindName(snapshot.Kind));
        r.Info("Datoteka", snapshot.FullFileName ?? "ni shranjen");
        if (snapshot.Dirty) r.Info("Spremembe", "neshranjene spremembe");
        if (snapshot.Material is not null) r.Info("Material", snapshot.Material);
        if (snapshot.ModelStates.Count > 0)
            r.Info("Model State", $"{snapshot.ActiveModelState} (vseh: {snapshot.ModelStates.Count}: {string.Join(", ", snapshot.ModelStates)})");

        r.Section("Preverjanje");
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        var required = context.Configuration.GetStringList(CadDocumentInspector.RequiredCustomKey);
        if (probe.Ok)
        {
            var inspector = new CadDocumentInspector(context.Paths, context.ProjectService(), required);
            foreach (var c in inspector.Analyze(snapshot, ActiveIpj(inv)).Checks)
                Add(r, c);
        }
        else r.Warn("Register", $"ni dosegljiv – {probe.Error}");

        r.Section("iProperties – Project / Summary");
        foreach (var name in new[] { "Part Number", "Description", "Stock Number", "Vendor", "Project", "Designer" })
            r.Info(name, snapshot.Get(CadDocumentSnapshot.DesignTracking, name));
        r.Info("Revision Number", snapshot.Get(CadDocumentSnapshot.Summary, "Revision Number"));

        r.Section("iProperties – Custom");
        var custom = snapshot.Properties.Where(p => p.Set == CadDocumentSnapshot.Custom).ToList();
        foreach (var name in required)
        {
            if (snapshot.Has(CadDocumentSnapshot.Custom, name)) r.Info(name, snapshot.Get(CadDocumentSnapshot.Custom, name));
            else if (snapshot.IsModel) r.Info(name, "— manjka");
        }
        foreach (var p in custom.Where(p => !required.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).OrderBy(p => p.Name))
            r.Info(p.Name, p.Value);

        r.Raw("");
        r.Raw($"Opozoril: {r.Warnings}, napak: {r.Errors}. Samo branje – dokument ni bil spremenjen.");
        op.Complete($"{KindName(snapshot.Kind)}, opozoril {r.Warnings}.");
        Dialogs.ShowText("SVAROX – Dokument", r.Text, inv.MainFrameHWND);
    }

    /// <summary>03d: reference sestava ali risbe – izvor datotek, manjkajoče, drevo (samo branje, D30).</summary>
    public static void ShowReferences(AddInContext context)
    {
        var inv = context.Inventor;
        var doc = inv.ActiveDocument;
        if (doc is null || doc.DocumentType is not (DocumentTypeEnum.kAssemblyDocumentObject or DocumentTypeEnum.kDrawingDocumentObject
                or DocumentTypeEnum.kPartDocumentObject or DocumentTypeEnum.kPresentationDocumentObject))
        {
            Dialogs.Info("Odpri sestav, risbo ali kos.");
            return;
        }

        context.ReloadConfiguration();
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok)
        {
            Dialogs.Warning($"Register projektov ni dosegljiv.\n\n{probe.Error}");
            return;
        }

        using var op = context.Logger.BeginOperation(Module, "ShowReferences", document: doc.FullFileName);
        var read = ReferenceReader.Read(doc);
        var projects = context.ProjectService();
        var inspector = new CadDocumentInspector(context.Paths, projects, []);
        var analyzer = new ReferenceAnalyzer(inspector, projects, inv.FileOptions.ContentCenterPath);
        var report = analyzer.Analyze(read.Files, ActiveIpj(inv));

        var r = new Report();
        r.Raw($"{doc.DisplayName}   {DateTime.Now:dd. MM. yyyy HH:mm}");
        r.Raw($"Datoteka: {(string.IsNullOrEmpty(doc.FullFileName) ? "ni shranjen" : doc.FullFileName)}");

        r.Section($"Povzetek – {report.Entries.Count} referenciranih datotek");
        foreach (var origin in Enum.GetValues<ReferenceOrigin>())
            r.Info(OriginName(origin), report.Count(origin).ToString());

        r.Section("Preverjanje");
        foreach (var c in report.Checks) Add(r, c);

        foreach (var group in report.Entries.GroupBy(e => e.Origin))
        {
            r.Section($"{OriginName(group.Key)} ({group.Count()})");
            foreach (var e in group)
            {
                var count = e.File.Occurrences > 0 ? $"{e.File.Occurrences,3}× " : "     ";
                var pn = e.File.PartNumber is { Length: > 0 } p && !string.Equals(p, Path.GetFileNameWithoutExtension(e.File.FullFileName), StringComparison.OrdinalIgnoreCase)
                    ? $"   (Part Number: {p})" : "";
                r.Raw($"{count}{e.File.FullFileName}{pn}");
            }
        }

        if (read.Tree.Length > 0)
        {
            r.Section("Drevo sestava");
            r.Raw(read.Tree.TrimEnd());
            if (read.TreeTruncated) r.Raw("… (drevo skrajšano)");
        }

        r.Raw("");
        r.Raw($"Napak: {r.Errors}, opozoril: {r.Warnings}. Samo branje – dokumenti niso bili spremenjeni.");
        op.Complete($"Datotek {report.Entries.Count}, manjka {report.Count(ReferenceOrigin.Missing)}, drugje {report.Count(ReferenceOrigin.Other)}.");
        Dialogs.ShowText("SVAROX – Reference", r.Text, inv.MainFrameHWND);
    }

    /// <summary>
    /// 04a: registracija dokumentov odprtega modela in vseh njegovih referenc v register (samo baza, CAD se ne spreminja).
    /// Registrirajo se datoteke v mapi projekta, ki mu pripada odprti dokument.
    /// </summary>
    public static void RegisterDocuments(AddInContext context)
    {
        var inv = context.Inventor;
        var doc = inv.ActiveDocument;
        if (doc is null || doc.DocumentType is not (DocumentTypeEnum.kAssemblyDocumentObject or DocumentTypeEnum.kPartDocumentObject))
        {
            Dialogs.Info("Odpri sestav ali kos, ki ga želiš registrirati.");
            return;
        }
        if (string.IsNullOrEmpty(doc.FullFileName))
        {
            Dialogs.Info("Dokument še ni shranjen.");
            return;
        }

        context.ReloadConfiguration();
        if (context.ProfileError is not null)
        {
            Dialogs.Warning(context.ProfileError);
            return;
        }
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok)
        {
            Dialogs.Warning($"Register projektov ni dosegljiv.\n\n{probe.Error}");
            return;
        }

        var projects = context.ProjectService();
        var (location, project) = new CadDocumentInspector(context.Paths, projects, []).Locate(doc.FullFileName);
        if (location != CadLocation.Project || project is null)
        {
            Dialogs.Warning("Dokument ni v mapi nobenega projekta iz registra – registrirajo se samo dokumenti projektov.");
            return;
        }

        var all = new List<global::Inventor.Document> { doc };
        foreach (global::Inventor.Document d in doc.AllReferencedDocuments) all.Add(d);
        var models = all.Where(d => d.DocumentType is DocumentTypeEnum.kPartDocumentObject or DocumentTypeEnum.kAssemblyDocumentObject).ToList();
        var dirty = models.Count(d => d.Dirty);
        var question = $"Registriram dokumente v projekt {project.ProjectNumber} – {project.Title}?\n\n" +
                       $"Modelov (odprti + reference): {models.Count}. Registrirajo se samo tisti v mapi projekta.\n" +
                       "CAD datoteke se ne spreminjajo – zapiše se samo register (številka, opis, revizija, Model States, kontrolna vsota)." +
                       (dirty > 0 ? $"\n\nPOZOR: {dirty} dokumentov ima neshranjene spremembe – kontrolna vsota velja za shranjeno datoteko." : "");
        if (!Dialogs.Confirm(question)) return;

        var captures = models.Select(d => new DocumentCapture(DocumentReader.Read(d), DirectReferences(d))).ToList();
        var service = new DocumentRegisterService(context.Paths, context.WritableDatabase(), projects, context.AuditTrail(), context.Logger);
        var result = service.Register(project.ProjectID, captures, context.User.Account);
        if (!result.IsSuccess)
        {
            Dialogs.Warning(result.Error!.Message);
            return;
        }

        var report = result.Value!;
        var r = new Report();
        r.Raw($"Projekt {report.ProjectNumber}   {DateTime.Now:dd. MM. yyyy HH:mm}");
        r.Section($"Novi ({report.Added.Count})");
        foreach (var i in report.Added) r.Ok(i.Number, i.Result);
        r.Section($"Posodobljeni ({report.Updated.Count})");
        foreach (var i in report.Updated) r.Ok(i.Number, i.Result);
        r.Section($"Izpuščeni ({report.Skipped.Count})");
        foreach (var i in report.Skipped) r.Info(i.Number, $"{i.Result} – {i.File}");
        if (report.Warnings.Count > 0)
        {
            r.Section("Opozorila");
            foreach (var w in report.Warnings) r.Warn("Dokument", w);
        }
        r.Raw("");
        r.Raw("CAD datoteke niso bile spremenjene. Register je viden v Engineering Managerju (stran Dokumenti).");
        Dialogs.ShowText("SVAROX – Registracija dokumentov", r.Text, inv.MainFrameHWND);
    }

    /// <summary>
    /// 04b: izdaja odprtega razvojnega kosa v knjižnico (D15/D32). Prvi ukaz, ki piše CAD datoteke – samo nove
    /// kopije v knjižnici; razvojne datoteke ostanejo nespremenjene (preverjeno s SHA-256).
    /// </summary>
    public static void ReleaseDocument(AddInContext context)
    {
        var inv = context.Inventor;
        var doc = inv.ActiveDocument;
        if (doc is null || doc.DocumentType != DocumentTypeEnum.kPartDocumentObject)
        {
            Dialogs.Info("Odpri razvojni kos (.ipt), ki ga želiš izdati v knjižnico.");
            return;
        }
        context.ReloadConfiguration();
        if (context.ProfileError is not null)
        {
            Dialogs.Warning(context.ProfileError);
            return;
        }
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok)
        {
            Dialogs.Warning($"Register ni dosegljiv.\n\n{probe.Error}");
            return;
        }

        var projects = context.ProjectService();
        var db = context.WritableDatabase();
        var service = new DocumentReleaseService(context.Configuration, context.Paths, db, projects, context.AuditTrail(), context.Logger);
        var plan = service.Prepare(DocumentReader.Read(doc), DirectReferences(doc));

        // Razvojna risba mora biti zaprta – sicer bi preusmeritev spremenila dokument, ki ga ima uporabnik odprtega.
        // Pri spremembi tudi knjižnični datoteki veljavne izdaje (zamenljiva sprememba ju premakne v _Revizije).
        var mustBeClosed = new[] { plan.SourceDrawing }.Concat(plan.CurrentReleaseFiles ?? []).OfType<string>().ToList();
        foreach (global::Inventor.Document open in inv.Documents)
        {
            var hit = mustBeClosed.FirstOrDefault(f => string.Equals(open.FullFileName, f, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
                plan = plan with { Errors = [.. plan.Errors, $"{Path.GetFileName(hit)} je odprt v Inventorju – zapri ga."] };
        }

        ChangeInput? change = null;
        if (plan.IsChange && plan.CanRelease)
        {
            using var changeForm = new ChangeForm(plan);
            if (changeForm.ShowDialog(Dialogs.OwnerOf(inv.MainFrameHWND)) != System.Windows.Forms.DialogResult.OK) return;
            change = changeForm.Input();
        }

        // Gabariti (D32) se izračunajo s pravilom iLogic – brez iLogic izdaja ni mogoča.
        var ilogic = ILogic.Find(inv, out var ilogicProblem);
        if (ilogic is null)
            plan = plan with { Errors = [.. plan.Errors, $"iLogic ni dosegljiv – gabaritov ni mogoče izračunati: {ilogicProblem}"] };

        // Polno ime iz Inventorja (Application Options → General → User name) – Checked By in prikazno ime v registru.
        var userName = (inv.GeneralOptions.UserName ?? "").Trim();
        if (userName.Length == 0)
            plan = plan with { Errors = [.. plan.Errors, "V Inventorju ni nastavljeno ime uporabnika (Application Options → General → User name)."] };
        else
            service.UpdateUserName(context.User.Account, userName);

        using var form = new ReleaseForm(plan, service.Approvers(), service.ManufacturingApprovers(), context.User.Account, userName, change);
        if (form.ShowDialog(Dialogs.OwnerOf(inv.MainFrameHWND)) != System.Windows.Forms.DialogResult.OK || !plan.CanRelease) return;
        var what = change?.Decision == ChangeKind.Interchangeable
            ? $"Nova revizija {plan.CurrentRelease!.DocumentNumber} rev. {plan.CurrentRelease.RevisionNumber + 1}; prejšnja se premakne v _Revizije."
            : $"Dodeli se ERP številka (predvidoma {plan.NextErp})" + (plan.CurrentRelease is null ? "." : $", ki nadomesti {plan.CurrentRelease.DocumentNumber}.");
        if (!Dialogs.Confirm($"Izdam {plan.Document!.DocumentNumber} v knjižnico?\n\n{what}\nUstvarita se knjižnični model in risba. Dejanja ni mogoče razveljaviti v programu."))
            return;

        var approval = new ReleaseApproval(form.Approver!, form.ApproverName!, userName, form.MfgApprover!, form.ChangeDescription);
        var result = service.Release(plan, approval, new InventorReleaseWriter(inv, doc, ilogic!), context.User.Account, change);
        if (!result.IsSuccess)
        {
            Dialogs.Warning(result.Error!.Message);
            return;
        }
        var r = result.Value!;
        Dialogs.Info($"Izdano: {r.DevelopmentNumber} → {r.ErpNumber} rev. {r.RevisionNumber}" + (r.ChangeNumber is null ? "" : $"   ({r.ChangeNumber})") +
                     $"\n\nModel: {r.TargetModel}" + (r.TargetDrawing is null ? "" : $"\nRisba: {r.TargetDrawing}") +
                     (r.Archived is { Count: > 0 } a ? "\n\nPrejšnja revizija:\n" + string.Join("\n", a) : "") +
                     "\n\nRazvojne datoteke so nespremenjene. Razvojni dokument ima v registru status Izdan.");
    }

    /// <summary>04c: »Nova revizija« – izdan razvojni kos se v registru vrne v razvoj (datoteke se ne spremenijo).</summary>
    public static void StartRevision(AddInContext context)
    {
        var doc = context.Inventor.ActiveDocument;
        if (doc is null || doc.DocumentType != DocumentTypeEnum.kPartDocumentObject || string.IsNullOrEmpty(doc.FullFileName))
        {
            Dialogs.Info("Odpri izdan razvojni kos (.ipt), za katerega začenjaš novo revizijo.");
            return;
        }
        context.ReloadConfiguration();
        if (context.ProfileError is not null)
        {
            Dialogs.Warning(context.ProfileError);
            return;
        }
        var probe = DatabaseProbe.Probe(context.DatabaseFile);
        if (!probe.Ok)
        {
            Dialogs.Warning($"Register ni dosegljiv.\n\n{probe.Error}");
            return;
        }
        var number = Path.GetFileNameWithoutExtension(doc.FullFileName);
        if (!Dialogs.Confirm($"Začnem novo revizijo kosa {number}?\n\nV registru se kos vrne v razvoj (naslednja revizija). Datoteke se ne spremenijo.\n" +
                             "Nato kos popravi, shrani, Registriraj in Izdaj – izdaja odpre vprašalnik spremembe."))
            return;
        var service = new DocumentReleaseService(context.Configuration, context.Paths, context.WritableDatabase(), context.ProjectService(), context.AuditTrail(), context.Logger);
        var result = service.StartRevision(number, context.User.Account);
        if (result.IsSuccess) Dialogs.Info($"{number}: revizija {result.Value} je v razvoju.");
        else Dialogs.Warning(result.Error!.Message);
    }

    private static List<string> DirectReferences(global::Inventor.Document d)
    {
        var list = new List<string>();
        try
        {
            foreach (global::Inventor.FileDescriptor fd in d.File.ReferencedFileDescriptors)
                list.Add(fd.FullFileName);
        }
        catch (COMException) { }
        return list;
    }

    private static string OriginName(ReferenceOrigin origin) => origin switch
    {
        ReferenceOrigin.ActiveProject => "Aktivni projekt",
        ReferenceOrigin.OtherProject => "Drug projekt",
        ReferenceOrigin.Library => "Knjižnica (01_Master_modeli)",
        ReferenceOrigin.ContentCenter => "Content Center",
        ReferenceOrigin.Templates => "Predloge (02_Templates)",
        ReferenceOrigin.Other => "Drugje",
        ReferenceOrigin.Missing => "MANJKA",
        _ => origin.ToString(),
    };

    private static void Add(Report r, SEM.Core.Diagnostics.DiagnosticItem c)
    {
        switch (c.Severity)
        {
            case SEM.Core.Diagnostics.DiagnosticSeverity.Ok: r.Ok(c.Check, c.Detail); break;
            case SEM.Core.Diagnostics.DiagnosticSeverity.Warning: r.Warn(c.Check, c.Detail); break;
            default: r.Error(c.Check, c.Detail); break;
        }
    }

    private static string KindName(CadDocumentKind kind) => kind switch
    {
        CadDocumentKind.Part => "kos (IPT)",
        CadDocumentKind.SheetMetal => "kos – Sheet Metal (IPT)",
        CadDocumentKind.Assembly => "sestav (IAM)",
        CadDocumentKind.Weldment => "sestav – Weldment (IAM)",
        CadDocumentKind.Drawing => "risba (IDW)",
        CadDocumentKind.Presentation => "predstavitev (IPN)",
        _ => "drugo",
    };

    private static string? ActiveIpj(global::Inventor.Application inv)
    {
        try { return inv.DesignProjectManager.ActiveDesignProject?.FullFileName; }
        catch (COMException) { return null; }
    }

    public static void ShowDiagnostics(AddInContext context)
    {
        using var op = context.Logger.BeginOperation(Module, "Diagnostics");
        context.ReloadConfiguration();
        var report = BuildReport(context);
        op.Complete($"Napak: {report.Errors}, opozoril: {report.Warnings}.");
        Dialogs.ShowText("SVAROX – Diagnostika Add-Ina", report.Text, context.Inventor.MainFrameHWND);
    }

    internal sealed class Report
    {
        private readonly StringBuilder _sb = new();
        public int Errors { get; private set; }
        public int Warnings { get; private set; }
        public string Text => _sb.ToString();

        public void Section(string title) => _sb.AppendLine().AppendLine($"== {title} ==");
        public void Ok(string label, string? value) => Line("OK  ", label, value);
        public void Info(string label, string? value) => Line("    ", label, value);
        public void Warn(string label, string? value) { Warnings++; Line("OPOZ", label, value); }
        public void Error(string label, string? value) { Errors++; Line("NAPAKA", label, value); }
        private void Line(string status, string label, string? value) =>
            _sb.AppendLine($"[{status,-6}] {label}: {value ?? "–"}");
        public void Raw(string text) => _sb.AppendLine(text);
    }

    private static Report BuildReport(AddInContext context)
    {
        var r = new Report();
        var inv = context.Inventor;
        r.Raw($"SVAROX Engineering Suite – Add-In {AppInfo.Version}   {DateTime.Now:dd. MM. yyyy HH:mm:ss}   {context.User.Account}");

        r.Section("Inventor");
        var v = inv.SoftwareVersion;
        r.Info("Verzija", $"{v.DisplayName} ({v.DisplayVersion}, build {v.BuildIdentifier})");
        r.Info(".NET v Inventorju", RuntimeInformation.FrameworkDescription);
        var alc = AssemblyLoadContext.GetLoadContext(typeof(Commands).Assembly);
        var isolated = alc is not null && alc != AssemblyLoadContext.Default;
        if (isolated) r.Ok("AssemblyLoadContext", $"ločen ({alc!.Name ?? alc.GetType().Name})");
        else r.Warn("AssemblyLoadContext", "privzeti (Inventorjev) – preveri UseInventorAssemblyContext v .addin");
        r.Info("Mapa Add-Ina", context.AddInDirectory);

        r.Section("iLogic");
        var il = ILogic.Find(inv, out var ilProblem);
        if (il is null) r.Error("iLogic", ilProblem ?? "ni dosegljiv");
        else
        {
            r.Ok("iLogic", "Add-In aktiven, Automation dosegljiv");
            bool? events = null;
            try { events = il.RulesOnEventsEnabled; }
            catch (Exception ex) when (ex is COMException or System.Reflection.TargetInvocationException or MissingMethodException) { r.Error("Event Triggers", ex.Message); }
            if (events == true) r.Ok("Event Triggers", "vključeni (pravila na dogodkih se izvajajo)");
            else if (events == false) r.Warn("Event Triggers", "IZKLJUČENI – pravila Gabariti, Ustvari_risbo … se ob shranjevanju ne izvajajo");
        }

        r.Section("Konfiguracija");
        if (AppInfo.Profile is null) r.Info("Profil", "običajni");
        else if (context.ProfileError is null) r.Warn("Profil", $"{AppInfo.Profile.ToUpperInvariant()} – lokalna mapa {context.Locations.LocalRoot}");
        else r.Error("Profil", context.ProfileError);
        if (context.ConfigurationError is null) r.Ok("Konfiguracija", "prebrana");
        else r.Error("Konfiguracija", context.ConfigurationError);
        var storage = context.Configuration.StorageRoot;
        if (string.IsNullOrWhiteSpace(storage)) r.Error("StorageRoot", "ni nastavljen – nastavi ga v Engineering Managerju");
        else if (!Directory.Exists(storage)) r.Error("StorageRoot", $"ne obstaja: {storage}");
        else r.Ok("StorageRoot", storage);
        var exe = context.FindApplicationExe();
        if (exe is null) r.Warn("Engineering Manager", "EngineeringManager.exe ni najden");
        else r.Ok("Engineering Manager", exe + (AddInContext.ApplicationRunning() ? " (teče)" : ""));

        r.Section("Baza (samo branje)");
        try
        {
            var probe = DatabaseProbe.Probe(context.DatabaseFile);
            if (probe.Ok) r.Ok("Baza", probe.DatabaseFile);
            else r.Error("Baza", $"{probe.DatabaseFile} – {probe.Error}");
            if (probe.SqliteVersion is not null)
                r.Ok("SQLite v procesu Inventorja", $"{probe.SqliteVersion}, journal_mode {probe.JournalMode}");
            r.Info("Shema", $"v{probe.SchemaVersion:0000} (Add-In pričakuje v{probe.ExpectedSchemaVersion:0000})");
            if (probe.ProjectCount is { } n) r.Info("Projektov v registru", n.ToString());
        }
        catch (Exception ex)
        {
            // Npr. native SQLite se ne naloži v procesu Inventorja – ravno to preverjamo (ARCHITECTURE §2).
            r.Error("Baza", $"{ex.GetType().Name}: {ex.Message}");
            context.Logger.Error(Module, "Diagnostics", "Dostop do baze ni uspel.", ex);
        }

        r.Section("Aktivni projekt in dokumenti");
        try
        {
            var project = inv.DesignProjectManager.ActiveDesignProject;
            r.Info("Aktivni IPJ", $"{project.Name} – {project.FullFileName}");
            var registered = context.ProjectService().FindByIpj(project.FullFileName);
            if (registered is not null) r.Ok("Projekt v registru", $"{registered.ProjectNumber} – {registered.Title} ({registered.StatusName})");
            else r.Warn("Projekt v registru", "aktivni IPJ ne pripada nobenemu projektu v registru");
        }
        catch (Exception ex) { r.Warn("Aktivni IPJ", ex.Message); }
        r.Info("Odprtih dokumentov", inv.Documents.Count.ToString());

        r.Section("Application Options (O-13, samo primerjava)");
        var fo = inv.FileOptions;
        ComparePath(r, context, "Templates", fo.TemplatesPath, "InventorTemplatesRoot");
        ComparePath(r, context, "Design Data", fo.DesignDataPath, "InventorDesignDataRoot");
        r.Info("Content Center", fo.ContentCenterPath);
        r.Info("Projects (mapa IPJ)", fo.ProjectsPath);

        r.Raw("");
        r.Raw($"Skupaj: napak {r.Errors}, opozoril {r.Warnings}. Log: {context.Logger.CurrentFile}");
        return r;
    }

    private static void ComparePath(Report r, AddInContext context, string label, string? inventorPath, string configKey)
    {
        string? expected = null;
        try { expected = context.Paths.ResolveKey(configKey); }
        catch (PathResolutionException) { }

        if (string.IsNullOrWhiteSpace(inventorPath)) { r.Warn(label, "v Inventorju ni nastavljeno"); return; }
        if (expected is null) { r.Info(label, $"{inventorPath} (ključ {configKey} ni razrešen)"); return; }
        if (SamePath(inventorPath, expected)) r.Ok(label, inventorPath);
        else r.Warn(label, $"Inventor: {inventorPath}  ≠  konfiguracija {configKey}: {expected}");
    }

    internal static bool SamePath(string a, string b)
    {
        static string Norm(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        try { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
