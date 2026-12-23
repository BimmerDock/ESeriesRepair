using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;

namespace ESeriesRepair.ViewModels;

public enum SourceState
{
    Complete,
    Partial,
    None,
}

/// <summary>What was left out, behind a line that opens.</summary>
public sealed record SourceNote(string Title, string Text);

/// <summary>ISTA, the TIS or the books in the settings: whether it is in the library, and all of it.</summary>
/// <param name="Add">Adds it; null: it is all there, or ISTA, which has its own button.</param>
public sealed record SourceRow(string Title, SourceState State, string Detail, IReadOnlyList<SourceNote> Notes, string AddText = "", AsyncRelayCommand? Add = null)
{
    public string StateText => Loc.T($"Source.{State}");

    public bool CanAdd => Add != null;

    /// <param name="addSymptoms">Adds the symptoms to a TIS that was read in without them.</param>
    public static SourceRow Of(SourceContents contents, AsyncRelayCommand addSymptoms)
    {
        var notes = new List<SourceNote>();
        if (contents.Failed.Count > 0)
            notes.Add(new SourceNote(Loc.T("Source.Failed", contents.Failed.Count), Loc.T("Source.Failed.Text") + "\n\n" + string.Join('\n', contents.Failed)));
        if (contents.Lacking.Count > 0)
            notes.Add(new SourceNote(Loc.T("Source.Lacking", contents.Lacking.Count), string.Join('\n', contents.Lacking)));
        string version = contents.Date.Length > 0 ? $"{contents.Version} ({contents.Date})" : contents.Version;
        return new SourceRow($"{Loc.T($"Source.{contents.Source}")} {version}", contents.IsComplete ? SourceState.Complete : SourceState.Partial,
            Loc.T($"Source.Count.{contents.Source}", contents.Documents, contents.Pictures) + (contents.LacksSymptoms ? "\n" + Loc.T("Symptoms.Lacking") : ""), notes,
            contents.LacksSymptoms ? Loc.T("Symptoms.Add") : "", contents.LacksSymptoms ? addSymptoms : null);
    }
}
