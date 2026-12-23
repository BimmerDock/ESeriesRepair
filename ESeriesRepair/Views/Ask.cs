using System.Windows;
using ESeriesRepair.Localization;

namespace ESeriesRepair.Views;

static class Ask
{
    /// <summary>Before something is deleted: Cancel is the answer to Enter.</summary>
    public static bool Confirm(string question) =>
        MessageBox.Show(question, Loc.T("App.Name"), MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;
}
