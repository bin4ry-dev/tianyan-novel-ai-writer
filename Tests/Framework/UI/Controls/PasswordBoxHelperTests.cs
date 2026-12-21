using System.Windows.Controls;
using System.Windows.Data;
using global::TY.Framework.UI.Controls;
using Xunit;

namespace TY.Tests.Framework.UI.Controls;

public class PasswordBoxHelperTests
{
    [Fact]
    public void TypingAPasswordUpdatesTheSourceWithoutBreakingTheBinding()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            PasswordHolder source = new();
            PasswordBox box = new();

            BindingOperations.SetBinding(
                box,
                PasswordBoxHelper.BoundPasswordProperty,
                new Binding(nameof(PasswordHolder.Value))
                {
                    Source = source,
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                });

            box.Password = "secret";

            Assert.Equal("secret", source.Value);
            Assert.NotNull(BindingOperations.GetBindingExpression(
                box,
                PasswordBoxHelper.BoundPasswordProperty));

            box.Password = "changed";

            Assert.Equal("changed", source.Value);
        });
    }

    [Fact]
    public void AFreshPasswordBoxReportsItselfEmptySoThePlaceholderStartsVisible()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Assert.True(PasswordBoxHelper.GetIsEmpty(new PasswordBox()));
        });
    }

    [Fact]
    public void EmptinessFollowsTheTypedPasswordWithoutAnyBindingInPlace()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            PasswordBoxHelper.WatchEmptiness();

            PasswordBox box = new();

            Assert.True(PasswordBoxHelper.GetIsEmpty(box));

            box.Password = "secret";

            Assert.False(PasswordBoxHelper.GetIsEmpty(box));

            box.Password = string.Empty;

            Assert.True(PasswordBoxHelper.GetIsEmpty(box));
        });
    }

    [Fact]
    public void WatchingTwiceRegistersTheClassHandlerOnlyOnce()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            PasswordBoxHelper.WatchEmptiness();
            PasswordBoxHelper.WatchEmptiness();
            PasswordBoxHelper.WatchEmptiness();

            PasswordBox box = new() { Password = "secret" };

            Assert.False(PasswordBoxHelper.GetIsEmpty(box));

            box.Password = string.Empty;

            Assert.True(PasswordBoxHelper.GetIsEmpty(box));
        });
    }

    private sealed class PasswordHolder
    {
        public string Value { get; set; } = string.Empty;
    }
}
