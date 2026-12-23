using System.Windows;
using System.Windows.Controls.Primitives;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair.Controls;

/// <summary>Shows a page as it will be printed. The one of WPF cannot be told by a binding whose page it is.</summary>
public sealed class SheetView : DocumentPageView
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(nameof(Page), typeof(PreviewPage), typeof(SheetView), new PropertyMetadata(null, (view, e) =>
    {
        if (e.NewValue is PreviewPage page)
            ((SheetView)view).Show(page);
    }));

    public PreviewPage? Page
    {
        get => (PreviewPage?)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    void Show(PreviewPage page)
    {
        PageNumber = page.Number;
        DocumentPaginator = page.Paginator;
    }
}
