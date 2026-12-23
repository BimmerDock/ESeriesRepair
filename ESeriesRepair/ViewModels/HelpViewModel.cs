using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;

namespace ESeriesRepair.ViewModels;

public sealed record HelpItem(string Title, string Text);

public sealed record HelpSection(string Title, IReadOnlyList<HelpItem> Items);

/// <summary>The built-in help: from the ISTA to the printed job, and the keys.</summary>
public sealed class HelpViewModel : ObservableObject
{
    /// <summary>Every item has its title under its key, and its text under the key with ".Text" added.</summary>
    internal static readonly (string Title, string[] Items)[] Contents =
    [
        ("Help.Start", ["Help.ReadIn", "Help.Tis", "Help.Books", "Help.Contents", "Help.Laptop", "Help.Car", "Help.Details", "Help.OwnCar"]),
        ("Help.Work", ["Help.Tree", "Help.Symptom", "Help.Search", "Help.Hungarian", "Help.Beside", "Help.Bar", "Help.Points", "Help.Own", "Help.Tools", "Help.Sheet", "Help.Print"]),
        ("Help.Safe", ["Help.Check", "Help.Variant", "Help.Others", "Help.Unknown"]),
    ];

    static readonly (string Keys, string Text)[] KeyList =
        [("Ctrl+K", "Help.Key.Search"), ("Ctrl+P", "Help.Key.Print"), ("Help.Keys.Back", "Help.Key.Back"), ("Esc", "Help.Key.Escape"), ("F1", "Help.Key.Help")];

    public IReadOnlyList<HelpSection> Sections => Contents
        .Select(s => new HelpSection(Loc.T(s.Title), s.Items.Select(i => new HelpItem(Loc.T(i), Loc.T(i + ".Text"))).ToList())).ToList();

    public IReadOnlyList<HelpItem> Keys => KeyList.Select(k => new HelpItem(Loc.TryT(k.Keys) ?? k.Keys, Loc.T(k.Text))).ToList();

    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(Keys));
    }
}
