using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentFeedbackTests
{
    [Fact]
    public async Task 三十个不同读取保留已执行结果并给模型一次收尾且历史记住真实阈值()
    {
        int reads = 0;
        SampleDomain domain = new() { Observed = method => reads += method == nameof(SampleDomain.ReadAsync) ? 1 : 0 };
        using AgentsFixture fixture = new(domain);

        for (int index = 1; index <= 30; index++)
        {
            fixture.Scripted.Calling("read-" + index, GenerationTools.Read, new Dictionary<string, object?>
            {
                [AgentTools.DomainArgument] = domain.Key,
                [AgentTools.EntryArgument] = "Sample-" + index.ToString("D4")
            });
        }

        fixture.Scripted.Turn().Says("已读到前十五条，剩余读取被系统限制，无法验证剩余内容。");
        GenerationRequest request = Ask("检查全部章节");
        List<GenerationUpdate> updates = await Run(fixture, request);

        Assert.Equal(15, reads);
        Assert.Equal(2, fixture.Scripted.Calls);
        Assert.Contains(updates, update => update is GenerationUpdate.Text { Delta: "已读到前十五条，剩余读取被系统限制，无法验证剩余内容。" });
        GenerationDiagnostic diagnostic = Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop!;
        Assert.Equal(GenerationCause.ToolCallLimit, diagnostic.Cause);
        Assert.Equal(16, diagnostic.Count);
        Assert.Equal(16, diagnostic.Limit);
        Assert.Single(updates.OfType<GenerationUpdate.Diagnostic>(), update => update.Detail == diagnostic);
        Assert.Contains("ToolCallLimit", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("Sample-0015", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("\"entryId\":\"Sample-0016\"", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
        Assert.Equal(ChatToolMode.None, fixture.Scripted.Options[1]!.ToolMode);

        fixture.Group.Forget();
        GenerationHistory history = await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, TestContext.Current.CancellationToken);
        Assert.Contains(history.Messages, message => message.Diagnostic == diagnostic);
        fixture.Scripted.Turn().Says("上一轮到了调用次数阈值。");
        await Run(fixture, Ask("为什么停了"));
        Assert.Contains("ToolCallLimit", fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
        Assert.Equal(15, reads);
    }

    [Fact]
    public async Task 同参数第三次拒绝但仍允许文字说明且下一轮预算独立()
    {
        int reads = 0;
        SampleDomain domain = new() { Observed = method => reads += method == nameof(SampleDomain.ListAsync) ? 1 : 0 };
        using AgentsFixture fixture = new(domain);

        for (int index = 1; index <= 3; index++)
        {
            fixture.Scripted.Calling("list-" + index, GenerationTools.List,
                new Dictionary<string, object?> { [AgentTools.DomainArgument] = domain.Key }).Turn();
        }

        fixture.Scripted.Says("相同参数已被限制，不能继续读取。");
        List<GenerationUpdate> updates = await Run(fixture, Ask("列条目"));
        Assert.Equal(2, reads);
        Assert.Equal(GenerationCause.RepeatedToolCall, Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop!.Cause);
        Assert.Contains(updates, update => update is GenerationUpdate.Text);

        fixture.Scripted.Turn().Calling("new-list", GenerationTools.List,
            new Dictionary<string, object?> { [AgentTools.DomainArgument] = domain.Key }).Turn().Says("本轮已读取。");
        updates = await Run(fixture, Ask("重新列一次"));
        Assert.Equal(3, reads);
        Assert.Null(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop);
    }

    [Fact]
    public async Task 知道前置缺失时界面事件和工具结果都带同一个原因()
    {
        SampleDomain domain = new() { Notice = "缺少大纲，尚未执行" };
        using AgentsFixture fixture = new(domain);
        fixture.Approvals.Remember();
        fixture.Scripted.Calling("blocked", domain.Key,
            new Dictionary<string, object?> { [SampleDomain.QueryField] = "生成一条", ["count"] = 1 })
            .Turn().Says("缺少大纲，这次没有执行。");
        List<GenerationUpdate> updates = await Run(fixture, Ask("生成一条"));
        Assert.Empty(domain.Writes);
        Assert.Contains(updates.OfType<GenerationUpdate.Diagnostic>(), update =>
            update.Detail.Cause == GenerationCause.Prerequisite && update.Detail.Detail == domain.Notice);
        Assert.Contains(domain.Notice, fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task 模型未配置时明确反馈且不消耗任何模型请求()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        fixture.Clients.Available = false;
        List<GenerationUpdate> updates = await Run(fixture, Ask("你好"));
        Assert.Equal(GenerationCause.ModelUnavailable, Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop!.Cause);
        Assert.Equal(0, fixture.Scripted.Calls);
    }

    [Fact]
    public async Task 重试说明带实际原因而不声称工具已经执行()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        fixture.Scripted.Says("重新回答。");
        GenerationDiagnostic cause = new(GenerationCause.FirstResponseTimeout) { Limit = 600 };
        await Run(fixture, Ask("问一句") with { Turn = new GenerationTurn.Resume { Previous = cause } });
        Assert.Contains("FirstResponseTimeout", fixture.Scripted.Prompts[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task 工具停用后模型仍调用时硬停且不会执行新工具或再请求模型()
    {
        int reads = 0;
        SampleDomain domain = new() { Observed = method => reads += method == nameof(SampleDomain.ListAsync) ? 1 : 0 };
        using AgentsFixture fixture = new(domain);

        for (int index = 1; index <= 4; index++)
        {
            fixture.Scripted.Calling("loop-" + index, GenerationTools.List,
                new Dictionary<string, object?> { [AgentTools.DomainArgument] = domain.Key }).Turn();
        }

        fixture.Scripted.Says("这条答复不应再请求");
        List<GenerationUpdate> updates = await Run(fixture, Ask("列一下"));
        Assert.Equal(2, reads);
        Assert.Equal(4, fixture.Scripted.Calls);
        Assert.Equal(ChatToolMode.None, fixture.Scripted.Options[^1]!.ToolMode);
        Assert.Equal(GenerationCause.RepeatedToolCall, Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop?.Cause);
        Assert.DoesNotContain(updates.OfType<GenerationUpdate.Text>(), text => text.Delta.Contains("不应再请求", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 批准后继续沿用原轮预算而不是重新获得十五次调用()
    {
        int reads = 0;
        SampleDomain domain = new() { Observed = method => reads += method == nameof(SampleDomain.ReadAsync) ? 1 : 0 };
        using AgentsFixture fixture = new(domain);

        for (int index = 1; index <= 15; index++)
        {
            fixture.Scripted.Calling("prior-" + index, GenerationTools.Read, new Dictionary<string, object?>
            {
                [AgentTools.DomainArgument] = domain.Key,
                [AgentTools.EntryArgument] = "Sample-" + index.ToString("D4")
            });
        }

        fixture.Scripted.Turn().Calling("pending-16", domain.Key,
            new Dictionary<string, object?> { [SampleDomain.QueryField] = "生成一条" }).Turn().Says("本次未执行写入。");
        List<GenerationUpdate> first = await Run(fixture, Ask("读完再生成"));
        GenerationUpdate.Approval pending = Assert.Single(first.OfType<GenerationUpdate.Approval>());
        Assert.Equal(15, reads);
        List<GenerationUpdate> resumed = await Run(fixture, Ask(string.Empty) with
        {
            Turn = new GenerationTurn.Approval(pending.CallId, true, string.Empty)
        });
        Assert.Empty(domain.Prepared);
        Assert.Empty(domain.Writes);
        Assert.Equal(GenerationCause.ToolCallLimit, Assert.IsType<GenerationUpdate.Completion>(resumed[^1]).Stop?.Cause);
        Assert.Contains("ToolCallLimit", fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task 工具文件失败传递同一结构化原因且原始异常不进工具结果()
    {
        SampleDomain domain = new()
        {
            Observed = method =>
            {
                if (method == nameof(SampleDomain.ReadAsync))
                {
                    throw new IOException("api_key=secret-value");
                }
            }
        };
        using AgentsFixture fixture = new(domain);
        fixture.Scripted.Calling("broken-read", GenerationTools.Read, new Dictionary<string, object?>
        {
            [AgentTools.DomainArgument] = domain.Key,
            [AgentTools.EntryArgument] = "Sample-0001"
        }).Turn().Says("这次读取失败，不能认定条目不存在。");
        List<GenerationUpdate> updates = await Run(fixture, Ask("读取这一条"));
        GenerationDiagnostic diagnostic = Assert.Single(updates.OfType<GenerationUpdate.Diagnostic>()).Detail;
        Assert.Equal(GenerationCause.StorageFailure, diagnostic.Cause);
        Assert.Equal(GenerationTools.Read, diagnostic.Tool);
        Assert.Contains("StorageFailure", fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("secret-value", fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
        fixture.Group.Forget();
        Assert.Contains((await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0001", null,
            TestContext.Current.CancellationToken)).Messages, message => message.Diagnostic == diagnostic);
    }

    [Fact]
    public async Task 取消后保存取消事实且重开仍保留()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        fixture.Scripted.HoldCall = 1;
        fixture.Scripted.HoldBeforeOutput = true;
        fixture.Scripted.Holding = stop.Cancel;
        fixture.Scripted.Says("尚未输出");
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Ask("取消这次"), stop.Token))
        {
            updates.Add(update);
        }

        Assert.Equal(GenerationCause.Cancelled, Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop?.Cause);
        fixture.Group.Forget();
        Assert.Contains((await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0001", null,
            TestContext.Current.CancellationToken)).Messages, message => message.Diagnostic?.Cause == GenerationCause.Cancelled);
    }

    [Fact]
    public async Task 写入失败不会覆盖原始生成异常或丢失其分类()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        fixture.Scripted.FailStreamingTimes = 1;
        fixture.Sessions.FailWrites = true;
        InvalidOperationException original = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(fixture, Ask("保留原始故障")));
        Assert.Equal("流式通道不可用", original.Message);
        Assert.Equal(GenerationCause.Unknown, GenerationDiagnostics.FromException(original).Cause);
        Assert.IsType<AggregateException>(original.Data["TY.Agents.Cleanup"]);
    }

    [Fact]
    public async Task 域会话保存原因仍使用域句柄而不建主对话句柄()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        GenerationDiagnostic diagnostic = new(GenerationCause.ValidationFailed) { Tool = domain.Key };
        GenerationRequest request = Ask(string.Empty) with { SessionKey = domain.Key };
        await fixture.Runner.DiagnoseAsync(request, diagnostic, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(global::TY.Modules.Assistant.Models.ModelPurpose.Chat, fixture.Clients.Requested);
        fixture.Group.Forget();
        Assert.Contains((await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null,
            TestContext.Current.CancellationToken)).Messages, message => message.Diagnostic == diagnostic);
    }

    [Fact]
    public async Task 主模型可用而子域模型未配置时给出实际配置原因而不是空结果()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        fixture.Clients.Structured = false;
        fixture.Approvals.Remember();
        fixture.Scripted.Calling("no-domain-model", domain.Key,
            new Dictionary<string, object?> { [SampleDomain.QueryField] = "生成一条" }).Turn().Says("结构化用途模型尚未配置。");
        List<GenerationUpdate> updates = await Run(fixture, Ask("生成一条"));
        Assert.Empty(domain.Writes);
        Assert.Equal(2, fixture.Scripted.Calls);
        GenerationDiagnostic diagnostic = Assert.Single(updates.OfType<GenerationUpdate.Diagnostic>()).Detail;
        Assert.Equal(GenerationCause.ModelUnavailable, diagnostic.Cause);
        Assert.Equal(domain.Key, diagnostic.Tool);
        Assert.Contains("ModelUnavailable", fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("length", GenerationCause.OutputLimit)]
    [InlineData("content_filter", GenerationCause.ContentFiltered)]
    public async Task 子域厂商结束原因桥接到主模型并保存历史(string finish, GenerationCause cause)
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        fixture.Approvals.Remember();
        fixture.Scripted.Finishes.Enqueue(ChatFinishReason.Stop);
        fixture.Scripted.Finishes.Enqueue(new ChatFinishReason(finish));
        fixture.Scripted.Finishes.Enqueue(ChatFinishReason.Stop);
        fixture.Scripted.Calling("limited-domain", domain.Key,
            new Dictionary<string, object?> { [SampleDomain.QueryField] = "生成一条" })
            .Turn().Thinks("只有思考，没有可用条目").Turn().Says("这一轮没有生成条目。");
        List<GenerationUpdate> updates = await Run(fixture, Ask("生成一条"));
        Assert.Empty(domain.Writes);
        GenerationDiagnostic diagnostic = Assert.Single(updates.OfType<GenerationUpdate.Diagnostic>()).Detail;
        Assert.Equal(cause, diagnostic.Cause);
        Assert.Contains(cause.ToString(), fixture.Scripted.Prompts[^1], StringComparison.Ordinal);
        fixture.Group.Forget();
        Assert.Contains((await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0001", null,
            TestContext.Current.CancellationToken)).Messages, message => message.Diagnostic == diagnostic);
    }

    [Fact]
    public async Task 外层确认首响应超时后替换底层的泛化取消原因()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        fixture.Scripted.Says("已保留请求");
        GenerationRequest request = Ask("等待响应");
        await Run(fixture, request);
        await fixture.Runner.DiagnoseAsync(request, new(GenerationCause.Cancelled), TestContext.Current.CancellationToken);
        GenerationDiagnostic timeout = new(GenerationCause.FirstResponseTimeout) { Limit = 600 };
        await fixture.Runner.DiagnoseAsync(request, timeout, TestContext.Current.CancellationToken);
        fixture.Group.Forget();
        GenerationHistory history = await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, TestContext.Current.CancellationToken);
        Assert.Equal(timeout, Assert.Single(history.Messages, message => message.Diagnostic is not null).Diagnostic);
    }

    private static GenerationRequest Ask(string body) => new("Work-0001", "Conversation-0001", new GenerationTurn.Message(body))
    {
        OperationId = GenerationOperation.Create()
    };

    private static async Task<List<GenerationUpdate>> Run(AgentsFixture fixture, GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        return updates;
    }
}
