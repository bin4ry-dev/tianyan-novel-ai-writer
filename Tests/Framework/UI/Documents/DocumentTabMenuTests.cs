using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Menus;
using Xunit;

namespace TY.Tests.Framework.UI.Documents;

public class DocumentTabMenuTests
{
    private static DocumentTabHost NewHost()
    {
        return new DocumentTabHost(NullLogger<DocumentTabHost>.Instance, () => new object());
    }

    [Fact]
    public void TheMenuIsTheThreeMainstreamTabActionsAndIsBuiltOnce()
    {
        DocumentTabHost host = NewHost();

        Assert.Equal(3, host.Menu.Count);
        Assert.Equal(DocumentsText.MenuClose, host.Menu[0].Title);
        Assert.Equal(DocumentsText.MenuCloseOthers, host.Menu[1].Title);
        Assert.Equal(DocumentsText.MenuCloseAll, host.Menu[2].Title);
        Assert.Same(host.Menu, host.Menu);
        Assert.DoesNotContain(host.Menu, entry => entry.IsDivider);
    }

    [Fact]
    public void ClosingIsOffOnHomeAndOnForAnythingElse()
    {
        DocumentTabHost host = NewHost();

        Assert.False(host.CloseActiveCommand.CanExecute(null));

        host.Open("a", "第一章", new object());

        Assert.True(host.CloseActiveCommand.CanExecute(null));
    }

    [Fact]
    public void ClosingTheActiveTabTakesItOut()
    {
        DocumentTabHost host = NewHost();

        host.Open("a", "第一章", new object());
        host.Open("b", "第二章", new object());

        host.CloseActiveCommand.Execute(null);

        Assert.Equal(["第一章"], host.Tabs.Select(tab => tab.Title));
    }

    [Fact]
    public void ClosingTheActiveTabDoesNothingWhenHomeIsTheActiveOne()
    {
        DocumentTabHost host = NewHost();

        host.CloseActiveCommand.Execute(null);

        Assert.Single(host.Tabs);
        Assert.True(host.Tabs[0].IsHome);
    }

    [Fact]
    public void CloseOthersNeedsASecondTabToBeWorthOffering()
    {
        DocumentTabHost host = NewHost();

        Assert.False(host.CloseOthersCommand.CanExecute(null));

        host.Open("a", "第一章", new object());

        Assert.False(host.CloseOthersCommand.CanExecute(null));

        host.Open("b", "第二章", new object());

        Assert.True(host.CloseOthersCommand.CanExecute(null));
    }

    [Fact]
    public void CloseOthersKeepsOnlyTheActiveTabAndKeepsItActive()
    {
        DocumentTabHost host = NewHost();

        host.Open("a", "第一章", new object());
        host.Open("b", "第二章", new object());
        host.Open("c", "第三章", new object());

        DocumentTab kept = host.ActiveTab!;

        host.CloseOthersCommand.Execute(null);

        Assert.Equal(["第三章"], host.Tabs.Select(tab => tab.Title));
        Assert.Same(kept, host.ActiveTab);
        Assert.False(host.CloseOthersCommand.CanExecute(null));
    }

    [Fact]
    public void CloseOthersDoesNotStripTheHomeTabWhenHomeIsActive()
    {
        DocumentTabHost host = NewHost();

        host.CloseOthersCommand.Execute(null);

        Assert.Single(host.Tabs);
        Assert.True(host.Tabs[0].IsHome);
    }

    [Fact]
    public void CloseAllGoesBackToHome()
    {
        DocumentTabHost host = NewHost();

        host.Open("a", "第一章", new object());
        host.Open("b", "第二章", new object());

        host.CloseAllCommand.Execute(null);

        Assert.Single(host.Tabs);
        Assert.True(host.Tabs[0].IsHome);
    }

    [Fact]
    public void EveryMenuEntryCarriesACommand()
    {
        DocumentTabHost host = NewHost();

        Assert.All(host.Menu, entry => Assert.NotNull(entry.Command));
    }
}
