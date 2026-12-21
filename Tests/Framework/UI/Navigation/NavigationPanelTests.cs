using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Icons;
using global::TY.Framework.UI.Navigation;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Navigation;

public class NavigationPanelViewModelTests
{
    [Fact]
    public void TitleComesFromRegistrationInsteadOfTheMarkup()
    {
        NavigationPanelViewModel viewModel = Create(out _);

        Assert.Equal("设置", viewModel.Title);
    }

    [Fact]
    public void BusinessesAreGroupedUnderTheirCategoryInTableOrder()
    {
        NavigationPanelViewModel viewModel = Create(out _);

        Assert.Equal(["外观", "常规", "系统"], viewModel.Groups.Select(group => group.Title).ToArray());
        Assert.Equal(["主题"], Titles(viewModel, 0));
        Assert.Equal(["通知"], Titles(viewModel, 1));
        Assert.Equal(["日志"], Titles(viewModel, 2));
    }

    [Fact]
    public void GroupsStartCollapsedSoThePanelOpensShort()
    {
        NavigationPanelViewModel viewModel = Create(out _);

        Assert.All(viewModel.Groups, group => Assert.False(group.IsExpanded));
    }

    [Fact]
    public void SelectingABusinessOpensItAsATabIdPrefixedWithItsGroup()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);

        viewModel.SelectedNode = Leaf(viewModel, 0, 0);

        DocumentTab tab = Assert.Single(documents.Tabs);

        Assert.Equal("Appearance:主题", tab.Id);
        Assert.Equal("主题", tab.Title);
    }

    [Fact]
    public void SelectingACategoryOpensNothingBecauseItHasNoPage()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);

        viewModel.SelectedNode = viewModel.Groups[0];

        DocumentTab home = Assert.Single(documents.Tabs);

        Assert.True(home.IsHome);
    }

    [Fact]
    public void BusinessesFromDifferentCategoriesNeverCollideOnTabId()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);

        viewModel.SelectedNode = Leaf(viewModel, 2, 0);
        viewModel.SelectedNode = Leaf(viewModel, 1, 0);

        Assert.Equal(["Platform:日志", "General:通知"], documents.Tabs.Select(tab => tab.Id).ToArray());
    }

    [Fact]
    public void ReopeningTheSameBusinessReusesItsTab()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);
        NavigationLeaf themes = Leaf(viewModel, 0, 0);

        viewModel.SelectedNode = themes;
        viewModel.SelectedNode = Leaf(viewModel, 2, 0);
        viewModel.OpenCommand.Execute(themes);

        Assert.Equal(2, documents.Tabs.Count);
    }

    [Fact]
    public void ClickingABusinessSwitchesToItEvenWhenItStaysTheSelectedNode()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);
        NavigationLeaf log = Leaf(viewModel, 2, 0);
        NavigationLeaf notice = Leaf(viewModel, 1, 0);

        viewModel.SelectedNode = log;
        viewModel.SelectedNode = notice;

        documents.Activate(documents.Tabs.First(tab => tab.Id == "Platform:日志"));

        Assert.Equal("Platform:日志", documents.ActiveTab?.Id);

        viewModel.ActivateCommand.Execute(notice);

        Assert.Equal("General:通知", documents.ActiveTab?.Id);
    }

    [Fact]
    public void ClickingACategoryActivatesNothingBecauseItHasNoPage()
    {
        NavigationPanelViewModel viewModel = Create(out DocumentTabHost documents);

        viewModel.ActivateCommand.Execute(viewModel.Groups[0]);

        Assert.True(Assert.Single(documents.Tabs).IsHome);
    }

    [Fact]
    public void BusinessPageIsBuiltOnFirstAccessAndThenReused()
    {
        int built = 0;
        NavigationLeaf leaf = new(NavigationGroups.Platform, "日志", IconKeys.File, 100, () =>
        {
            built++;

            return new object();
        });

        Assert.Equal(0, built);
        Assert.Same(leaf.Page, leaf.Page);
        Assert.Equal(1, built);
    }

    [Fact]
    public void ThePanelFeedsItsGroupsIntoTheTreeAndShowsOnlyTheCategories()
    {
        UIThread.Run(() =>
        {
            NavigationPanel panel = new(Create(out _));

            Window window = new()
            {
                Width = 300,
                Height = 400,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = panel
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                TreeList tree = Assert.IsType<TreeList>(Find<TreeList>(panel));

                Assert.Equal(3, tree.Source.Rows.Count);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static T? Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                return match;
            }

            T? nested = Find<T>(child);

            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static NavigationLeaf Leaf(NavigationPanelViewModel viewModel, int group, int index)
    {
        return (NavigationLeaf)viewModel.Groups[group].Children[index];
    }

    private static string[] Titles(NavigationPanelViewModel viewModel, int group)
    {
        return viewModel.Groups[group].Children.Cast<NavigationLeaf>().Select(leaf => leaf.Title).ToArray();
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
