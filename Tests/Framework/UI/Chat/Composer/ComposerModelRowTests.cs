using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ComposerModelRowTests
{
    [Fact]
    public void TheTuneButtonKeepsItsSpaceWhileHiddenSoHoveringOneModelCannotResizeThatRow()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Opened(out Window window, out ComboBox box);

            try
            {
                ComboBoxItem first = Row(box, 0);
                ComboBoxItem second = Row(box, 1);

                double resting = first.ActualHeight;

                Assert.Equal(resting, second.ActualHeight, 0.01d);

                Button edit = Assert.IsType<Button>(first.Template.FindName("EditButton", first));

                Assert.Equal(Visibility.Hidden, edit.Visibility);

                edit.Visibility = Visibility.Visible;

                window.UpdateLayout();

                Assert.Equal(
                    resting,
                    first.ActualHeight,
                    0.01d);

                Assert.Equal(
                    first.ActualHeight,
                    second.ActualHeight,
                    0.01d);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void EveryModelRowMeasuresToTheSameHeightNoMatterHowLongItsNameIs()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Opened(out Window window, out ComboBox box);

            try
            {
                Assert.Equal(Row(box, 0).ActualHeight, Row(box, 1).ActualHeight, 0.01d);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static ComboBoxItem Row(ComboBox box, int index)
    {
        ComboBoxItem row = Assert.IsType<ComboBoxItem>(
            box.ItemContainerGenerator.ContainerFromIndex(index));

        row.ApplyTemplate();

        return row;
    }

    private static void Opened(out Window window, out ComboBox box)
    {
        ComposerBar bar = new();

        window = new Window
        {
            Width = 900,
            Height = 500,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = bar
        };

        window.Show();
        window.UpdateLayout();

        box = Assert.IsType<ComboBox>(bar.FindName("ModelBox"));

        box.ItemsSource = new List<ChatChoice>
        {
            new("GC · deepseek-v4.1-flash", "gc|deepseek-v4.1-flash"),
            new("14142 · gpt-6-luna", "14142|gpt-6-luna")
        };

        box.SelectedIndex = 1;
        box.IsDropDownOpen = true;

        window.UpdateLayout();

        Assert.True(box.IsDropDownOpen, "下拉没开起来，后面的判断都不成立");
    }
}
