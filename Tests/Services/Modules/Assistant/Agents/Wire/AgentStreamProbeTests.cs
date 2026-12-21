using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class AgentStreamProbeTests(ITestOutputHelper output)
{
    private const int Chunks = 2000;

    private static readonly TimeSpan Network = TimeSpan.FromMilliseconds(0.5);

    private static readonly TimeSpan Render = TimeSpan.FromMilliseconds(0.2);

    [Fact(Explicit = true)]
    public async Task ReportWhatALongReplyCostsTheUiThreadOnTheWayThroughTheAgentPath()
    {
        ProbeReport report = new("生成管线与界面线程");

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            await RunAsync(report);
        }

        report.Write(output);
    }

    private static async Task RunAsync(ProbeReport report)
    {
        Pacing pacing = new();

        using AgentsFixture fixture = new();

        fixture.Clients.Wrap = inner => new Paced(inner, pacing);

        for (int index = 0; index < Chunks; index++)
        {
            fixture.Scripted.Says("字" + (index % 10).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        GenerationRequest request = new("Work-0001", "Conversation-0001", new GenerationTurn.Message("写一段长的"))
        {
            OperationId = GenerationOperation.Create()
        };

        StringBuilder spoken = new();
        List<string> kinds = [];
        int received = 0;
        double busy = 0;
        int operations = 0;

        await UIThread.RunAsync(async () =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            Dictionary<DispatcherOperation, long> started = [];

            void OnStarted(object? sender, DispatcherHookEventArgs args)
            {
                started[args.Operation] = Stopwatch.GetTimestamp();
            }

            void OnCompleted(object? sender, DispatcherHookEventArgs args)
            {
                if (started.Remove(args.Operation, out long at))
                {
                    busy += Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                    operations++;
                }
            }

            pacing.Ui = Environment.CurrentManagedThreadId;
            dispatcher.Hooks.OperationStarted += OnStarted;
            dispatcher.Hooks.OperationCompleted += OnCompleted;

            try
            {
                await report.MeasureAsync($"B1 一段 {Chunks} 块的长回复从发出到收完", async () =>
                {
                    await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, TestContext.Current.CancellationToken))
                    {
                        received++;

                        Spin(Render);

                        string kind = update.GetType().Name;

                        if (kinds.Count == 0 || kinds[^1] != kind)
                        {
                            kinds.Add(kind);
                        }

                        if (update is GenerationUpdate.Text text)
                        {
                            spoken.Append(text.Delta);
                        }
                    }

                    return received;
                });
            }
            finally
            {
                dispatcher.Hooks.OperationStarted -= OnStarted;
                dispatcher.Hooks.OperationCompleted -= OnCompleted;
            }
        });

        report.Count("B1 消费方收到的更新条数", received);
        report.Count("B1 模型这一层的块落在界面线程上的次数", pacing.OnUi);
        report.Count("B1 界面线程排队执行的操作数", operations);
        report.Count("B1 界面线程忙的毫秒数", busy);
        report.Output("B1 收到的正文", spoken.ToString());
        report.Output("B1 更新种类的先后", string.Join("→", kinds));
    }

    private static void Spin(TimeSpan span)
    {
        long until = Stopwatch.GetTimestamp() + (long)(span.TotalSeconds * Stopwatch.Frequency);

        while (Stopwatch.GetTimestamp() < until)
        {
            Thread.SpinWait(20);
        }
    }

    private sealed class Pacing
    {
        private int _onUi;

        public int Ui { get; set; } = -1;

        public int OnUi => Volatile.Read(ref _onUi);

        public void Seen()
        {
            if (Environment.CurrentManagedThreadId == Ui)
            {
                Interlocked.Increment(ref _onUi);
            }
        }
    }

    private sealed class Paced(IChatClient inner, Pacing pacing) : DelegatingChatClient(inner)
    {
        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            pacing.Seen();

            await foreach (ChatResponseUpdate update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                await Task.Run(() => Spin(Network), cancellationToken).ConfigureAwait(false);

                update.MessageId ??= "reply-1";

                yield return update;

                pacing.Seen();
            }
        }
    }
}
