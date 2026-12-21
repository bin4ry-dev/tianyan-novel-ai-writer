using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Numerics;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public class OnnxEmbeddingsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly string[] Sentences =
    [
        "胡子长得太快怎么办？",
        "胡子长得快怎么办？",
        "怎样使胡子不浓密！",
        "香港买手表哪里好",
        "在杭州手机到哪里买"
    ];

    [Fact]
    public void TheBundledModelIsWhereTheProfileSaysAndTheStampNamesIt()
    {
        using OnnxEmbeddings embeddings = Build();

        Assert.True(embeddings.Stamp.IsKnown);
        Assert.Equal(768, embeddings.Stamp.Dimension);
        Assert.Equal(768, embeddings.Stamp.Width);
        Assert.Contains("Dmeta", embeddings.Stamp.ModelKey, StringComparison.Ordinal);
        Assert.False(embeddings.Loaded);
    }

    [Fact]
    public async Task TheRealModelRanksTheParaphraseFirstAndTheStrangerLast()
    {
        using OnnxEmbeddings embeddings = Build();

        IReadOnlyList<float[]> vectors = await embeddings.EncodeAsync(
            Sentences,
            WorkEmbeddingKind.Passage,
            Token);

        Assert.Equal(Sentences.Length, vectors.Count);
        Assert.All(vectors, vector => Assert.Equal(768, vector.Length));
        Assert.All(vectors, vector => Assert.Equal(1f, MathF.Sqrt(VectorMath.Dot(vector, vector)), 3));

        float[] scores = [.. vectors.Skip(1).Select(vector => VectorMath.Dot(vectors[0], vector))];

        Assert.True(scores[0] > 0.90f, $"改写句应当极近：{scores[0]}");
        Assert.True(scores[1] is > 0.55f and < 0.85f, $"同话题句应当中等：{scores[1]}");
        Assert.True(scores[2] < 0.40f, $"无关句应当远：{scores[2]}");
        Assert.True(scores[3] < 0.40f, $"无关句应当远：{scores[3]}");
        Assert.True(scores[0] - scores[1] > 0.15f, "改写与同话题之间要拉得开");
        Assert.True(scores[1] - scores[2] > 0.25f, "同话题与无关之间要拉得开");
    }

    [Fact]
    public async Task ReleasingTheSessionFreesItAndTheNextCallLoadsItAgain()
    {
        using OnnxEmbeddings embeddings = Build();

        IReadOnlyList<float[]> first = await embeddings.EncodeAsync(
            [Sentences[0]],
            WorkEmbeddingKind.Query,
            Token);

        Assert.True(embeddings.Loaded);

        embeddings.Release();

        Assert.False(embeddings.Loaded);

        IReadOnlyList<float[]> again = await embeddings.EncodeAsync(
            [Sentences[0]],
            WorkEmbeddingKind.Query,
            Token);

        Assert.True(embeddings.Loaded);
        Assert.Equal(first[0], again[0]);
    }

    [Fact]
    public async Task SittingIdleReleasesTheSessionWhileWorkInFlightKeepsIt()
    {
        FixedClock clock = new();

        using OnnxEmbeddings embeddings = Build(clock);

        await embeddings.EncodeAsync([Sentences[0]], WorkEmbeddingKind.Query, Token);

        Assert.True(embeddings.Loaded);

        embeddings.Sweep();

        Assert.True(embeddings.Loaded);

        clock.Advance(TimeSpan.FromMinutes(9));
        embeddings.Sweep();

        Assert.True(embeddings.Loaded);

        clock.Advance(TimeSpan.FromMinutes(2));
        embeddings.Sweep();

        Assert.False(embeddings.Loaded);
    }

    [Fact]
    public void AMissingModelClosesTheRouteInsteadOfThrowing()
    {
        using OnnxEmbeddings absent = new(
            Path.Combine(Path.GetTempPath(), "天衍没有模型-" + Guid.NewGuid().ToString("N")),
            new FixedClock(),
            new RecordingLogger<OnnxEmbeddings>());

        Assert.False(absent.Stamp.IsKnown);
        Assert.Equal(WorkEmbeddingStamp.None, absent.Stamp);
    }

    [Fact]
    public void DisposingTwiceStaysQuietBecauseTheContainerMayHoldItUnderTwoNames()
    {
        OnnxEmbeddings embeddings = Build();

        embeddings.Dispose();

        Assert.Null(Record.Exception(embeddings.Dispose));
    }

    [Fact]
    public async Task ReleasingWhileABatchRunsWaitsForItInsteadOfPullingTheSessionAway()
    {
        using OnnxEmbeddings embeddings = Build();

        Task<IReadOnlyList<float[]>> running = embeddings.EncodeAsync(Long(8), WorkEmbeddingKind.Passage, Token).AsTask();

        await UntilLoaded(embeddings);

        embeddings.Release();

        IReadOnlyList<float[]> vectors = await running;

        Assert.Equal(8, vectors.Count);
        Assert.All(vectors, vector => Assert.Equal(1f, MathF.Sqrt(VectorMath.Dot(vector, vector)), 3));
    }

    [Fact]
    public async Task ACallStillWaitingForTheModelCanBeCancelledWithoutDisturbingTheOneRunning()
    {
        using OnnxEmbeddings embeddings = Build();

        Task<IReadOnlyList<float[]>> running = embeddings.EncodeAsync(Long(8), WorkEmbeddingKind.Passage, Token).AsTask();

        await UntilLoaded(embeddings);

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<IReadOnlyList<float[]>> waiting = embeddings.EncodeAsync([Sentences[0]], WorkEmbeddingKind.Query, stop.Token).AsTask();

        stop.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        Assert.Equal(8, (await running).Count);
    }

    [Fact]
    public async Task SweepingDuringABatchLeavesTheSessionAloneAndTheIdleClockRestartsAfterIt()
    {
        FixedClock clock = new();

        using OnnxEmbeddings embeddings = Build(clock);

        Task<IReadOnlyList<float[]>> running = embeddings.EncodeAsync(Long(8), WorkEmbeddingKind.Passage, Token).AsTask();

        await UntilLoaded(embeddings);

        clock.Advance(TimeSpan.FromMinutes(11));
        embeddings.Sweep();

        Assert.True(embeddings.Loaded);
        Assert.Equal(8, (await running).Count);

        embeddings.Sweep();

        Assert.True(embeddings.Loaded);

        clock.Advance(TimeSpan.FromMinutes(11));
        embeddings.Sweep();

        Assert.False(embeddings.Loaded);
    }

    [Fact]
    public async Task DisposingWhileABatchRunsLetsItFinishAndRefusesLaterCalls()
    {
        OnnxEmbeddings embeddings = Build();

        Task<IReadOnlyList<float[]>> running = embeddings.EncodeAsync(Long(4), WorkEmbeddingKind.Passage, Token).AsTask();

        await UntilLoaded(embeddings);

        embeddings.Dispose();

        Assert.Equal(4, (await running).Count);

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => embeddings.EncodeAsync([Sentences[0]], WorkEmbeddingKind.Query, Token).AsTask());
    }

    [Fact]
    public async Task CancellingInTheMiddleOfABatchStopsItWithoutHandingBackPartOfTheVectors()
    {
        using OnnxEmbeddings embeddings = Build();

        IReadOnlyList<float[]> before = await embeddings.EncodeAsync([Sentences[1]], WorkEmbeddingKind.Passage, Token);

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<IReadOnlyList<float[]>> running = embeddings.EncodeAsync(Long(8, 100), WorkEmbeddingKind.Passage, stop.Token).AsTask();

        stop.CancelAfter(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        IReadOnlyList<float[]> after = await embeddings.EncodeAsync([Sentences[1]], WorkEmbeddingKind.Passage, Token);

        Assert.Equal(before[0], after[0]);
    }

    [Fact]
    public async Task AnAlreadyCancelledCallNeverReachesTheModel()
    {
        using OnnxEmbeddings embeddings = Build();
        using CancellationTokenSource stop = new();

        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => embeddings.EncodeAsync([Sentences[0]], WorkEmbeddingKind.Query, stop.Token).AsTask());

        Assert.False(embeddings.Loaded);
    }

    private static string[] Long(int count, int repeat = 50)
    {
        return
        [
            .. Enumerable.Range(0, count)
                .Select(index => string.Concat(Enumerable.Repeat(Sentences[index % Sentences.Length], repeat)))
        ];
    }

    private static async Task UntilLoaded(OnnxEmbeddings embeddings)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);

        while (!embeddings.Loaded)
        {
            Assert.True(DateTime.UtcNow < deadline, "等了 30 秒模型还没加载");

            await Task.Delay(5, Token);
        }
    }

    private static OnnxEmbeddings Build(FixedClock? clock = null)
    {
        return new OnnxEmbeddings(
            Path.Combine(
                AppContext.BaseDirectory,
                "Services",
                "Modules",
                "Works",
                "Resources",
                OnnxEmbeddings.FolderName),
            clock ?? new FixedClock(),
            new RecordingLogger<OnnxEmbeddings>());
    }
}
