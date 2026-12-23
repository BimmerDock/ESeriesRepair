using System.Windows;
using System.Windows.Input;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair.Views;

/// <summary>The preview before printing.</summary>
public partial class PrintWindow : Window
{
    public PrintWindow(PrintViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        model.Printed += () => DialogResult = true;
        // The window comes first: a printer in the network can take its time
        Loaded += async (_, _) => await model.FindPrintersAsync();
    }

    public static void Show(Printed printed) => new PrintWindow(new PrintViewModel(printed)) { Owner = Application.Current.MainWindow }.ShowDialog();

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (Keyboard.Modifiers != ModifierKeys.Control || DataContext is not PrintViewModel model)
            return;
        model.Zoom *= e.Delta > 0 ? 1.1 : 1 / 1.1;
        e.Handled = true;
    }
}
