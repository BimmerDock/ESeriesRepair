using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;

namespace ESeriesRepair.ViewModels;

/// <summary>An entry of a drop-down list; its text follows the language of the app.</summary>
public abstract class ChoiceItem : ObservableObject
{
    public abstract string Title { get; }

    // For screen readers, and to jump to an entry by typing
    public override string ToString() => Title;

    public void RefreshLanguage() => OnPropertyChanged(nameof(Title));
}

public sealed class KindItem(DocumentKind kind) : ChoiceItem
{
    public DocumentKind Kind => kind;

    public override string Title => Labels.Kind(kind);
}

/// <param name="engine">Null: not told.</param>
/// <param name="models">"320i, 325i"</param>
public sealed class EngineItem(string? engine, string models) : ChoiceItem
{
    public string? Engine => engine;

    public override string Title => engine == null ? Loc.T("Car.Engine.Any") : models.Length > 0 ? $"{engine}  ({models})" : engine;
}

public sealed class MonthItem(DateOnly? month) : ChoiceItem
{
    public DateOnly? Month => month;

    public override string Title => month is { } m ? Labels.Month(m) : Loc.T("Car.Month.Any");
}

public sealed class SteeringItem(Steering steering) : ChoiceItem
{
    public Steering Steering => steering;

    public override string Title => steering == Steering.Unknown ? Loc.T("Car.Steering.Any") : Labels.Side(steering);
}
