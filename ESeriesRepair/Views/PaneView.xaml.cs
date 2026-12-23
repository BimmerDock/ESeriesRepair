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
            {
                old.Shown -= OnShown;
                old.Writing -= OnWriting;
            }
            if (e.NewValue is PaneViewModel pane)
            {
                pane.Shown += OnShown;
                pane.Writing += OnWriting;
            }
        };
    }

    /// <summary>The box is only there after the next layout.</summary>
    void OnWriting() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        var box = DataContext is PaneViewModel { IsForOwnCar: true } ? CarBox : OwnBox;
        box.Focus();
        box.CaretIndex = box.Text.Length;
    });

    /// <summary>The row that the reader was sent to can be far down.</summary>
    void OnShown(TableRow? row)
    {
        // Only after the page has its layout is it known where the row is
        if (row != null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => row.Cells.FirstOrDefault()?.BringIntoView());
    }
}
