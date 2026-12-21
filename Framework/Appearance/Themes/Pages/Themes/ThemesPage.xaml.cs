using System.Windows.Controls;

namespace TY.Framework.Appearance.Themes;

public partial class ThemesPage : UserControl
{
    public ThemesPage(ThemesViewModel viewModel)
    {
        InitializeComponent();

        DataContext = viewModel;
    }
}
