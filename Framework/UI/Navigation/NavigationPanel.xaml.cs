using System.Windows.Controls;

namespace TY.Framework.UI.Navigation;

public partial class NavigationPanel : UserControl
{
    public NavigationPanel(NavigationPanelViewModel viewModel)
    {
        InitializeComponent();

        DataContext = viewModel;
    }
}
