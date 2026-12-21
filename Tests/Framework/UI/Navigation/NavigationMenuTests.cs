using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Icons;
using global::TY.Framework.UI.Menus;
using global::TY.Framework.UI.Navigation;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Navigation;

public class NavigationMenuTests
{
    [Fact]
    public void ThePanelOnlyOffersCollapseAllBecauseItsLeavesNeverChange()
    {
        NavigationPanelViewModel viewModel = Create();

        Assert.Equal(MenuText.CollapseAll, Assert.Single(viewModel.Menu).Title);
        Assert.NotNull(viewModel.Menu[0].Command);
        Assert.Same(viewModel.Menu, viewModel.Menu);
    }

    [Fact]
    public void CollapseAllClosesEveryCategoryAndHandsTheTreeANewList()
    {
        NavigationPanelViewModel viewModel = Create();

        foreach (NavigationGroup group in viewModel.Groups)
        {
            group.IsExpanded = true;
        }

        IReadOnlyList<NavigationGroup> before = viewModel.Groups;

        viewModel.CollapseAllCommand.Execute(null);

        Assert.NotSame(before, viewModel.Groups);
        Assert.Equal(before.Count, viewModel.Groups.Count);
        Assert.All(viewModel.Groups, group => Assert.False(group.IsExpanded));
    }

    [Fact]
    public void CollapseAllKeepsTheSameCategoryInstancesSoSelectionSurvives()
    {
        NavigationPanelViewModel viewModel = Create();

        NavigationGroup first = viewModel.Groups[0];

        viewModel.CollapseAllCommand.Execute(null);

        Assert.Same(first, viewModel.Groups[0]);
    }

    [Fact]
    public void CollapseAllOnAPanelWithNoCategoriesDoesNothingBad()
    {
        NavigationPanelViewModel viewModel = new(
            "空的",
            [],
            new DocumentTabHost(NullLogger<DocumentTabHost>.Instance, () => new object()),
            NullLogger<NavigationPanelViewModel>.Instance);

        viewModel.CollapseAllCommand.Execute(null);

        Assert.Empty(viewModel.Groups);
    }

    [Fact]
    public void PickingALeafStillOpensATabAfterTheCollapse()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);

        viewModel.CollapseAllCommand.Execute(null);

        ITreeNode leaf = viewModel.Groups.SelectMany(group => group.Children).First();

        viewModel.SelectedNode = leaf;

        Assert.Contains(documents.Tabs, tab => !tab.IsHome);
    }

    private static NavigationPanelViewModel Create()
    {
        return Create(out _);
    }

    private static NavigationPanelViewModel Create(out DocumentTabHost documents)
    {
        documents = new DocumentTabHost(NullLogger<DocumentTabHost>.Instance, () => new object());

        NavigationLeaf[] leaves =
        [
            new NavigationLeaf(NavigationGroups.General, "通知", IconKeys.Notification, 300, () => new object()),
            new NavigationLeaf(NavigationGroups.Platform, "日志", IconKeys.File, 100, () => new object()),
            new NavigationLeaf(NavigationGroups.Appearance, "主题", IconKeys.Appearance, 200, () => new object())
        ];

        return new NavigationPanelViewModel(
            "设置",
            leaves,
            documents,
            NullLogger<NavigationPanelViewModel>.Instance);
    }
}
