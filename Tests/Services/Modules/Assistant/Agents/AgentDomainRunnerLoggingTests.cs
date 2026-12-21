using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentDomainRunnerLoggingTests
{
    [Fact]
    public async Task 域每轮用量统计只记录调试且输出和统计保持不变()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        fixture.Scripted.Says("{\"generated\":\"样例正文\"}").Reports(123, 45);

        AgentLog<AgentDomainRunner> logger = new();
        AgentDomainRunner runner = NewRunner(fixture, logger);
        using JsonDocument arguments = JsonDocument.Parse("""{"query":"写一个样例"}""");

        AgentDomainRun? result = await runner.RunAsync(
            domain,
            new AgentDomainCall("Work-0001", domain.Key) { Arguments = arguments.RootElement.Clone() },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(123, result.InputTokens);
        Assert.Equal(45, result.OutputTokens);
        Assert.Contains("样例正文", result.Generated.GetRawText(), StringComparison.Ordinal);

        AgentLogEntry entry = Assert.Single(logger.Entries);

        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Contains("123", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 摘除废稿的正常过程只记录调试且仍保留应有历史(bool forget)
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        AgentHandle handle = (await fixture.Group.DomainAsync(domain, "Work-0001", null, TestContext.Current.CancellationToken))!;
        handle.Session.SetInMemoryChatHistory(
        [
            new ChatMessage(ChatRole.User, "最初请求"),
            new ChatMessage(ChatRole.Assistant, "废稿"),
            new ChatMessage(ChatRole.User, "修订请求"),
            new ChatMessage(ChatRole.Assistant, "修订正文")
        ]);

        AgentLog<AgentDomainRunner> logger = new();
        AgentDomainRunner runner = NewRunner(fixture, logger);
        AgentDomainCall call = new("Work-0001", domain.Key);

        if (forget)
        {
            await runner.ForgetAsync(domain, call, 1, TestContext.Current.CancellationToken);
        }
        else
        {
            await runner.DiscardAsync(domain, call, 0, TestContext.Current.CancellationToken);
        }

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));
        Assert.NotNull(history);
        Assert.Equal(2, history.Count);
        Assert.Equal("最初请求", history[0].Text);
        Assert.Equal(forget ? "修订正文" : "废稿", history[^1].Text);

        AgentLogEntry entry = Assert.Single(logger.Entries);

        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Null(entry.Failure);
    }

    [Fact]
    public async Task 摘除域废稿时系统原因不计作作者的一次修订请求()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        AgentHandle handle = (await fixture.Group.DomainAsync(domain, "Work-0001", null, TestContext.Current.CancellationToken))!;
        handle.Session.SetInMemoryChatHistory(
        [
            new ChatMessage(ChatRole.User, "最初请求"),
            new ChatMessage(ChatRole.Assistant, "废稿")
        ]);
        await fixture.Runner.DiagnoseAsync(new("Work-0001", domain.Key, new GenerationTurn.Resume()),
            new(GenerationCause.ValidationFailed) { Tool = domain.Key }, TestContext.Current.CancellationToken);
        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));
        history!.Add(new ChatMessage(ChatRole.User, "修订请求"));
        history.Add(new ChatMessage(ChatRole.Assistant, "修订正文"));
        handle.Session.SetInMemoryChatHistory(history);
        await NewRunner(fixture, new AgentLog<AgentDomainRunner>()).ForgetAsync(domain,
            new("Work-0001", domain.Key), 1, TestContext.Current.CancellationToken);
        Assert.True(handle.Session.TryGetInMemoryChatHistory(out history));
        Assert.Equal(["最初请求", "修订正文"], history!.Select(message => message.Text));
    }

    [Fact]
    public async Task InstructionReuseChecksTheCompleteInputsRatherThanOnlyARevisionOrDomainId()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        AgentDomainRunner runner = NewRunner(fixture, new AgentLog<AgentDomainRunner>());
        string first = runner.Instruct(domain);
        Assert.Same(first, runner.Instruct(domain));

        await fixture.SeedPromptAsync(domain.Key, "更新后的完整指令");
        string updated = runner.Instruct(domain);
        Assert.NotEqual(first, updated);
        Assert.Contains("更新后的完整指令", updated, StringComparison.Ordinal);
        Assert.Same(updated, runner.Instruct(domain));
        SampleDomain otherContract = new() { OutputContract = "同域的新出参契约" };
        string changed = runner.Instruct(otherContract);
        Assert.Contains("同域的新出参契约", changed, StringComparison.Ordinal);
        Assert.Equal(updated, runner.Instruct(domain));
    }

    [Fact(Explicit = true)]
    public void ReportInstructionAssemblyReuse()
    {
        SampleDomain domain = new() { OutputContract = new string('约', 16000) };
        using AgentsFixture fixture = new(domain);
        AgentDomainRunner runner = NewRunner(fixture, new AgentLog<AgentDomainRunner>());
        global::TY.Tests.Framework.Common.ProbeReport report = new("完整指令复用");

        for (int round = 0; round < report.Repeat + 3; round++)
        {
            report.Warming = round < 3;
            string before = report.Measure("B19 原完整指令拼装", () => AgentComposer.Instruct(domain.Instructions, fixture.Catalog.ForDomain(domain.Key), domain.OutputContract));
            string after = report.Measure("B19 完整输入相等复用", () => runner.Instruct(domain));
            Assert.Equal(before, after);
            report.Output("B19 完整指令", after);
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static AgentDomainRunner NewRunner(AgentsFixture fixture, AgentLog<AgentDomainRunner> logger)
    {
        return new AgentDomainRunner(
            fixture.Directives,
            fixture.Catalog,
            logger,
            (domain, workId, scopeId, token) => fixture.Group.DomainAsync(domain, workId, scopeId, token),
            (handle, token) => fixture.Group.SaveAsync(handle, token),
            TimeProvider.System,
            () => fixture.Clients.Idle,
            fixture.Group.Hold);
    }
}
