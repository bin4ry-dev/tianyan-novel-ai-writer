using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class AgentStreamCleanupTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AFaultedPendingReadStillDisposesTheEnumerator()
    {
        Controlled source = new() { ReadFailure = new IOException("在途读取失败") };
        await Assert.ThrowsAsync<IOException>(() => StopAfterTwo(source));
        Assert.Equal(1, source.Disposals);
        Assert.True(source.Pending.Task.IsCompleted);
    }

    [Fact]
    public async Task AThrowingCancellationCallbackStillWaitsForTheReadBeforeDisposing()
    {
        Controlled source = new() { CallbackFailure = true, HoldCompletion = true };
        Task consuming = StopAfterTwo(source);
        await source.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

        try
        {
            Assert.False(consuming.IsCompleted);
            Assert.Equal(0, source.Disposals);
        }
        finally
        {
            source.Pending.TrySetCanceled(Token);
        }

        await Assert.ThrowsAsync<AggregateException>(() => consuming);
        Assert.Equal(1, source.Disposals);
        Assert.False(source.DisposedWhileReading);
    }

    [Fact]
    public async Task APrimaryReadFailureIsNotReplacedByADisposalFailure()
    {
        InvalidOperationException original = new("生成读取失败");
        Controlled source = new() { ImmediateFailure = original, DisposeFailure = new IOException("释放失败") };
        Exception failure = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var update in AgentStream.Pumped(_ => source, Token))
            {
                Assert.Fail("不应交出更新");
            }
        });
        Assert.Same(original, failure);
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task CancellationAndDisposalFailuresAreBothObservedAfterTheReadFinishes()
    {
        Controlled source = new() { CallbackFailure = true, DisposeFailure = new IOException("释放失败") };
        AggregateException failure = await Assert.ThrowsAsync<AggregateException>(() => StopAfterTwo(source));
        Assert.Contains(failure.Flatten().InnerExceptions, error => error is IOException);
        Assert.Contains(failure.Flatten().InnerExceptions, error => error is InvalidOperationException);
        Assert.Equal(1, source.Disposals);
        Assert.False(source.DisposedWhileReading);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task AllCleanupFailureCombinationsDrainAndDispose(bool callback, bool read, bool disposal)
    {
        Controlled source = new()
        {
            CallbackFailure = callback,
            ReadFailure = read ? new IOException("读取失败") : null,
            DisposeFailure = disposal ? new IOException("释放失败") : null
        };
        Exception? failure = await Record.ExceptionAsync(() => StopAfterTwo(source));

        if (callback || read || disposal)
        {
            Assert.NotNull(failure);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(1, source.Disposals);
        Assert.True(source.Pending.Task.IsCompleted);
        Assert.False(source.DisposedWhileReading);

        if (failure is not null)
        {
            int count = failure is AggregateException aggregate ? aggregate.Flatten().InnerExceptions.Count : 1;
            Assert.Equal((callback ? 1 : 0) + (read ? 1 : 0) + (disposal ? 1 : 0), count);
        }
    }

    [Fact]
    public async Task PrimaryCancellationKeepsItsTypeAndLogsSecondaryCleanupFailure()
    {
        OperationCanceledException original = new(Token);
        Controlled source = new() { ImmediateFailure = original, DisposeFailure = new IOException("释放失败") };
        global::TY.Tests.Framework.Common.RecordingLogger<AgentStreamCleanupTests> log = new();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in AgentStream.Pumped(_ => source, Token, log))
            {
                Assert.Fail("不应交出更新");
            }
        });
        Assert.Same(original, failure);
        Assert.Contains(log.Messages, message => message.Contains("附加异常", StringComparison.Ordinal));
        Assert.IsType<AggregateException>(failure.Data["TY.Agents.Cleanup"]);
        Assert.Equal(1, source.Disposals);
    }

    private static async Task StopAfterTwo(Controlled source)
    {
        int received = 0;

        await foreach (var update in AgentStream.Pumped(stop => source.Start(stop), Token))
        {
            if (++received == 2)
            {
                break;
            }
        }
    }

    private sealed class Controlled : IAsyncEnumerable<GenerationUpdate>, IAsyncEnumerator<GenerationUpdate>
    {
        private CancellationTokenRegistration _registration;
        private int _step;

        public Exception? ImmediateFailure { get; init; }

        public Exception? ReadFailure { get; init; }

        public Exception? DisposeFailure { get; init; }

        public bool CallbackFailure { get; init; }

        public bool HoldCompletion { get; init; }

        public int Disposals { get; private set; }

        public bool DisposedWhileReading { get; private set; }

        public TaskCompletionSource<bool> Pending { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public GenerationUpdate Current { get; private set; } = new GenerationUpdate.Text("");

        public IAsyncEnumerable<GenerationUpdate> Start(CancellationToken token)
        {
            _registration = token.Register(() =>
            {
                Cancelled.TrySetResult();

                if (!HoldCompletion)
                {
                    if (ReadFailure is { } failure)
                    {
                        Pending.TrySetException(failure);
                    }
                    else
                    {
                        Pending.TrySetCanceled(token);
                    }
                }

                if (CallbackFailure)
                {
                    throw new InvalidOperationException("取消回调失败");
                }
            });

            return this;
        }

        public IAsyncEnumerator<GenerationUpdate> GetAsyncEnumerator(CancellationToken token = default) => this;

        public ValueTask<bool> MoveNextAsync()
        {
            if (ImmediateFailure is { } failure)
            {
                return ValueTask.FromException<bool>(failure);
            }

            if (++_step <= 2)
            {
                Current = new GenerationUpdate.Text(_step == 1 ? "甲" : "乙") { MessageId = "message" };

                return ValueTask.FromResult(true);
            }

            return new(Pending.Task);
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            DisposedWhileReading = _step > 2 && !Pending.Task.IsCompleted;
            _registration.Dispose();

            return DisposeFailure is { } failure ? ValueTask.FromException(failure) : ValueTask.CompletedTask;
        }
    }
}
