using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;
using Microsoft.Win32;

namespace ESeriesRepair.ViewModels;

/// <summary>Taking the bookmarks, notes and ticks to another PC.</summary>
public sealed partial class MainViewModel
{
    string? notesMessage;

    public RelayCommand ExportNotesCommand { get; }

    public RelayCommand ImportNotesCommand { get; }

    /// <summary>How the last export or import ended.</summary>
    public string? NotesMessage
    {
        get => notesMessage;
        private set => SetProperty(ref notesMessage, value);
    }

    void ExportNotes()
    {
        var dialog = new SaveFileDialog { Title = Loc.T("Own.Export"), Filter = NotesFilter, FileName = "ESeriesRepair-notes" + OwnNotes.Extension };
        if (dialog.ShowDialog() == true)
            Try(() => OwnNotes.Current.Export(dialog.FileName), "Own.Export.Done");
    }

    void ImportNotes()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Own.Import"), Filter = NotesFilter };
        if (dialog.ShowDialog() != true)
            return;
        Try(() => OwnNotes.Current.Import(dialog.FileName), "Own.Import.Done");
        // The open page may have new ticks
        Workspace.Main.Refresh();
    }

    static string NotesFilter => $"{Loc.T("Own.Settings")} (*{OwnNotes.Extension})|*{OwnNotes.Extension}";

    void Try(Action work, string done)
    {
        try
        {
            work();
            NotesMessage = Loc.T(done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("The notes cannot be copied", ex);
            NotesMessage = Loc.T(ex is InvalidDataException ? "Own.Import.Other" : "Own.Copy.Failed", ex.Message);
        }
    }
}
