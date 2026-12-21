using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentToolBudgetTests
{
    [Fact]
    public void 重复判断按规范化参数而不按对象键顺序()
    {
        AgentToolBudget budget = new();
        AIFunctionArguments first = Args("""{"query":"相同","options":{"a":1,"b":2}}""");
        AIFunctionArguments reordered = Args("""{"options":{"b":2,"a":1},"query":"相同"}""");
        Assert.Null(budget.Admit("读取", first));
        Assert.Null(budget.Admit("读取", reordered));
        GenerationDiagnostic blocked = budget.Admit("读取", first)!;
        Assert.Equal(GenerationCause.RepeatedToolCall, blocked.Cause);
        Assert.Equal(3, blocked.Count);
        Assert.Equal(3, blocked.Limit);
        budget.Begin();
        Assert.Null(budget.Stopped);
        Assert.Null(budget.Admit("读取", first));
    }

    [Fact]
    public void 不同参数只命中累计次数而不是重复保护()
    {
        AgentToolBudget budget = new();

        for (int index = 0; index < AgentToolBudget.CallThreshold - 1; index++)
        {
            Assert.Null(budget.Admit("读取", new AIFunctionArguments { ["entry"] = index }));
        }

        GenerationDiagnostic blocked = budget.Admit("读取", new AIFunctionArguments { ["entry"] = 16 })!;
        Assert.Equal(GenerationCause.ToolCallLimit, blocked.Cause);
        Assert.Equal(16, blocked.Count);
        Assert.Equal(blocked, budget.Admit("别的工具", new AIFunctionArguments()));
    }

    [Theory]
    [InlineData(0, GenerationCause.ToolFailed)]
    [InlineData(1, GenerationCause.NetworkFailure)]
    [InlineData(2, GenerationCause.ProviderFailure)]
    [InlineData(3, GenerationCause.RequestTimeout)]
    public async Task 自定义工具失败桥接已知分类且不泄露原始异常(int type, GenerationCause cause)
    {
        Exception failure = type switch
        {
            1 => new HttpRequestException("api_key=secret-value"),
            2 => new HttpRequestException("api_key=secret-value", null, HttpStatusCode.ServiceUnavailable),
            3 => new TimeoutException("api_key=secret-value"),
            _ => new InvalidOperationException("api_key=secret-value")
        };
        FailureTool source = new(failure);
        AgentDomains domains = new([], NullLogger<AgentDomains>.Instance);
        RecordingDirectives directives = new();
        DomainSink sink = new();
        AgentTools tools = new(domains, [source], directives, new RecordingBrief(), NullLogger<AgentTools>.Instance);
        AIFunction function = Assert.IsAssignableFrom<AIFunction>(tools.Main("Work-0001",
            new RecordingDomainHost((_, _, _, _) => ValueTask.FromResult<AgentDomainRun?>(null)), sink)
            .Single(tool => tool.Name == source.Name));
        string result = Assert.IsType<string>(await function.InvokeAsync(new AIFunctionArguments(), TestContext.Current.CancellationToken));
        GenerationDiagnostic diagnostic = Assert.Single(sink.Diagnostics());
        Assert.Equal(cause, diagnostic.Cause);
        Assert.Equal(source.Name, diagnostic.Tool);
        Assert.Equal(type == 2 ? 503 : 0, diagnostic.Count);
        Assert.Equal(directives.Feedback(diagnostic), result);
        Assert.DoesNotContain("secret-value", result, StringComparison.Ordinal);
    }

    [Fact]
    public void 诊断按首次发生顺序保留且新轮清空()
    {
        DomainSink sink = new();
        GenerationDiagnostic first = new(GenerationCause.Prerequisite) { Tool = "甲" };
        GenerationDiagnostic second = new(GenerationCause.ValidationFailed) { Tool = "乙" };
        Assert.True(sink.Diagnose(first));
        Assert.True(sink.Diagnose(second));
        Assert.False(sink.Diagnose(first));
        Assert.Equal([first, second], sink.Diagnostics());
        Assert.Equal([first, second], sink.Notices);
        Assert.Empty(sink.Diagnostics());
        sink.Begin();
        Assert.Empty(sink.Notices);
    }

    private static AIFunctionArguments Args(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        AIFunctionArguments arguments = new();

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            arguments[property.Name] = property.Value.Clone();
        }

        return arguments;
    }

    private sealed class FailureTool(Exception failure) : IAgentTool
    {
        public string Name => "FailureTool";

        public string Description => "失败替身";

        public JsonElement JsonSchema => JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["type"] = "object" });

        public bool IsReadOnly => true;

        public ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token) => ValueTask.FromException<object?>(failure);
    }
}
