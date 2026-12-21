using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class AgentCacheProbeTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportColdHistoryPipelineAllocationAndBoundedHandles()
    {
        ProbeReport report = new("历史读取与句柄保留");
        using AgentsFixture fixture = new();

        for (int index = 0; index < 32; index++)
        {
            fixture.Scripted.Says(new string('文', 8000)).Turn();
            await Run(fixture, index);
        }

        report.Count("B2 三十二轮后常驻句柄", fixture.Group.CachedHandles);
        GenerationHistory? first = null;

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            foreach (bool original in round % 2 == 0 ? new[] { true, false } : new[] { false, true })
            {
                fixture.Group.Forget();
                int clients = fixture.Clients.Handouts;
                string name = original ? "B2 改前构建完整句柄" : "B2 现在独立读取历史";

                first = await report.MeasureAsync(name, async () =>
                {
                    GenerationHistory? leading = null;

                    for (int index = 0; index < 32; index++)
                    {
                        if (original)
                        {
                            await fixture.Group.MainAsync(Request(index) with
                            {
                                Turn = new GenerationTurn.Resume(),
                                ModeKey = GenerationModes.Keep
                            }, Token);
                        }

                        GenerationHistory history = await fixture.Runner.HistoryAsync("Work-0001", "Conversation-" + index, null, Token);
                        leading ??= history;
                        Assert.Contains(history.Messages, message => message.Body == new string('文', 8000));
                    }

                    return leading!;
                });

                report.Count(name + " 新建模型客户端", fixture.Clients.Handouts - clients);
                report.Count(name + " 保留句柄", fixture.Group.CachedHandles);
                report.Output("B2 首份历史正文", string.Join("\n", first!.Messages.Select(message => message.Role + ":" + message.Body)));
            }
        }

        fixture.Group.Forget();
        fixture.Scripted.Options.Clear();
        await fixture.Group.MainAsync(Request(0), Token);
        report.Count("B2 诊断窗口内句柄数", fixture.Group.CachedHandles);
        report.Write(output);

        if (int.TryParse(Environment.GetEnvironmentVariable("TY_HEAP_WAIT_SECONDS"), out int seconds) && seconds > 0)
        {
            output.WriteLine($"堆采集窗口：进程 {Environment.ProcessId}，等待 {seconds} 秒");
            await Task.Delay(TimeSpan.FromSeconds(seconds), Token);
            GC.KeepAlive(fixture);
        }
    }

    private static GenerationRequest Request(int index)
    {
        return new GenerationRequest("Work-0001", "Conversation-" + index, new GenerationTurn.Message("问一段"))
        {
            OperationId = GenerationOperation.Create()
        };
    }

    private static async Task Run(AgentsFixture fixture, int index)
    {
        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Request(index), Token))
        {
            Assert.NotNull(update);
        }
    }
}
