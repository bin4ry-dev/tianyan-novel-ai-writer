using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public static class AgentStream
{
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(33);

    public static async IAsyncEnumerable<GenerationUpdate> Pumped(
        Func<CancellationToken, IAsyncEnumerable<GenerationUpdate>> source,
        [EnumeratorCancellation] CancellationToken token,
        ILogger? logger = null)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        AgentCleanup cleanup = new(logger);

        IAsyncEnumerator<GenerationUpdate> steps = source(stop.Token).GetAsyncEnumerator(stop.Token);
        Task<bool>? pending = null;
        GenerationUpdate? held = null;
        StringBuilder? merged = null;
        long last = 0;

        try
        {
            while (true)
            {
                try
                {
                    pending ??= Pulled(steps);
                }
                catch (Exception failure)
                {
                    cleanup.Failed(failure);
                    throw;
                }

                if (held is not null)
                {
                    TimeSpan left = Window - Stopwatch.GetElapsedTime(last);

                    if (left > TimeSpan.Zero && !pending.IsCompleted)
                    {
                        await Task.WhenAny(pending, Task.Delay(left, CancellationToken.None)).ConfigureAwait(false);
                    }

                    if (!pending.IsCompletedSuccessfully || Stopwatch.GetElapsedTime(last) >= Window)
                    {
                        yield return Released(held, merged);

                        held = null;
                        merged = null;
                        last = Stopwatch.GetTimestamp();

                        continue;
                    }
                }

                Task<bool> pulled = pending;

                pending = null;

                GenerationUpdate update;

                try
                {
                    if (!await pulled.ConfigureAwait(false))
                    {
                        break;
                    }

                    update = steps.Current;
                }
                catch (Exception failure)
                {
                    cleanup.Failed(failure);
                    throw;
                }

                if (held is not null && Joins(held, update))
                {
                    merged ??= new StringBuilder(Delta(held));
                    merged.Append(Delta(update));

                    continue;
                }

                if (held is not null)
                {
                    yield return Released(held, merged);

                    held = null;
                    merged = null;
                    last = Stopwatch.GetTimestamp();
                }

                if (Mergeable(update) && Stopwatch.GetElapsedTime(last) < Window)
                {
                    held = update;

                    continue;
                }

                yield return update;

                last = Stopwatch.GetTimestamp();
            }

            if (held is not null)
            {
                yield return Released(held, merged);
            }
        }
        finally
        {
            if (pending is not null)
            {
                await cleanup.AttemptAsync(() => new ValueTask(stop.CancelAsync())).ConfigureAwait(false);
                await cleanup.WaitAsync(pending, stop.Token).ConfigureAwait(false);
            }

            await cleanup.AttemptAsync(() => Disposed(steps)).ConfigureAwait(false);
            cleanup.Finish();
        }
    }

    public static bool Mergeable(GenerationUpdate update)
    {
        return update switch
        {
            GenerationUpdate.Text { MessageId.Length: > 0, Delta.Length: > 0 } => true,
            GenerationUpdate.Reasoning { MessageId.Length: > 0, Delta.Length: > 0 } => true,
            GenerationUpdate.Working { Delta.Length: > 0 } => true,
            _ => false
        };
    }

    private static Task<bool> Pulled(IAsyncEnumerator<GenerationUpdate> steps)
    {
        if (Detached())
        {
            return steps.MoveNextAsync().AsTask();
        }

        return Task.Run(() => steps.MoveNextAsync().AsTask());
    }

    private static ValueTask Disposed(IAsyncEnumerator<GenerationUpdate> steps)
    {
        if (Detached())
        {
            return steps.DisposeAsync();
        }

        return new ValueTask(Task.Run(() => steps.DisposeAsync().AsTask()));
    }

    private static bool Detached()
    {
        return SynchronizationContext.Current is null && TaskScheduler.Current == TaskScheduler.Default;
    }

    private static bool Joins(GenerationUpdate held, GenerationUpdate next)
    {
        if (!Mergeable(next))
        {
            return false;
        }

        return (held, next) switch
        {
            (GenerationUpdate.Text before, GenerationUpdate.Text after) =>
                string.Equals(before.MessageId, after.MessageId, StringComparison.Ordinal),
            (GenerationUpdate.Reasoning before, GenerationUpdate.Reasoning after) =>
                string.Equals(before.MessageId, after.MessageId, StringComparison.Ordinal),
            (GenerationUpdate.Working before, GenerationUpdate.Working after) =>
                string.Equals(before.DomainKey, after.DomainKey, StringComparison.Ordinal)
                && string.Equals(before.CallId, after.CallId, StringComparison.Ordinal),
            _ => false
        };
    }

    private static string Delta(GenerationUpdate update)
    {
        return update switch
        {
            GenerationUpdate.Text text => text.Delta,
            GenerationUpdate.Reasoning thinking => thinking.Delta,
            GenerationUpdate.Working working => working.Delta,
            _ => string.Empty
        };
    }

    private static GenerationUpdate Released(GenerationUpdate held, StringBuilder? merged)
    {
        if (merged is null)
        {
            return held;
        }

        string delta = merged.ToString();

        return held switch
        {
            GenerationUpdate.Text text => text with { Delta = delta },
            GenerationUpdate.Reasoning thinking => thinking with { Delta = delta },
            GenerationUpdate.Working working => working with { Delta = delta },
            _ => held
        };
    }
}
