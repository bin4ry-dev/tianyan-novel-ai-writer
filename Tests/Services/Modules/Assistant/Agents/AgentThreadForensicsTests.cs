using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class AgentThreadForensicsTests(ITestOutputHelper output)
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact(Explicit = true)]
    public async Task ReportWhichLayersRunOnTheUiThreadWhenTheChatPathIsDrivenFromIt()
    {
        Recorder recorder = new();
        SampleDomain domain = new() { Observed = step => recorder.Record("域：" + step) };

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();
        fixture.Scripted.Networked = true;
        fixture.Clients.Wrap = inner => new Probe(inner, recorder);
        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?> { [SampleDomain.QueryField] = "写一个反派法师" })
            .Turn()
            .Says("{\"generated\":\"样例正文\"}")
            .Turn()
            .Says("写好了");

        await Drive(fixture, recorder, new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message("写一个反派法师"))
        {
            OperationId = GenerationOperation.Create()
        });

        Report("主对话直投子 agent", recorder);
    }

    [Fact(Explicit = true)]
    public async Task ReportWhichLayersRunOnTheUiThreadWhenThePlanBatchIsDrivenFromIt()
    {
        Recorder recorder = new();
        SampleDomain domain = new() { Observed = step => recorder.Record("域：" + step) };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Networked = true;
        fixture.Clients.Wrap = inner => new Probe(inner, recorder);
        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("{\"generated\":\"丙\"}")
            .Turn()
            .Says("{\"generated\":\"丁\"}");

        await Drive(fixture, recorder, new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002"]
        });

        Report("计划模式按章直投", recorder);
    }

    private static async Task Drive(AgentsFixture fixture, Recorder recorder, GenerationRequest request)
    {
        await UIThread.RunAsync(async () =>
        {
            recorder.Ui = Environment.CurrentManagedThreadId;
            recorder.Record("消费方：开始枚举");

            await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, TestContext.Current.CancellationToken))
            {
                recorder.Record("消费方：拿到 " + update.GetType().Name);
            }

            recorder.Record("消费方：枚举结束");
        });
    }

    private void Report(string scenario, Recorder recorder)
    {
        Assert.Contains(recorder.Entries, entry => entry.Label.StartsWith("客户端", StringComparison.Ordinal));

        output.WriteLine($"{scenario}：界面线程 {recorder.Ui}");

        foreach (IGrouping<string, Entry> group in recorder.Entries.GroupBy(entry => entry.Label))
        {
            int onUi = group.Count(entry => entry.OnUi);
            string contexts = string.Join("、", group.Select(entry => entry.Context).Distinct());

            output.WriteLine($"  {group.Key}：{group.Count()} 次，其中在界面线程 {onUi} 次；同步上下文 {contexts}");
        }
    }

    private sealed record Entry(string Label, bool OnUi, string Context);

    private sealed class Recorder
    {
        public int Ui { get; set; } = -1;

        public ConcurrentQueue<Entry> Entries { get; } = new();

        public void Record(string label)
        {
            Entries.Enqueue(new Entry(
                label,
                Environment.CurrentManagedThreadId == Ui,
                SynchronizationContext.Current?.GetType().Name ?? "无"));
        }
    }

    private sealed class Probe(IChatClient inner, Recorder recorder) : DelegatingChatClient(inner)
    {
        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            recorder.Record("客户端：发起流式请求");

            await foreach (ChatResponseUpdate update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                recorder.Record("客户端：收到一块");

                yield return update;
            }

            recorder.Record("客户端：流读完");
        }
    }
}
