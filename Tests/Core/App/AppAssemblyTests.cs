using System.Windows;
using Xunit;

namespace TY.Tests.Core.App;

public class AppAssemblyTests
{
    [Fact]
    public void MainAssemblyNameMatchesProduct()
    {
        Assert.Equal("天衍", typeof(global::TY.MainWindow).Assembly.GetName().Name);
    }

    [Fact]
    public void MainWindowDerivesFromWindow()
    {
        Assert.True(typeof(Window).IsAssignableFrom(typeof(global::TY.MainWindow)));
    }
}
