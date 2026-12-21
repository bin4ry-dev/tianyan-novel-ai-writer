using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using global::TY.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Dialogs;

public class PlannerDialogTests
{
    [Theory]
    [InlineData("Chapter")]
    [InlineData("Blueprint")]
    public void EnterCommitsTheFocusedLinkedRowBeforeConfirming(string key)
    {
        UIThread.Run(() =>
        {
            PlannerDialog dialog = Create();
            Exception? failed = null;
            dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    dialog.UpdateLayout();
                    TextBox row = Boxes(dialog).Single(box => box.Tag is PlannerRow item && item.Key == key);
                    row.Focus();
                    Keyboard.Focus(row);
                    row.Text = "50";
                    Assert.Equal("100", ((TextBox)dialog.FindName("ValueBox")).Text);
                    var source = PresentationSource.FromVisual(dialog)!;
                    dialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    });
                }
                catch (Exception error)
                {
                    failed = error;
                }
                finally
                {
                    if (dialog.IsVisible)
                    {
                        dialog.Close();
                    }
                }
            }));
            dialog.ShowDialog();
            Assert.Null(failed);
            Assert.NotNull(dialog.Answer);
            Assert.Equal(50, dialog.Answer.Value);
        });
    }

    [Fact]
    public void InvalidTotalDisablesConfirmationAndIsNeverClamped()
    {
        UIThread.Run(() =>
        {
            PlannerDialog dialog = Create();

            try
            {
                dialog.Show();
                ((TextBox)dialog.FindName("ValueBox")).Text = "4000";
                Assert.False(((Button)dialog.FindName("PlanButton")).IsEnabled);
                Assert.Null(dialog.Answer);
                Assert.Equal("4000", ((TextBox)dialog.FindName("ValueBox")).Text);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    private static PlannerDialog Create() => new(new PlannerRequest("规模", "总章", "题材")
    {
        Value = 100,
        Floor = 1,
        Ceiling = 3000,
        ChoiceKey = "Dushi",
        Choices = [new PlannerChoice("Dushi", "都市")],
        PlanText = "按计划生成",
        StepText = "逐个生成"
    }, new PreviewShape());

    private sealed class PreviewShape : IPlannerShape
    {
        public PlannerShaped Shape(string choiceKey, int value, IReadOnlyDictionary<string, int> edited)
            => new([new PlannerGroup("卷章", [
                new PlannerRow("Chapter", "章节", value, 1, 3000) { Primary = true },
                new PlannerRow("Blueprint", "蓝图", value, 1, 3000) { Primary = true }
            ])], value is >= 1 and <= 3000);
    }

    private static IEnumerable<TextBox> Boxes(DependencyObject root)
    {
        if (root is TextBox box)
        {
            yield return box;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (TextBox child in Boxes(VisualTreeHelper.GetChild(root, i)))
            {
                yield return child;
            }
        }
    }
}
