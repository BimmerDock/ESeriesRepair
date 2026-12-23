using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;
using ESeriesRepair.Views;

namespace ESeriesRepair.ViewModels;

/// <summary>The cars that the reader gave a name to, and the worksheet.</summary>
public sealed partial class WorkspaceViewModel
{
    OwnCar? own;
    bool isEditingCar;
    string carName = "", carPlate = "";

    /// <summary>The jobs to be done together on this car.</summary>
    public WorksheetViewModel Sheet { get; }

    /// <summary>Null: any car of the type.</summary>
    public OwnCar? Own => own;

    public bool HasOwnCar => own != null;

    /// <summary>As in <see cref="StartedJob.Car"/>.</summary>
    string CarKey => own?.Id ?? car?.Chassis ?? "";

    /// <summary>"Kék E46 · E46 · M54 · 03/2003"</summary>
    string CarText => own == null ? Labels.Car(car) : $"{own.Name} · {Labels.Car(car)}";

    /// <summary>Under the name of an own car: what it is.</summary>
    public string CarDetail => own == null ? "" : string.Join("  ·  ", new[] { $"{own.Car.Chassis} {Labels.Series(own.Car.Chassis)}".Trim(), own.Plate }.Where(t => t.Length > 0));

    /// <summary>The name and the plate are being written.</summary>
    public bool IsEditingCar
    {
        get => isEditingCar;
        private set
        {
            if (SetProperty(ref isEditingCar, value))
                OnPropertyChanged(nameof(CanEditCar));
        }
    }

    public bool CanEditCar => HasCar && !isEditingCar;

    public string EditCarText => Loc.T(own == null ? "OwnCar.Add" : "OwnCar.Edit");

    public string CarName { get => carName; set => SetProperty(ref carName, value); }

    public string CarPlate { get => carPlate; set => SetProperty(ref carPlate, value); }

    public RelayCommand EditCarCommand { get; }

    public RelayCommand SaveCarCommand { get; }

    public RelayCommand CancelCarCommand { get; }

    public RelayCommand RemoveCarCommand { get; }

    /// <summary>Asks before something is lost.</summary>
    internal Func<string, bool> Confirm { get; set; } = Ask.Confirm;

    void EditCar()
    {
        (CarName, CarPlate) = (own?.Name ?? "", own?.Plate ?? "");
        IsEditingCar = true;
    }

    void SaveCar()
    {
        if (car is not { } choice || carName.Trim().Length == 0)
            return;
        var saved = new OwnCar(own?.Id ?? OwnCar.NewId(), carName.Trim(), choice, carPlate.Trim());
        string? takeOver = own == null ? choice.Chassis : null;
        if (own == null)
            AppSettings.Current.Forget(choice);
        own = saved;
        IsEditingCar = false;
        notes.Save(saved, takeOver);
        OnCarChanged();
    }

    void RemoveCar()
    {
        if (own is not { } old || !Confirm(Loc.T("OwnCar.Remove.Ask", old.Name)))
            return;
        IsEditingCar = false;
        // The type stays chosen
        own = null;
        notes.RemoveCar(old.Id);
        OnCarChanged();
    }

    /// <summary>The name, the plate or the car itself may have been changed from the worksheet, an import, or another window.</summary>
    void OnOwnChanged()
    {
        if (own == null || notes.Car(own.Id) is var now && now == own)
            return;
        own = now;
        ToldCar();
    }

    // ---- The worksheet -------------------------------------------------------------------------------------------

    public bool CanBeOnSheet => WorksheetViewModel.CanHave(Main.Document);

    public bool IsOnSheet
    {
        get => Sheet.Has(Main.Document);
        set
        {
            if (Main.Document is { } document && CanBeOnSheet && value != IsOnSheet)
                Sheet.Toggle(document, chosen.Select(id => openedKeys[id]).ToList());
        }
    }

    void ToldSheet()
    {
        OnPropertyChanged(nameof(CanBeOnSheet));
        OnPropertyChanged(nameof(IsOnSheet));
    }
}
