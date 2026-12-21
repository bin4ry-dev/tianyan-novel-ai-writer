using System.Windows;
using System.Windows.Controls;
using global::TY.Framework.UI.Windowing;
using Xunit;

namespace TY.Tests.Framework.UI.Windowing;

public class FocusVisualHelperTests
{
    [Fact]
    public void DisablingGloballyClearsFocusVisualOnEveryControl()
    {
        UIThread.Run(() =>
        {
            FocusVisualHelper.DisableGlobally();

            Button button = new() { FocusVisualStyle = new Style(typeof(Control)) };
            ListBoxItem item = new() { FocusVisualStyle = new Style(typeof(Control)) };
            TextBox input = new() { FocusVisualStyle = new Style(typeof(Control)) };

            Assert.Null(button.FocusVisualStyle);
            Assert.Null(item.FocusVisualStyle);
            Assert.Null(input.FocusVisualStyle);
        });
    }

    [Fact]
    public void DisablingGloballyIsIdempotent()
    {
        UIThread.Run(() =>
        {
            FocusVisualHelper.DisableGlobally();
            FocusVisualHelper.DisableGlobally();

            Assert.Null(new Button().FocusVisualStyle);
        });
    }
}
