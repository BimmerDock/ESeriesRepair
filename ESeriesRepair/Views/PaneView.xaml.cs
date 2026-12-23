using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair.Views;

public partial class PaneView : UserControl
{
    public PaneView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PaneViewModel old)
                old.Shown -= OnShown;
            if (e.NewValue is PaneViewModel pane)
                pane.Shown += OnShown;
        };
    }

    /// <summary>The row that the reader was sent to can be far down.</summary>
    void OnShown(TableRow? row)
    {
        // Only after the page has its layout is it known where the row is
        if (row != null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => row.Cells.FirstOrDefault()?.BringIntoView());
    }
}
