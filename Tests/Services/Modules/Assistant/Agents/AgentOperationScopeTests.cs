using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentOperationScopeTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task 一轮主对话只开一次作用域()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.Says("写好了");

        await DrainAsync(fixture, Ask("写一段"), Token);

        Assert.Single(fixture.Scope.Opened);
    }

    [Fact]
    public async Task 主对话派出子域时不再另开作用域()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"反派法师\"}")
            .Turn()
            .Says("写好了");

        await DrainAsync(fixture, Ask("写一个反派法师"), Token);

        Assert.Single(fixture.Scope.Opened);
        Assert.True(fixture.Clients.Handouts > 1, "这一轮应当既建了主对话的客户端也建了子域的");
    }

    [Fact]
    public async Task 对话先输出文字再派出子域仍能写入作品()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Says("先想一想")
            .Calling("call-sample", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"反派法师\"}")
            .Turn()
            .Says("写好了");

        await DrainAsync(fixture, Ask("写一个反派法师"), Token);

        Assert.NotEmpty(domain.Writes);
        Assert.Single(fixture.Scope.Opened);
    }

    [Fact]
    public async Task 流式请求失败后能用原操作标识继续对话()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.FailStreamingTimes = 1;
        fixture.Scripted.Says("写好了");

        GenerationRequest asked = Ask("写一段");

        InvalidOperationException failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DrainAsync(fixture, asked, Token));

        Assert.Equal("流式通道不可用", failed.Message);
        Assert.False(fixture.Scope.IsInside);

        List<GenerationUpdate> retried = await DrainAsync(
            fixture,
            asked with { Turn = new GenerationTurn.Resume() },
            Token);

        Assert.Contains(retried, update => update is GenerationUpdate.Text);
        Assert.False(fixture.Scope.IsInside);

        await fixture.Runner.ConcludeAsync(asked, produced: true, Token);

        Assert.Equal([asked.OperationId, asked.OperationId], fixture.Scope.Opened);
    }

    [Fact]
    public async Task 流式请求连续失败后能结束本次操作()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.FailStreamingTimes = 2;

        GenerationRequest asked = Ask("写一段");

        await Assert.ThrowsAsync<InvalidOperationException>(() => DrainAsync(fixture, asked, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => DrainAsync(fixture, asked with { Turn = new GenerationTurn.Resume() }, Token));

        Assert.False(fixture.Scope.IsInside);

        await fixture.Runner.ConcludeAsync(asked, produced: false, Token);

        Assert.Equal([asked.OperationId, asked.OperationId], fixture.Scope.Opened);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 主对话派出的子域调模型时仍在本轮作用域内(bool speaksFirst)
    {
        using AgentsFixture fixture = Dispatching(speaksFirst);

        GenerationRequest asked = Ask("写一个反派法师");

        await DrainAsync(fixture, asked, Token);

        Assert.Equal(3, fixture.Scripted.Operations.Count);
        Assert.All(fixture.Scripted.Operations, seen => Assert.Equal(asked.OperationId, seen));
    }

    [Fact]
    public async Task 计划步骤与收尾汇报调模型时仍在本轮作用域内()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("两步都做完了");

        GenerationRequest asked = Planned("先铺上游再铺下游");

        await DrainAsync(fixture, asked, Token);

        Assert.True(fixture.Scripted.Operations.Count >= 4, "主对话、两个子域、收尾汇报至少四次模型调用");
        Assert.All(fixture.Scripted.Operations, seen => Assert.Equal(asked.OperationId, seen));
    }

    [Fact]
    public async Task 本轮标识不漏到取更新的消费方()
    {
        using AgentsFixture fixture = Dispatching(speaksFirst: true);

        List<bool> inside = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Ask("写一个反派法师"), Token))
        {
            inside.Add(fixture.Scope.IsInside);
        }

        Assert.NotEmpty(inside);
        Assert.DoesNotContain(true, inside);
        Assert.False(fixture.Scope.IsInside);
    }

    [Fact]
    public async Task 消费方自己带着别的标识时子域用的仍是本轮标识()
    {
        using AgentsFixture fixture = Dispatching(speaksFirst: true);

        GenerationRequest asked = Ask("写一个反派法师");

        using (new GenerationScope().Begin("consumer-op"))
        {
            await DrainAsync(fixture, asked, Token);
        }

        Assert.Equal(3, fixture.Scripted.Operations.Count);
        Assert.All(fixture.Scripted.Operations, seen => Assert.Equal(asked.OperationId, seen));
        Assert.Equal([asked.OperationId], fixture.Scope.Opened);
    }

    [Fact]
    public async Task 消费方拿到第一条就停下时子域不会抢先开工()
    {
        using AgentsFixture fixture = Dispatching(speaksFirst: true);

        IAsyncEnumerator<GenerationUpdate> updates = fixture.Runner
            .RunAsync(Ask("写一个反派法师"), Token)
            .GetAsyncEnumerator(Token);

        try
        {
            Assert.True(await updates.MoveNextAsync());
            Assert.IsType<GenerationUpdate.Text>(updates.Current);
        }
        finally
        {
            await updates.DisposeAsync();
        }

        Assert.Equal(1, fixture.Scripted.Calls);
        Assert.False(fixture.Scope.IsInside);
    }

    [Fact]
    public async Task 一次计划里多个子域仍然只扣一次()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("两步都做完了");

        await DrainAsync(fixture, Planned("先铺上游再铺下游"), Token);

        Assert.Single(fixture.Scope.Opened);
    }

    [Fact]
    public async Task 逐章跑时每章各开一次作用域()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}");

        await DrainAsync(fixture, Chapters(domain.Key, "Sample-0001", "Sample-0002"), Token);

        Assert.Equal(2, fixture.Scope.Opened.Count);
        Assert.Equal(2, fixture.Scope.Opened.Distinct().Count());
    }

    [Fact]
    public async Task 逐章跑完之后作用域全部退出()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        await DrainAsync(fixture, Chapters(domain.Key, "Sample-0001"), Token);

        Assert.False(fixture.Scope.IsInside);
    }

    [Fact]
    public async Task 模型不可用时重试沿用同一次操作标识()
    {
        using AgentsFixture fixture = new();

        fixture.Clients.Available = false;

        GenerationRequest asked = Ask("写一段");

        await DrainAsync(fixture, asked, Token);
        Assert.Single(fixture.Scope.Opened);
        Assert.False(fixture.Scope.IsInside);

        await DrainAsync(fixture, asked with { Turn = new GenerationTurn.Resume() }, Token);
        await fixture.Runner.ConcludeAsync(asked, produced: false, Token);

        Assert.False(fixture.Scope.IsInside);
        Assert.Equal([asked.OperationId, asked.OperationId], fixture.Scope.Opened);
    }

    [Fact]
    public async Task 有产出的对话在收尾后释放作用域()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.Says("写好了");

        GenerationRequest asked = Ask("写一段");

        await DrainAsync(fixture, asked, Token);

        await fixture.Runner.ConcludeAsync(asked, produced: true, Token);

        Assert.False(fixture.Scope.IsInside);
    }

    [Fact]
    public async Task 逐章操作结束后只保留已执行章节的作用域记录()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        GenerationRequest asked = Chapters(domain.Key, "Sample-0001") with { OperationId = "op-根" };

        await DrainAsync(fixture, asked, Token);

        await fixture.Runner.ConcludeAsync(asked, produced: false, Token);

        Assert.Equal(["op-根-Sample-0001"], fixture.Scope.Opened);
        Assert.False(fixture.Scope.IsInside);
    }

    [Fact]
    public async Task 逐章跑到一半取消时停止当前章且不写入内容()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.HoldCall = 1;
        fixture.Scripted.HoldBeforeOutput = true;
        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        GenerationRequest asked = Chapters(domain.Key, "Sample-0001") with { OperationId = "op-根" };

        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        fixture.Scripted.Holding = cancel.Cancel;

        List<GenerationUpdate> updates = await DrainAsync(fixture, asked, cancel.Token).WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Equal(1, fixture.Scripted.Calls);
        Assert.Equal(["op-根-Sample-0001"], fixture.Scope.Opened);
        Assert.Empty(domain.Writes);
        Assert.True(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public async Task CancellingBeforeTheChapterStartsSkipsPreparationAndModelCalls()
    {
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        SampleDomain domain = new()
        {
            Observed = stage =>
            {
                if (stage == nameof(SampleDomain.ListAsync))
                {
                    cancel.Cancel();
                    cancel.Token.ThrowIfCancellationRequested();
                }
            }
        };
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        using AgentsFixture fixture = new(domain);
        fixture.Scripted.HoldCall = 1;
        fixture.Scripted.HoldBeforeOutput = true;
        GenerationRequest asked = Chapters(domain.Key, "Sample-0001") with { OperationId = "op-根" };
        List<GenerationUpdate> updates = await DrainAsync(fixture, asked, cancel.Token).WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(0, fixture.Scripted.Calls);
        Assert.False(fixture.Scope.IsInside);
        Assert.Empty(domain.Prepared);
        Assert.True(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public async Task 逐章的前置调用落地后取消保留已写入的内容()
    {
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        SampleDomain domain = new()
        {
            Owed = new AgentDomainCall(WorkId, SampleDomain.DomainKey) { ScopeId = "Sample-0000" },
            Landed = cancel.Cancel
        };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"补写的上一章\"}")
            .Turn()
            .Says("{\"generated\":\"这一章\"}");

        GenerationRequest asked = Chapters(domain.Key, "Sample-0001") with { OperationId = "op-根" };

        List<GenerationUpdate> updates = await DrainAsync(fixture, asked, cancel.Token);

        Assert.Equal("Sample-0000", Assert.Single(domain.Writes).ScopeId);
        Assert.False(fixture.Scope.IsInside);
        Assert.True(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public async Task 逐章写入完成后释放章节作用域()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        await DrainAsync(fixture, Chapters(domain.Key, "Sample-0001"), Token);

        Assert.NotEmpty(domain.Writes);
        Assert.False(fixture.Scope.IsInside);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task 没有操作标识的请求不进生成(string operationId)
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.Says("写好了");

        GenerationRequest naked = new(WorkId, SessionKey, new GenerationTurn.Message("写一段"))
        {
            OperationId = operationId
        };

        await Assert.ThrowsAsync<ArgumentException>(() => DrainAsync(fixture, naked, Token));

        Assert.Empty(fixture.Scope.Opened);
        Assert.Equal(0, fixture.Clients.Handouts);
    }

    [Fact]
    public async Task 用的是请求带来的标识不是自己新生成的()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.Says("写好了");

        GenerationRequest asked = new(WorkId, SessionKey, new GenerationTurn.Message("写一段"))
        {
            OperationId = "op-固定"
        };

        await DrainAsync(fixture, asked, Token);

        Assert.Equal(["op-固定"], fixture.Scope.Opened);
    }

    [Fact]
    public async Task 同一请求重发两次用的是同一个标识()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted.Says("第一次").Turn().Says("第二次");

        GenerationRequest asked = new(WorkId, SessionKey, new GenerationTurn.Message("写一段"))
        {
            OperationId = "op-重发"
        };

        await DrainAsync(fixture, asked, Token);
        await DrainAsync(fixture, asked with { Turn = new GenerationTurn.Resume() }, Token);

        Assert.Equal(["op-重发", "op-重发"], fixture.Scope.Opened);
    }

    [Fact]
    public async Task 逐章的标识从请求标识派生且带上条目()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}");

        GenerationRequest asked = Chapters(domain.Key, "Sample-0001", "Sample-0002") with
        {
            OperationId = "op-根"
        };

        await DrainAsync(fixture, asked, Token);

        Assert.Equal(["op-根-Sample-0001", "op-根-Sample-0002"], fixture.Scope.Opened);
    }

    [Fact]
    public async Task 同一章重跑两次标识不变()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"甲\"}");

        GenerationRequest asked = Chapters(domain.Key, "Sample-0001") with { OperationId = "op-根" };

        await DrainAsync(fixture, asked, Token);
        await DrainAsync(fixture, asked, Token);

        Assert.Equal(["op-根-Sample-0001", "op-根-Sample-0001"], fixture.Scope.Opened);
    }

    [Fact]
    public void 条目过长时派生的标识压在上限内()
    {
        string root = GenerationOperation.Create();
        string derived = GenerationOperation.Derive(root, new string('条', 200));

        Assert.True(
            derived.Length <= GenerationOperation.MaxLength,
            $"派生出来 {derived.Length} 个字符，超过 {GenerationOperation.MaxLength}");

        Assert.StartsWith(root, derived, StringComparison.Ordinal);
        Assert.Equal(derived, GenerationOperation.Derive(root, new string('条', 200)));
    }

    [Fact]
    public void 没有条目时派生回原标识()
    {
        Assert.Equal("op-1", GenerationOperation.Derive("op-1", string.Empty));
        Assert.Equal("op-1", GenerationOperation.Derive("op-1", "   "));
    }

    private static async Task<List<GenerationUpdate>> DrainAsync(
        AgentsFixture fixture,
        GenerationRequest request,
        CancellationToken token)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, token))
        {
            updates.Add(update);
        }

        return updates;
    }

    private static AgentsFixture Dispatching(bool speaksFirst)
    {
        SampleDomain domain = new();

        AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        if (speaksFirst)
        {
            fixture.Scripted.Says("先想一想");
        }

        fixture.Scripted
            .Calling("call-sample", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"反派法师\"}")
            .Turn()
            .Says("写好了");

        return fixture;
    }

    private static GenerationRequest Ask(string spoken)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(spoken)) { OperationId = GenerationOperation.Create() };
    }

    private static GenerationRequest Planned(string spoken)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(spoken))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan
        };
    }

    private static GenerationRequest Chapters(string domainKey, params string[] entryIds)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domainKey,
            EntryIds = [.. entryIds]
        };
    }

    private static Dictionary<string, object?> Steps(params (string Domain, string Query)[] steps)
    {
        string rows = string.Join(
            ",",
            steps.Select(step => "{\"domain\":" + JsonSerializer.Serialize(step.Domain)
                + ",\"arguments\":{\"query\":" + JsonSerializer.Serialize(step.Query) + "}}"));

        using JsonDocument document = JsonDocument.Parse("[" + rows + "]");

        return new Dictionary<string, object?> { ["steps"] = document.RootElement.Clone() };
    }
}
