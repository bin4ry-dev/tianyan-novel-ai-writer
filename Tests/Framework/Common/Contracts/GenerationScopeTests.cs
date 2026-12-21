using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Framework.Common.Contracts;

public class GenerationScopeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void 没开作用域时不在里面()
    {
        GenerationScope scope = new();

        Assert.False(scope.IsInside);
        Assert.Equal(string.Empty, scope.Current);
    }

    [Fact]
    public void 开了作用域就拿得到操作标识()
    {
        GenerationScope scope = new();

        using IDisposable held = scope.Begin("op-1");

        Assert.True(scope.IsInside);
        Assert.Equal("op-1", scope.Current);
    }

    [Fact]
    public void 退出作用域后回到外面()
    {
        GenerationScope scope = new();

        using (scope.Begin("op-1"))
        {
            Assert.True(scope.IsInside);
        }

        Assert.False(scope.IsInside);
    }

    [Fact]
    public void 操作标识前后空白被修掉()
    {
        GenerationScope scope = new();

        using IDisposable held = scope.Begin("  op-1  ");

        Assert.Equal("op-1", scope.Current);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 空的操作标识直接报错(string operationId)
    {
        GenerationScope scope = new();

        Assert.Throws<ArgumentException>(() => scope.Begin(operationId));
    }

    [Fact]
    public void 嵌套时里层盖住外层退出后外层回来()
    {
        GenerationScope scope = new();

        using (scope.Begin("外"))
        {
            Assert.Equal("外", scope.Current);

            using (scope.Begin("内"))
            {
                Assert.Equal("内", scope.Current);
            }

            Assert.Equal("外", scope.Current);
        }

        Assert.False(scope.IsInside);
    }

    [Fact]
    public void 重复释放不会把外层也清掉()
    {
        GenerationScope scope = new();

        using (scope.Begin("外"))
        {
            IDisposable inner = scope.Begin("内");

            inner.Dispose();
            inner.Dispose();

            Assert.Equal("外", scope.Current);
        }
    }

    [Fact]
    public async Task 子任务继承同一个操作标识()
    {
        GenerationScope scope = new();
        List<string> seen = [];

        using IDisposable held = scope.Begin("op-1");

        await Task.WhenAll(
            Task.Run(() => seen.Add(scope.Current), Token),
            Task.Run(
                async () =>
                {
                    await Task.Yield();

                    seen.Add(scope.Current);
                },
                Token));

        Assert.Equal(["op-1", "op-1"], [.. seen]);
    }

    [Fact]
    public async Task 两条并行的操作各自隔离()
    {
        GenerationScope scope = new();
        string first = string.Empty;
        string second = string.Empty;

        await Task.WhenAll(
            Task.Run(
                async () =>
                {
                    using IDisposable held = scope.Begin("甲");

                    await Task.Delay(20, Token);

                    first = scope.Current;
                },
                Token),
            Task.Run(
                async () =>
                {
                    using IDisposable held = scope.Begin("乙");

                    await Task.Delay(10, Token);

                    second = scope.Current;
                },
                Token));

        Assert.Equal("甲", first);
        Assert.Equal("乙", second);
        Assert.False(scope.IsInside);
    }

    [Fact]
    public void 每次生成的操作标识都不一样()
    {
        HashSet<string> seen = [];

        for (int index = 0; index < 100; index++)
        {
            Assert.True(seen.Add(GenerationOperation.Create()));
        }

        Assert.All(seen, one => Assert.True(one.Length <= GenerationOperation.MaxLength));
    }
}
