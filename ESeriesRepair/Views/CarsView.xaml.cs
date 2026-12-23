using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ESeriesRepair.Views;

public partial class CarsView : UserControl
{
    public CarsView() => InitializeComponent();

    /// <summary>Two to four cards side by side: twelve series fill the rows of all of these.</summary>
    void OnSeriesSizeChanged(object sender, SizeChangedEventArgs e) => ((UniformGrid)sender).Columns = Math.Clamp((int)(e.NewSize.Width / 350), 2, 4);
}
