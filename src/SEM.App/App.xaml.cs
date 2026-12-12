using System.Windows;
using System.Windows.Threading;
using SEM.App.ViewModels;
using SEM.Logging;

namespace SEM.App;

public partial class App : Application
{
    private AppServices? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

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

        var window = new MainWindow { DataContext = new MainViewModel(_services) };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
