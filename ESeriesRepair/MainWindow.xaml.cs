using System.Windows;
using System.Windows.Input;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // On a small laptop every bit of the screen is needed
        if (SystemParameters.WorkArea.Width < Width || SystemParameters.WorkArea.Height < Height)
            WindowState = WindowState.Maximized;
    }

    /// <summary>These keys must not reach the page: it would print itself as it is on the screen, in dark colours.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || DataContext is not MainViewModel { HasLibrary: true } main)
            return;
        switch (e.Key, Keyboard.Modifiers)
        {
            case (Key.F1, ModifierKeys.None):
                main.Section = Section.Help;
                break;
            case (Key.P, ModifierKeys.Control):
                if (main.IsRepair && main.Workspace.PrintCommand.CanExecute(null))
                    main.Workspace.PrintCommand.Execute(null);
                else if (main.IsSheet && main.Workspace.Sheet.PrintCommand.CanExecute(null))
                    main.Workspace.Sheet.PrintCommand.Execute(null);
                break;
            case (Key.K, ModifierKeys.Control):
                main.Section = Section.Repair;
                Workspace.FocusSearch();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
