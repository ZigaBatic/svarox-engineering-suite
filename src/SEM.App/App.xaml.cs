using System.Windows;
using SEM.Core;
using SEM.Core.Ipc;
using System.Windows.Threading;
using SEM.App.ViewModels;
using SEM.Logging;

namespace SEM.App;

public partial class App : Application
{
    private AppServices? _services;
    private Mutex? _instance;
    private readonly CancellationTokenSource _pipe = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        // Ena instanca na uporabnika (03e, D31): druga instanca preda projekt prvi in se konča.
        var projectId = ProjectArgument(e.Args);
        var user = UserIdentity.Current().Account;
        _instance = new Mutex(true, $"Local\\{LocalPipe.ApplicationPipeName(user)}", out var first);
        if (!first)
        {
            _instance.Dispose();
            _instance = null;
            Task.Run(() => LocalPipe.SendAsync(LocalPipe.ApplicationPipeName(user),
                new PipeRequest(PipeCommands.ShowProject, projectId), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5))).Wait(TimeSpan.FromSeconds(8));
            Shutdown(0);
            return;
        }

        try
        {
            _services = AppServices.Start();
        }
        catch (Exception ex)
        {
            // Zagon ni uspel (npr. baza novejša od programa ali spremenjena migracija): nič se ne spreminja.
            MessageBox.Show($"Engineering Manager se ni mogel zagnati.\n\n{ex.Message}", "SVAROX Engineering Manager",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var main = new MainViewModel(_services);
        var window = new MainWindow { DataContext = main };
        MainWindow = window;
        window.Show();
        if (projectId is not null) main.ShowProject(projectId);

        var services = _services;
        _ = Task.Run(() => LocalPipe.ServeAsync(LocalPipe.ApplicationPipeName(user),
            request => Dispatcher.InvokeAsync(() =>
            {
                if (request.Command != PipeCommands.ShowProject)
                    return new PipeResponse(PipeStatus.Error, $"Neznan ukaz: {request.Command}");
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                main.ShowProject(request.ProjectId);
                return new PipeResponse(PipeStatus.Ok, "Prikazano.");
            }).Task,
            ex => services.Logger.Warning(AppServices.Module, "Pipe", ex.Message), _pipe.Token));
    }

    /// <summary>Argument <c>--project &lt;ProjectID&gt;</c> (Add-In: gumb Engineering Manager).</summary>
    private static string? ProjectArgument(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--project", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length && args[i + 1].Length > 0 ? args[i + 1] : null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipe.Cancel();
        _instance?.ReleaseMutex();
        _instance?.Dispose();
        _services?.Logger.Info(AppServices.Module, "Shutdown", "Konec dela.");
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _services?.Logger.Error(AppServices.Module, "Unhandled", e.Exception.Message, e.Exception);
        MessageBox.Show($"Prišlo je do napake:\n\n{e.Exception.Message}\n\nPodrobnosti so v logu.", "SVAROX Engineering Manager",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
