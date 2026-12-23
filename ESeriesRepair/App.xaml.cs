using System.Windows;
using System.Windows.Threading;
using ESeriesRepair.Localization;
using ESeriesRepair.Services;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Log.Start();
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
        Films.RemoveOld();
        AppSettings.Load();
        OwnNotes.Current = new OwnNotes(OwnNotes.FilePath);
        OwnNotes.Current.Load();
        Loc.Instance.SetLanguage(AppSettings.Current.EffectiveLanguage);
        base.OnStartup(e);
        MainViewModel.ApplyTheme(AppSettings.Current.Theme);

        var main = new MainViewModel();
        // A library can be given on the command line, or dropped on the exe
        main.Open(e.Args.FirstOrDefault(File.Exists) ?? (File.Exists(AppSettings.Current.LibraryPath) ? AppSettings.Current.LibraryPath : AppInfo.LibraryPath));
        MainWindow = new MainWindow { DataContext = main };
        MainWindow.Show();
    }

    bool showingError;

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Log.Error("Unhandled UI exception", e.Exception);
        // A fault that comes back with every redraw must not bury the user in message boxes: one at a time, the log has them all
        if (showingError)
            return;
        showingError = true;
        try
        {
            MessageBox.Show(Loc.T("Error.Unexpected", e.Exception.Message, Log.CurrentFile), Loc.T("App.Name"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            showingError = false;
        }
    }
}
