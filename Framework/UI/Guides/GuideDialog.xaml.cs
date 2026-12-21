using System.Windows;
using System.Windows.Input;

namespace TY.Framework.UI.Guides;

public partial class GuideDialog : Window
{
    public GuideDialog(GuideTopic topic)
    {
        InitializeComponent();

        DataContext = topic;
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
