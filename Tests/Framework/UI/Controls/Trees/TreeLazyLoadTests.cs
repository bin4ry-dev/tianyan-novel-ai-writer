using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Trees;

public class TreeLazyLoadTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void LazyNodeShowsTheArrowBeforeItsChildrenAreLoaded()
    {
        LazyNode volume = Volume(out _);
        TreeSource source = new();
        source.SetRoots([volume]);

        Assert.True(source.Rows[0].HasChildren);
        Assert.Empty(volume.Children);
        Assert.Equal(0, volume.Loads);
    }

    [Fact]
    public async Task ChildrenAreLoadedOnTheFirstExpandAndReusedAfterwards()
    {
        LazyNode volume = Volume(out _);
        TreeSource source = new();
        source.SetRoots([volume]);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal(1, volume.Loads);
        Assert.Equal(2, source.Rows.Count);

        source.Collapse(source.Rows[0]);
        await source.ExpandAsync(source.Rows[0], Token);

        Assert.Equal(1, volume.Loads);
        Assert.Equal(2, source.Rows.Count);
    }

    [Fact]
    public async Task ACanceledTokenLeavesTheRowCollapsed()
    {
        LazyNode volume = Volume(out _);
        TreeSource source = new();
        source.SetRoots([volume]);

        using CancellationTokenSource canceled = new();
        canceled.Cancel();

        await source.ExpandAsync(source.Rows[0], canceled.Token);

        Assert.False(source.Rows[0].IsExpanded);
        Assert.Single(source.Rows);
    }

    [Fact]
    public async Task CollapsingWhileLoadingCancelsTheLoad()
    {
        TaskCompletionSource gate = new();
        bool observed = false;

        LazyNode volume = new("卷", async token =>
        {
            using (token.Register(() =>
            {
                observed = true;
                gate.TrySetResult();
            }))
            {
                await gate.Task;
            }

            token.ThrowIfCancellationRequested();

            return [new Node("第一章")];
        });

        TreeSource source = new();
        source.SetRoots([volume]);

        Task expanding = source.ExpandAsync(source.Rows[0], Token);

        source.Collapse(source.Rows[0]);

        await expanding;

        Assert.True(observed);
        Assert.False(source.Rows[0].IsExpanded);
        Assert.Single(source.Rows);
    }

    [Fact]
    public async Task LoadingFlagIsClearedWhenTheLoadFinishes()
    {
        LazyNode volume = Volume(out _);
        TreeSource source = new();
        source.SetRoots([volume]);

        await source.ExpandAsync(source.Rows[0], Token);

        Assert.False(source.Rows[0].IsLoading);
    }

    private static LazyNode Volume(out Node chapter)
    {
        Node created = new("第一章");
        chapter = created;

        return new LazyNode("卷", _ => Task.FromResult<IReadOnlyList<ITreeNode>>([created]));
    }
}
