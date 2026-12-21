using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.UI.Documents;
using Xunit;

namespace TY.Tests.Framework.UI.Documents;

public class DocumentTabHostTests
{
    private static DocumentTabHost NewHost()
    {
        return new DocumentTabHost(NullLogger<DocumentTabHost>.Instance, () => new object());
    }

    [Fact]
    public void HomeTabIsActiveBeforeAnythingOpens()
    {
        DocumentTabHost host = NewHost();

        Assert.Single(host.Tabs);
        Assert.True(host.Tabs[0].IsHome);
        Assert.Same(host.Home, host.ActiveTab);
    }

    [Fact]
    public void OpeningBusinessTabCoversHome()
    {
        DocumentTabHost host = NewHost();

        host.Open("a", "第一章", new object());

        Assert.Single(host.Tabs);
        Assert.DoesNotContain(host.Tabs, tab => tab.IsHome);
        Assert.Equal("a", host.ActiveTab?.Id);
    }

    [Fact]
    public void OpeningSameIdActivatesInsteadOfDuplicating()
    {
        DocumentTabHost host = NewHost();

        host.Open("a", "第一章", new object());
        host.Open("b", "第二章", new object());
        host.Open("a", "第一章", new object());

        Assert.Equal(2, host.Tabs.Count);
        Assert.Equal("a", host.ActiveTab?.Id);
    }

    [Fact]
    public void OpeningBeyondLimitEvictsLeastRecentlyUsed()
    {
        DocumentTabHost host = NewHost();

        foreach (string id in new[] { "1", "2", "3", "4", "5" })
        {
            host.Open(id, id, new object());
        }

        host.Activate(host.Tabs.First(tab => tab.Id == "1"));
        host.Open("6", "6", new object());

        Assert.Equal(DocumentTabHost.MaxOpenDocuments, host.Tabs.Count);
        Assert.DoesNotContain(host.Tabs, tab => tab.Id == "2");
        Assert.Contains(host.Tabs, tab => tab.Id == "1");
    }

    [Fact]
    public void PinnedTabIsNeverEvicted()
    {
        DocumentTabHost host = NewHost();

        DocumentTab first = host.Open("1", "1", new object());
        first.IsPinned = true;

        foreach (string id in new[] { "2", "3", "4", "5", "6" })
        {
            host.Open(id, id, new object());
        }

        Assert.Contains(host.Tabs, tab => tab.Id == "1");
        Assert.DoesNotContain(host.Tabs, tab => tab.Id == "2");
    }

    [Fact]
    public void ClosingActiveTabActivatesPrevious()
    {
        DocumentTabHost host = NewHost();

        host.Open("1", "1", new object());
        DocumentTab second = host.Open("2", "2", new object());

        host.Close(second);

        Assert.Equal("1", host.ActiveTab?.Id);
        Assert.Single(host.Tabs);
    }

    [Fact]
    public void ClosingLastTabRestoresHome()
    {
        DocumentTabHost host = NewHost();

        DocumentTab only = host.Open("1", "1", new object());

        host.Close(only);

        Assert.Single(host.Tabs);
        Assert.Same(host.Home, host.ActiveTab);
    }

    [Fact]
    public void CloseTabCommandClosesTheGivenTabAndLeavesTheRest()
    {
        DocumentTabHost host = NewHost();

        DocumentTab first = host.Open("1", "1", new object());
        host.Open("2", "2", new object());

        host.CloseTabCommand.Execute(first);

        Assert.DoesNotContain(host.Tabs, tab => tab.Id == "1");
        Assert.Contains(host.Tabs, tab => tab.Id == "2");
        Assert.Equal("2", host.ActiveTab?.Id);
    }

    [Fact]
    public void CloseTabCommandRefusesToCloseHome()
    {
        DocumentTabHost host = NewHost();

        host.CloseTabCommand.Execute(host.Home);

        Assert.Single(host.Tabs);
        Assert.Same(host.Home, host.ActiveTab);
    }

    [Fact]
    public void ClosingAllTabsReturnsToHome()
    {
        DocumentTabHost host = NewHost();

        host.Open("1", "1", new object());
        host.Open("2", "2", new object());

        host.CloseAllCommand.Execute(null);

        Assert.Single(host.Tabs);
        Assert.Same(host.Home, host.ActiveTab);
    }

    [Fact]
    public void ReopeningHomeJustActivatesIt()
    {
        DocumentTabHost host = NewHost();

        host.Open("1", "1", new object());
        host.Open(DocumentTabHost.HomeId, DocumentTabHost.HomeId, new object());

        Assert.Same(host.Home, host.ActiveTab);
        Assert.Contains(host.Tabs, tab => tab.IsHome);
    }

    [Fact]
    public void EveryTabThatGoesAwayIsAnnouncedOnceSoItsEditorCanWriteFirst()
    {
        DocumentTabHost host = NewHost();

        List<string?> announced = [];

        host.Flushing += tab => announced.Add(tab?.Id);

        DocumentTab first = host.Open("1", "1", new object());

        host.Open("2", "2", new object());
        host.Open("3", "3", new object());

        host.Close(first);

        Assert.Equal(["1"], announced);

        host.Activate(host.Tabs.First(tab => tab.Id == "2"));
        host.CloseOthersCommand.Execute(null);

        Assert.Equal(["1", "3"], announced);

        host.CloseAllCommand.Execute(null);

        Assert.Equal(["1", "3", "2"], announced);
    }

    [Fact]
    public void TheEvictedTabIsAnnouncedTooBecauseNobodyAskedForItToGo()
    {
        DocumentTabHost host = NewHost();

        List<string?> announced = [];

        host.Flushing += tab => announced.Add(tab?.Id);

        foreach (string id in new[] { "1", "2", "3", "4", "5", "6" })
        {
            host.Open(id, id, new object());
        }

        Assert.Equal(["1"], announced);
    }

    [Fact]
    public void AskingForAFlushAnnouncesNobodyInParticularAndClosesNothing()
    {
        DocumentTabHost host = NewHost();

        List<string?> announced = [];

        host.Flushing += tab => announced.Add(tab?.Id);

        host.Open("1", "1", new object());
        host.Flush();

        Assert.Equal([null], announced);
        Assert.Single(host.Tabs);
        Assert.Equal("1", host.ActiveTab?.Id);
    }
}
