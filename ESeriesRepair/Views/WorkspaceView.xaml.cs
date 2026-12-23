using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair.Views;

public partial class WorkspaceView : UserControl
{
    /// <summary>As the reader last had it.</summary>
    GridLength sideWidth = new(3, GridUnitType.Star);

    public WorkspaceView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is WorkspaceViewModel old)
                old.Side.PropertyChanged -= OnSideChanged;
            if (e.NewValue is WorkspaceViewModel workspace)
                workspace.Side.PropertyChanged += OnSideChanged;
        };
    }

    void OnSideChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PaneViewModel.IsOpen))
            return;
        bool isOpen = ((PaneViewModel)sender!).IsOpen, wasOpen = SideColumn.Width.Value > 0;
        if (isOpen == wasOpen)
            return;
        if (wasOpen)
            sideWidth = SideColumn.Width;
        SideColumn.MinWidth = isOpen ? 320 : 0;
        SideColumn.Width = isOpen ? sideWidth : new GridLength(0);
    }

    void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeNode node || DataContext is not WorkspaceViewModel workspace)
            return;
        if (node.Document is { } document)
            workspace.Open(document);
        else
            node.IsExpanded = true;
    }

    /// <summary>Back to the job that is still selected, after a link led away from it.</summary>
    void OnTreeClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is TreeNode { Document: { } document } node && Tree.SelectedItem == node && DataContext is WorkspaceViewModel workspace)
            workspace.Open(document);
    }

    public void FocusSearch() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    });

    void OnCarNameShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => CarNameBox.Focus());
    }

    /// <summary>Asks what to print, when there is a choice.</summary>
    void OnPrint(object sender, RoutedEventArgs e)
    {
        if (DataContext is not WorkspaceViewModel workspace || sender is not Button { ContextMenu: { } menu } button)
            return;
        if (!workspace.Main.HasLinks)
        {
            workspace.PrintPageCommand.Execute(null);
            return;
        }
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
