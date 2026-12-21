using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class AgentHotPathProbeTests(ITestOutputHelper output)
{
    private const int Streamed = 20000;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportHeartbeatsRepairAndToolMappingOnTheHotPath()
    {
        ProbeReport report = new("agent 热路径");

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            await BeatsAsync(report);
            Repair(report);
            await MapAsync(report);
        }

        report.Write(output);
    }

    private static async Task BeatsAsync(ProbeReport report)
    {
        DomainSink sink = new();
        List<string> arrived = [];
        int matched = 0;
        long held = 0;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long before = GC.GetTotalMemory(true);

        await report.MeasureAsync($"B10 一段 {Streamed} 块的长回复穿过心跳等待", async () =>
        {
            await using AgentBeats beats = new(sink);
            await using IAsyncEnumerator<AgentResponseUpdate> updates = Stream(Streamed).GetAsyncEnumerator(Cancel);

            int next = 0;

            while (true)
            {
                AgentArrival arrival = await beats.NextAsync(updates, Cancel);

                if (arrival.Beat is { } beat)
                {
                    arrived.Add("心跳:" + beat.Delta);

                    continue;
                }

                if (arrival.Current is not { } current)
                {
                    break;
                }

                if (string.Equals(current.Text, next.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    matched++;
                }

                next++;

                if (next == Streamed / 2)
                {
                    held = GC.GetTotalMemory(true) - before;

                    sink.Beat(new DomainBeat("Sample", "call-1", "中段"));
                }
            }

            sink.Beat(new DomainBeat("Sample", "call-1", "收尾"));

            foreach (DomainBeat trailing in beats.Close())
            {
                arrived.Add("收尾:" + trailing.Delta);
            }

            return next;
        });

        report.Count("B10 中段之前留在内存里的字节", held);
        report.Output("B10 到达序列", $"块 {matched}/{Streamed}；" + string.Join("；", arrived));
    }

    private static void Repair(ProbeReport report)
    {
        foreach ((string label, bool broken, AgentRepairMode mode) in new[]
        {
            ("Keep 有残缺", true, AgentRepairMode.Keep),
            ("Seal 有残缺", true, AgentRepairMode.Seal),
            ("Keep 完整", false, AgentRepairMode.Keep)
        })
        {
            string signature = string.Empty;

            for (int sample = 0; sample < 20; sample++)
            {
                List<ChatMessage> history = History(broken);
                AgentRepairReport mended = report.Measure($"B16 修复 600 条历史（{label}）", () => AgentRepair.Mend(history, mode));

                signature = $"{mended.Orphaned}|{mended.Dangling}|{mended.Closed}\n{Signature(history)}";
            }

            report.Output($"B16 修复结果（{label}）", signature);
        }
    }

    private static async Task MapAsync(ProbeReport report)
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        AgentHandle handle = (await fixture.Group.DomainAsync(domain, "Work-0001", null, Cancel))!;

        Assembly assembly = typeof(AgentGroup).Assembly;
        Type updatesType = assembly.GetType("TY.Services.Modules.Assistant.Agents.AgentUpdates", throwOnError: true)!;
        Type tallyType = assembly.GetType("TY.Services.Modules.Assistant.Agents.UsageTally", throwOnError: true)!;

        object updates = Activator.CreateInstance(
            updatesType,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null,
            [new Dictionary<string, IAgentTool>(StringComparer.Ordinal), fixture.Domains, fixture.Directives],
            null)!;
        MethodInfo map = updatesType.GetMethod("Map", BindingFlags.Public | BindingFlags.Instance)!;
        List<AgentResponseUpdate> stream = Mapped(domain.Key);
        List<string> seen = [];

        for (int sample = 0; sample < 10; sample++)
        {
            object tally = Activator.CreateInstance(tallyType, true)!;

            seen = report.Measure($"B16 把 {stream.Count} 条更新映射成界面事件", () =>
            {
                List<string> mapped = [];

                foreach (AgentResponseUpdate update in stream)
                {
                    foreach (GenerationUpdate produced in (IEnumerable)map.Invoke(updates, [handle, "Work-0001", update, tally])!)
                    {
                        mapped.Add(produced switch
                        {
                            GenerationUpdate.Tool tool => $"工具|{tool.CallId}|{tool.Name}|{tool.Summary}|{tool.Arguments}",
                            GenerationUpdate.Approval approval => $"确认|{approval.CallId}|{approval.Name}|{approval.Arguments}",
                            _ => produced.ToString() ?? string.Empty
                        });
                    }
                }

                return mapped;
            });
        }

        report.Output("B16 映射结果", string.Join("\n", seen));
    }

    private static List<AgentResponseUpdate> Mapped(string domainKey)
    {
        List<AgentResponseUpdate> stream = [];

        for (int index = 0; index < 200; index++)
        {
            AIContent content = (index % 5) switch
            {
                0 => new FunctionCallContent($"call-{index}", domainKey, new Dictionary<string, object?>
                {
                    [SampleDomain.QueryField] = $"写第{index}条",
                    [WorkArgumentsCount] = index % 7
                }),
                1 => new FunctionCallContent($"call-{index}", GenerationTools.List, new Dictionary<string, object?>
                {
                    [AgentTools.DomainArgument] = domainKey
                }),
                2 => new ToolApprovalRequestContent($"ficc_call-{index}", new FunctionCallContent($"call-{index}", domainKey, new Dictionary<string, object?>
                {
                    [SampleDomain.QueryField] = $"确认第{index}条"
                })),
                3 => new FunctionResultContent($"call-{index - 3}", $"第{index}条的结果"),
                _ => new TextContent($"第{index}段正文")
            };

            stream.Add(new AgentResponseUpdate(ChatRole.Assistant, [content]) { MessageId = "message-" + (index / 20) });
        }

        return stream;
    }

    private const string WorkArgumentsCount = "count";

    private static async IAsyncEnumerable<AgentResponseUpdate> Stream(int count, [EnumeratorCancellation] CancellationToken token = default)
    {
        for (int index = 0; index < count; index++)
        {
            await Task.Yield();

            token.ThrowIfCancellationRequested();

            yield return new AgentResponseUpdate(ChatRole.Assistant, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static List<ChatMessage> History(bool broken)
    {
        List<ChatMessage> history = [];

        for (int turn = 0; history.Count < 600; turn++)
        {
            history.Add(new ChatMessage(ChatRole.User, $"第{turn}问"));

            if (turn % 3 == 0)
            {
                string callId = $"call-{turn}";

                history.Add(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(callId, "ListEntries", new Dictionary<string, object?> { ["domainKey"] = "Character" })]));

                if (!(broken && turn % 30 == 0))
                {
                    history.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(callId, $"第{turn}次列表")]));
                }
            }

            if (broken && turn % 41 == 0)
            {
                history.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent($"stray-{turn}", "孤立结果")]));
            }

            if (turn % 50 == 7)
            {
                FunctionCallContent gated = new($"gate-{turn}", "Character", new Dictionary<string, object?> { ["query"] = "写一个" });

                history.Add(new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent($"ficc_gate-{turn}", gated)]));

                if (!broken)
                {
                    history.Add(new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent($"ficc_gate-{turn}", true, gated)]));
                    history.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent($"gate-{turn}", "写好了")]));
                }
            }

            history.Add(new ChatMessage(ChatRole.Assistant, $"第{turn}答"));
        }

        return history;
    }

    private static string Signature(List<ChatMessage> history)
    {
        return string.Join("\n", history.Select(message =>
            message.Role.Value + ":" + string.Join(",", message.Contents.Select(Piece))));
    }

    private static string Piece(AIContent content)
    {
        return content switch
        {
            FunctionCallContent call => "调用" + call.CallId,
            FunctionResultContent result => "结果" + result.CallId + "=" + result.Result,
            ToolApprovalRequestContent request => "请求" + request.ToolCall.CallId,
            ToolApprovalResponseContent response => "答复" + response.ToolCall.CallId + response.Approved,
            TextContent text => "文本" + text.Text,
            _ => content.GetType().Name
        };
    }
}
