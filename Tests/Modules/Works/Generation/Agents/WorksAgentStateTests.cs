using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksAgentStateTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadBaselinesAreIsolatedByOperationAndReleasedOnlyAtItsEnd()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        GenerationScope scope = new();
        WorkAgentState state = new(scope, fixture.Storage, fixture.Scope);

        using (scope.Begin("first"))
        {
            state.Kept[state.Key(work.Id, "Chapter-0001")] = "第一轮正文";
            state.Seen[state.Key(work.Id, "Character-0001")] = new Dictionary<string, JsonElement>();
        }

        using (scope.Begin("second"))
        {
            Assert.False(state.Kept.ContainsKey(state.Key(work.Id, "Chapter-0001")));
            state.Kept[state.Key(work.Id, "Chapter-0001")] = "第二轮正文";
        }

        fixture.Storage.Forget();
        Assert.Equal(2, state.Kept.Count);

        state.Complete(work.Id, "first");

        Assert.Empty(state.Seen);
        Assert.Equal("第二轮正文", Assert.Single(state.Kept).Value);
        fixture.Storage.Forget(work.Id);
        Assert.Empty(state.Kept);
    }
}
