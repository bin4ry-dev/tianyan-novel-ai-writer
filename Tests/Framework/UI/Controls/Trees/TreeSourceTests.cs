using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Trees;

public class TreeSourceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void RootsFlattenWithoutTheirChildrenUntilExpanded()
    {
        TreeSource source = Create(out _);

        Assert.Equal(["第一卷", "第二卷"], Titles(source));
    }

    [Fact]
    public async Task ExpandingInsertsChildrenRightAfterTheirParent()
    {
        TreeSource source = Create(out _);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal(["第一卷", "第一章", "第二章", "第二卷"], Titles(source));
        Assert.Equal([0, 1, 1, 0], source.Rows.Select(row => row.Level).ToArray());
    }

    [Fact]
    public void NodesAlreadyMarkedExpandedAreFlattenedOpenOnFirstBuild()
    {
        Node chapter = new("第一章");
        Node volume = new("第一卷", chapter) { IsExpanded = true };

        TreeSource source = new();
        source.SetRoots([volume]);

        Assert.Equal(["第一卷", "第一章"], Titles(source));
        Assert.True(source.Rows[0].IsExpanded);
    }

    [Fact]
    public async Task CollapsingRemovesTheWholeSubtreeNotJustDirectChildren()
    {
        Node leaf = new("末节");
        Node middle = new("中节", leaf);
        Node root = new("根");
        TreeSource source = new();
        source.SetRoots([new Node("根上", middle), root]);

        await source.ExpandAsync(source.Rows[0], Token);
        await source.ExpandAsync(source.Rows[1], Token);

        Assert.Equal(["根上", "中节", "末节", "根"], Titles(source));

        source.Collapse(source.Rows[0]);

        Assert.Equal(["根上", "根"], Titles(source));
    }

    [Fact]
    public async Task TogglingWritesTheStateBackToTheNodeSoConsumersCanPersistIt()
    {
        TreeSource source = Create(out Node volume);

        await source.ToggleAsync(source.Rows[0], Token);

        Assert.True(volume.IsExpanded);
        Assert.Equal([volume], source.ExpandedNodes());

        await source.ToggleAsync(source.Rows[0], Token);

        Assert.False(volume.IsExpanded);
        Assert.Empty(source.ExpandedNodes());
    }

    [Fact]
    public async Task NodesWithoutChildrenNeverExpand()
    {
        TreeSource source = new();
        source.SetRoots([new Node("孤节")]);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.False(source.Rows[0].IsExpanded);
        Assert.Single(source.Rows);
    }

    [Fact]
    public async Task LevelDrivesIndentSoTheTemplateNeedsNoConverter()
    {
        TreeSource source = Create(out _);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal(new Thickness(0, 0, 0, 0), source.Rows[0].Indent);
        Assert.Equal(new Thickness(TreeRow.IndentStep, 0, 0, 0), source.Rows[1].Indent);
    }

    [Fact]
    public async Task SmallExpandRaisesPerItemEventsSoSelectionAndScrollSurvive()
    {
        TreeSource source = Create(out _);
        List<NotifyCollectionChangedAction> actions = Watch(source);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal([NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add], actions);
    }

    [Fact]
    public async Task LargeExpandRaisesOneResetInsteadOfOneEventPerRow()
    {
        Node volume = new("大卷", Enumerable.Range(1, 500).Select(index => (ITreeNode)new Node($"第{index}章")).ToArray());
        TreeSource source = new();
        source.SetRoots([volume]);

        List<NotifyCollectionChangedAction> actions = Watch(source);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
        Assert.Equal(501, source.Rows.Count);

        actions.Clear();
        source.Collapse(source.Rows[0]);

        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
        Assert.Single(source.Rows);
    }

    [Fact]
    public async Task RevealExpandsEveryAncestorAndReturnsTheRow()
    {
        Node target = new("目标章");
        Node volume = new("卷", target);
        TreeSource source = new();
        source.SetRoots([new Node("作品", volume)]);

        TreeRow? row = await source.RevealAsync(target, Token);

        Assert.NotNull(row);
        Assert.Same(target, row!.Node);
        Assert.Equal(["作品", "卷", "目标章"], Titles(source));
    }

    [Fact]
    public async Task MoveRightExpandsFirstThenDescends()
    {
        TreeSource source = Create(out _);

        Assert.Null(await source.MoveRightAsync(source.Rows[0], Token));
        Assert.True(source.Rows[0].IsExpanded);

        TreeRow? descended = await source.MoveRightAsync(source.Rows[0], Token);

        Assert.Same(source.Rows[1], descended);
    }

    [Fact]
    public async Task MoveLeftCollapsesFirstThenAscends()
    {
        TreeSource source = Create(out _);
        await source.ExpandAsync(source.Rows[0], Token);

        TreeRow child = source.Rows[1];

        Assert.Same(source.Rows[0], source.MoveLeft(child));
        Assert.Null(source.MoveLeft(source.Rows[0]));
        Assert.False(source.Rows[0].IsExpanded);
    }

    private static TreeSource Create(out Node volume)
    {
        volume = new Node("第一卷", new Node("第一章"), new Node("第二章"));

        TreeSource source = new();
        source.SetRoots([volume, new Node("第二卷")]);

        return source;
    }

    private static List<NotifyCollectionChangedAction> Watch(TreeSource source)
    {
        List<NotifyCollectionChangedAction> actions = [];

        ((INotifyCollectionChanged)source.Rows).CollectionChanged += (_, args) => actions.Add(args.Action);

        return actions;
    }

    private static string[] Titles(TreeSource source)
    {
        return source.Rows.Select(row => ((TitledNode)row.Node).Title).ToArray();
    }
}
