using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using SEM.Core;
using SEM.Core.Paths;
using SEM.Database;
using SEM.Logging;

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

    public static void LaunchApplication(AddInContext context)
    {
        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AddInContext.ApplicationExeName))
            .FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (running is not null)
        {
            ShowWindow(running.MainWindowHandle, SW_RESTORE);
            SetForegroundWindow(running.MainWindowHandle);
            context.Logger.Info(Module, "LaunchApplication", "Engineering Manager že teče – okno prikazano.");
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

        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
        context.Logger.Info(Module, "LaunchApplication", $"Zagnan {exe}.");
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

        r.Section("Konfiguracija");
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
