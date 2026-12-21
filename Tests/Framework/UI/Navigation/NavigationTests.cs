using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using global::TY.Framework.UI.Icons;
using global::TY.Framework.UI.Navigation;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Navigation;

public class NavigationGroupTests
{
    private static readonly string[] SharedBuckets = ["Common", "UI"];

    private static readonly string[] Layers = ["Framework", "Modules"];

    private static readonly string[] BusinessesAtSecondLevel = ["Works"];

    [Fact]
    public void EveryGroupKeyHasAMatchingCategoryDirectory()
    {
        foreach (NavigationGroup group in NavigationGroups.All)
        {
            bool found = Layers.Any(layer => Directory.Exists(Path.Combine(SourceRoot(), layer, group.Key)));

            Assert.True(found, $"分类表里的 {group.Key} 在 Framework 与 Modules 下都没有对应目录");
        }
    }

    [Fact]
    public void EveryCategoryDirectoryIsDeclaredInTheGroupTable()
    {
        foreach (string layer in Layers)
        {
            string root = Path.Combine(SourceRoot(), layer);

            IEnumerable<string> categories = Directory
                .GetDirectories(root)
                .Select(Path.GetFileName)
                .Where(name => name is not null)
                .Select(name => name!)
                .Where(name => !SharedBuckets.Contains(name))
                .Where(name => !BusinessesAtSecondLevel.Contains(name));

            foreach (string category in categories)
            {
                Assert.True(
                    NavigationGroups.Find(category) is not null,
                    $"{layer}\\{category} 没有登记进分类表，它的业务不会出现在项目栏里");
            }
        }
    }

    [Fact]
    public void GroupKeysAndOrdersAreUnique()
    {
        Assert.Equal(NavigationGroups.All.Count, NavigationGroups.All.Select(group => group.Key).Distinct().Count());
        Assert.Equal(NavigationGroups.All.Count, NavigationGroups.All.Select(group => group.Order).Distinct().Count());
    }

    [Fact]
    public void EveryGroupCarriesATitleAndAnIconKey()
    {
        foreach (NavigationGroup group in NavigationGroups.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(group.Title));
            Assert.False(string.IsNullOrWhiteSpace(group.IconKey));
        }
    }

    [Fact]
    public void UnknownGroupKeyResolvesToNothing()
    {
        Assert.Null(NavigationGroups.Find("根本不存在的分类"));
    }

    [Fact]
    public void GroupNodesCarryNoPageSoTheyCannotOpenATab()
    {
        Assert.False(typeof(NavigationEntry).IsAssignableFrom(typeof(NavigationGroup)));
        Assert.Null(typeof(NavigationGroup).GetProperty("Page"));
    }

    [Fact]
    public void AGroupWithoutLeavesReportsNoChildrenSoItNeverShowsAnArrow()
    {
        NavigationGroup group = NavigationGroups.All[0];

        Assert.False(group.HasChildren);
        Assert.Empty(group.Children);
    }

    [Fact]
    public void PopulatedGroupsExposeTheirLeavesAsTreeChildrenInOrder()
    {
        IReadOnlyList<NavigationGroup> groups = NavigationGroups.Populate(
        [
            Leaf(NavigationGroups.Platform, "更新", 200),
            Leaf(NavigationGroups.Platform, "日志", 100)
        ]);

        NavigationGroup platform = Assert.Single(groups);

        Assert.Equal(NavigationGroups.Platform, platform.Key);
        Assert.Equal(["日志", "更新"], platform.Children.Cast<NavigationLeaf>().Select(leaf => leaf.Title).ToArray());
    }

    [Fact]
    public void CategoriesWithoutAnyBusinessNeverAppear()
    {
        IReadOnlyList<NavigationGroup> groups = NavigationGroups.Populate([Leaf(NavigationGroups.Appearance, "主题", 100)]);

        Assert.Equal([NavigationGroups.Appearance], groups.Select(group => group.Key).ToArray());
    }

    [Fact]
    public void PopulatedGroupsKeepTheTableOrder()
    {
        IReadOnlyList<NavigationGroup> groups = NavigationGroups.Populate(
        [
            Leaf(NavigationGroups.Platform, "日志", 100),
            Leaf(NavigationGroups.Appearance, "主题", 100)
        ]);

        Assert.Equal([NavigationGroups.Appearance, NavigationGroups.Platform], groups.Select(group => group.Key).ToArray());
    }

    private static NavigationLeaf Leaf(string group, string title, int order)
    {
        return new NavigationLeaf(group, title, IconKeys.File, order, () => new object());
    }

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }
}
