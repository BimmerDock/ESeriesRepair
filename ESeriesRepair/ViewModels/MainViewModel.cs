using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

public enum Section
{
    Cars,
    Repair,
    Sheet,
    Help,
    Settings,
    About,
}

/// <summary>The library, the menu on the left, and the settings.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    Section section;

    public MainViewModel()
    {
        Workspace = new WorkspaceViewModel();
        Cars = new CarsViewModel(car =>
        {
            Workspace.Choose(car);
            Section = Section.Repair;
        }, chooseOwn: car =>
        {
            Workspace.Choose(car);
            Section = Section.Repair;
        });
        Workspace.Sheet.Opened += _ => Section = Section.Repair;
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy);
        AddTisCommand = new AsyncRelayCommand(AddTisAsync, () => !IsBusy);
        AddBooksCommand = new AsyncRelayCommand(AddBooksAsync, () => !IsBusy);
        LoadCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => !IsBusy);
        MoveHomeCommand = new AsyncRelayCommand(() => LoadAsync(libraryPath), () => !IsBusy);
        CancelCommand = new RelayCommand(() => work?.Cancel());
        CarsCommand = new RelayCommand(() => Section = Section.Cars);
        // The keys work wherever the focus is, but only for what is seen
        ExportNotesCommand = new RelayCommand(ExportNotes);
        ImportNotesCommand = new RelayCommand(ImportNotes);
        EscapeCommand = new RelayCommand(() => Workspace.EscapeCommand.Execute(null), () => IsRepair);
        BackCommand = new RelayCommand(() => Workspace.Main.BackCommand.Execute(null), () => IsRepair && Workspace.Main.BackCommand.CanExecute(null));
        ShowLibraryCommand = new RelayCommand(() => Start("explorer.exe", $"/select,\"{libraryPath}\""), () => File.Exists(libraryPath));
        WebsiteCommand = new RelayCommand(() => Start(AppInfo.WebsiteUrl));
        LogsCommand = new RelayCommand(() => Start(Log.Folder));
        Loc.Instance.LanguageChanged += (_, _) => RefreshLanguage();
    }

    public CarsViewModel Cars { get; }

    public WorkspaceViewModel Workspace { get; }

    public RelayCommand CarsCommand { get; }

    public RelayCommand EscapeCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand ShowLibraryCommand { get; }

    public RelayCommand WebsiteCommand { get; }

    public RelayCommand LogsCommand { get; }

    public HelpViewModel Help { get; } = new();

    public string VersionText => $"v{AppInfo.VersionText}";

    // ---- Menu ----------------------------------------------------------------------------------------------------

    public Section Section
    {
        get => section;
        set
        {
            if (!SetProperty(ref section, value))
                return;
            foreach (string name in new[] { nameof(IsCars), nameof(IsRepair), nameof(IsSheet), nameof(IsHelp), nameof(IsSettings), nameof(IsAbout) })
                OnPropertyChanged(name);
            if (value == Section.Cars)
                Cars.Refresh();
        }
    }

    public bool IsCars { get => section == Section.Cars; set { if (value) Section = Section.Cars; } }

    public bool IsRepair { get => section == Section.Repair; set { if (value) Section = Section.Repair; } }

    public bool IsSheet { get => section == Section.Sheet; set { if (value) Section = Section.Sheet; } }

    public bool IsSettings { get => section == Section.Settings; set { if (value) Section = Section.Settings; } }

    public bool IsHelp { get => section == Section.Help; set { if (value) Section = Section.Help; } }

    public bool IsAbout { get => section == Section.About; set { if (value) Section = Section.About; } }

    // ---- Settings ------------------------------------------------------------------------------------------------

    public bool IsEnglish { get => Loc.Instance.Language == AppLanguage.English; set => SetLanguage(value ? AppLanguage.English : AppLanguage.Hungarian); }

    public bool IsHungarian { get => !IsEnglish; set => IsEnglish = !value; }

    static void SetLanguage(AppLanguage language)
    {
        AppSettings.Current.Language = language;
        AppSettings.Save();
        Loc.Instance.SetLanguage(language);
    }

    public bool IsThemeSystem { get => AppSettings.Current.Theme == ThemeChoice.System; set { if (value) SetTheme(ThemeChoice.System); } }

    public bool IsThemeLight { get => AppSettings.Current.Theme == ThemeChoice.Light; set { if (value) SetTheme(ThemeChoice.Light); } }

    public bool IsThemeDark { get => AppSettings.Current.Theme == ThemeChoice.Dark; set { if (value) SetTheme(ThemeChoice.Dark); } }

    void SetTheme(ThemeChoice theme)
    {
        AppSettings.Current.Theme = theme;
        AppSettings.Save();
        ApplyTheme(theme);
        foreach (string name in new[] { nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark) })
            OnPropertyChanged(name);
    }

    public static void ApplyTheme(ThemeChoice theme) => Application.Current.ThemeMode = theme switch
    {
        ThemeChoice.Light => ThemeMode.Light,
        ThemeChoice.Dark => ThemeMode.Dark,
        _ => ThemeMode.System,
    };

    void RefreshLanguage()
    {
        foreach (string name in new[] { nameof(IsEnglish), nameof(IsHungarian), nameof(BusyText) })
            OnPropertyChanged(name);
        Message = null;
        _ = ListSourcesAsync();
        Cars.Refresh();
        Workspace.RefreshLanguage();
        Help.RefreshLanguage();
    }

    static void Start(string target, string arguments = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            Log.Error($"{target} cannot be opened", ex);
        }
    }
}
