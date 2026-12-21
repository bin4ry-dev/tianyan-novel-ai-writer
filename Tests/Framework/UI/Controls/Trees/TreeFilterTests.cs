using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Trees;

public class TreeFilterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void FilterHidesBranchesWithNoMatchAndOpensTheOnesThatHaveOne()
    {
        TreeSource source = Create(out _);

        source.ApplyFilter(Matching("目标"));

        Assert.Equal(["第一卷", "目标章"], Titles(source));
    }

    [Fact]
    public void AMatchingParentWithoutMatchingChildrenStaysCollapsed()
    {
        TreeSource source = Create(out _);

        source.ApplyFilter(Matching("第一卷"));

        Assert.Equal(["第一卷"], Titles(source));
        Assert.False(source.Rows[0].IsExpanded);
    }

    [Fact]
    public void FilteringLeavesNodeExpansionUntouchedAndRestoresTheViewWhenCleared()
    {
        TreeSource source = Create(out Node volume);

        source.ApplyFilter(Matching("目标"));

        Assert.True(source.Rows[0].IsExpanded);
        Assert.False(volume.IsExpanded);

        source.ApplyFilter(null);

        Assert.Equal(["第一卷", "第二卷"], Titles(source));
        Assert.False(volume.IsExpanded);
    }

    [Fact]
    public async Task ExpansionMadeBeforeFilteringComesBackAfterTheFilterIsCleared()
    {
        TreeSource source = Create(out Node volume);
        await source.ExpandAsync(source.Rows[0], Token);

        source.ApplyFilter(Matching("第二卷"));

        Assert.Equal(["第二卷"], Titles(source));

        source.ApplyFilter(null);

        Assert.True(volume.IsExpanded);
        Assert.Equal(["第一卷", "目标章", "别的章", "第二卷"], Titles(source));
    }

    [Fact]
    public async Task ExpandingWhileFilteredDoesNotWriteBackToTheNode()
    {
        TreeSource source = Create(out Node volume);

        source.ApplyFilter(Matching("卷"));
        await source.ExpandAsync(source.Rows[0], Token);

        Assert.True(source.Rows[0].IsExpanded);
        Assert.False(volume.IsExpanded);
    }

    [Fact]
    public void IsFilteredReportsWhetherAPredicateIsInPlace()
    {
        TreeSource source = Create(out _);

        Assert.False(source.IsFiltered);

        source.ApplyFilter(Matching("目标"));

        Assert.True(source.IsFiltered);

        source.ApplyFilter(null);

        Assert.False(source.IsFiltered);
    }

    [Fact]
    public void FilteringADeepTreeKeepsTheWholeAncestorChainOfAMatch()
    {
        Node target = new("目标章");
        Node volume = new("第三卷", new Node("别的章"), target);
        Node work = new("作品", new Node("第一卷", new Node("无关章")), volume);

        TreeSource source = new();
        source.SetRoots([work, new Node("另一部作品", new Node("卷", new Node("章")))]);

        source.ApplyFilter(Matching("目标"));

        Assert.Equal(["作品", "第三卷", "目标章"], Titles(source));
        Assert.Equal([0, 1, 2], source.Rows.Select(row => row.Level).ToArray());
    }

    [Fact]
    public async Task ExpandingWhileFilteredOnlyBringsInTheMatchingChildren()
    {
        Node target = new("目标章");
        Node volume = new("卷", new Node("别的章"), target);

        TreeSource source = new();
        source.SetRoots([volume]);

        source.ApplyFilter(Matching("目标"));
        source.Collapse(source.Rows[0]);

        Assert.Single(source.Rows);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal(["卷", "目标章"], Titles(source));
    }

    private static TreeSource Create(out Node volume)
    {
        volume = new Node("第一卷", new Node("目标章"), new Node("别的章"));

        TreeSource source = new();
        source.SetRoots([volume, new Node("第二卷", new Node("无关章"))]);

        return source;
    }

    private static System.Func<ITreeNode, bool> Matching(string text)
    {
        return node => node is TitledNode titled && titled.Title.Contains(text);
    }

    private static string[] Titles(TreeSource source)
    {
        return source.Rows.Select(row => ((TitledNode)row.Node).Title).ToArray();
    }
}
