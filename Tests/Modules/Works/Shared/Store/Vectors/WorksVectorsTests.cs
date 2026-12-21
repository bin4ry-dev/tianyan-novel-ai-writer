using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksVectorsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task AModelChangeDuringEitherEncodingDiscardsTheUncommittedChapter(int call, bool switchBack)
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        WorkEmbeddingStamp original = fixture.Embeddings.Stamp;
        fixture.Embeddings.AfterEncode = count =>
        {
            if (count != call)
            {
                return;
            }

            fixture.Embeddings.Reroute(new WorkEmbeddingStamp("另一个模型", original.Dimension));

            if (switchBack)
            {
                fixture.Embeddings.Reroute(original);
            }
        };
        Assert.False(await fixture.Vectors.IndexAsync(book.WorkId, book.VolumeId, book.FirstId, "山门前的雪", Token));
        Assert.Equal(0, fixture.Vectors.Count(book.WorkId));
        Assert.False(File.Exists(fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId)));
        Assert.False(File.Exists(fixture.Layout.ChapterVectorFile(book.WorkId)));
        fixture.Embeddings.AfterEncode = null;
        Assert.True(await fixture.Vectors.IndexAsync(book.WorkId, book.VolumeId, book.FirstId, "山门前的雪", Token));
    }

    [Fact]
    public async Task AModelChangeWhileSavingNeverRelabelsOldVectorsOrRefillsTheNewCache()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        string original = fixture.Embeddings.Stamp.Text;
        string chunks = fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId);
        fixture.Store.AfterWrite = path =>
        {
            if (path == chunks)
            {
                fixture.Embeddings.Reroute(new WorkEmbeddingStamp("另一个模型", 256));
            }
        };
        Assert.False(await fixture.Vectors.IndexAsync(book.WorkId, book.VolumeId, book.FirstId, "山门前的雪", Token));
        Assert.Equal(0, fixture.Vectors.Count(book.WorkId));

        foreach (string path in new[] { chunks, fixture.Layout.ChapterVectorFile(book.WorkId) })
        {
            using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(original, file.RootElement.GetProperty("Stamp").GetString());
        }
    }

    [Fact]
    public async Task IdenticalVectorWritesStillRepairAMissingCacheFileAndKeepBackupRecovery()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        Assert.True(Store(fixture, book, "山门前的雪停了"));
        string path = fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId);
        byte[] original = File.ReadAllBytes(path);
        File.Delete(path);
        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.Equal(original, File.ReadAllBytes(path + JsonStore.BackupSuffix));
        File.WriteAllText(path, "坏主文件");
        fixture.Vectors.Forget();
        Assert.NotEmpty(fixture.Vectors.Chunks(book.WorkId, fixture.Embeddings.Encode("山门"),
            new HashSet<string> { book.FirstId }, 3));
    }

    [Fact]
    public async Task InvalidBase64IsNotDecodedByCountingOrMissingChecksButStillFailsWhenScored()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        Assert.True(Store(fixture, book, "山门前的雪停了"));
        string path = fixture.Layout.ChapterVectorFile(book.WorkId);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["Rows"]![0]!["Data"] = "!broken!";
        File.WriteAllText(path, json.ToJsonString());
        fixture.Vectors.Forget();
        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
        Assert.Equal([book.SecondId], fixture.Vectors.Absent(book.WorkId));
        Assert.Throws<FormatException>(() => fixture.Vectors.Chapters(book.WorkId, fixture.Embeddings.Encode("雪"), 3));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(128)]
    [InlineData(256)]
    public async Task QuantizedScoringRetainsEveryFloatBitAndTheOriginalHeapTieOrder(int width)
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        Random random = new(101);
        float[] query = Enumerable.Range(0, width).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray();
        float[] vector = Enumerable.Range(0, width).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray();
        var math = global::TY.Framework.Common.Helpers.Numerics.VectorMath.Shrink(vector, width);
        var packed = global::TY.Framework.Common.Helpers.Numerics.VectorMath.Quantize(math);
        byte[] raw = packed.Quantized.Select(value => (byte)value).ToArray();
        float[] restored = global::TY.Framework.Common.Helpers.Numerics.VectorMath.Restore(
            Convert.FromBase64String(Convert.ToBase64String(raw)).Select(value => (sbyte)value).ToArray(),
            packed.Scale);
        float expected = global::TY.Framework.Common.Helpers.Numerics.VectorMath.Dot(query, restored);

        Assert.True(fixture.Vectors.Replace(book.WorkId, book.VolumeId, book.FirstId, [vector, vector], vector));
        fixture.Vectors.Forget();
        WorkVectorHit[] hits = [.. fixture.Vectors.Chunks(book.WorkId, query,
            new HashSet<string>(StringComparer.Ordinal) { book.FirstId }, 2)];
        Assert.Equal([1, 0], hits.Select(hit => hit.Position));
        Assert.All(hits, hit => Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(hit.Score)));
    }

    [Fact(Explicit = true)]
    public async Task ReportQuantizedVectorAllocationAndScores()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("章节向量转换");
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        Random random = new(123);
        float[][] vectors = Enumerable.Range(0, 120).Select(_ => Enumerable.Range(0, 256)
            .Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray()).ToArray();
        float[] query = fixture.Embeddings.Encode("查询内容");
        HashSet<string> kept = new(StringComparer.Ordinal) { book.FirstId };

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            Assert.True(report.Measure("A5 120块整章写入", () => fixture.Vectors.Replace(book.WorkId, book.VolumeId, book.FirstId, vectors, vectors[0])));
            IReadOnlyList<WorkVectorHit> hits = report.Measure("A5 120块热检索", () => fixture.Vectors.Chunks(book.WorkId, query, kept, 8));
            report.Output("逐位分数与顺序", string.Join("|", hits.Select(hit => $"{hit.Position}:{BitConverter.SingleToInt32Bits(hit.Score)}")));
            report.Output("磁盘完整格式", File.ReadAllText(fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId)));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task ReadersRacingAWriteBackNeverLoseAChapterOrSeeAHalfEditedList()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        List<string> chapters = [];

        for (int index = 0; index < 16; index++)
        {
            chapters.Add((await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!.Id);
        }

        _ = fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey);
        _ = fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey);

        WorkVectors vectors = new(fixture.Storage, fixture.Embeddings, fixture.Manuscript, new JsonStore());
        float[] query = fixture.Embeddings.Encode("山门");
        HashSet<string> every = new(chapters, StringComparer.Ordinal);

        using CancellationTokenSource stop = new();

        void Read()
        {
            while (!stop.IsCancellationRequested)
            {
                vectors.Forget();
                _ = vectors.Count(work.Id);
                _ = vectors.Chapters(work.Id, query, every.Count);
                _ = vectors.Chunks(work.Id, query, every, every.Count);
                _ = vectors.Absent(work.Id);
            }
        }

        Task[] readers = [.. Enumerable.Range(0, 3).Select(_ => Task.Run(Read))];

        foreach (string chapterId in chapters)
        {
            string prose = "山门前的雪停了，" + chapterId + "里的人还没走。";

            Assert.True(vectors.Replace(
                work.Id,
                volume.Id,
                chapterId,
                [.. WorkVectors.Split(chapterId, prose).Select(chunk => fixture.Embeddings.Encode(chunk.Text))],
                fixture.Embeddings.Encode(prose)));
        }

        stop.Cancel();

        await Task.WhenAll(readers);

        vectors.Forget();

        Assert.Equal(chapters.Count, vectors.Count(work.Id));
        Assert.Empty(vectors.Absent(work.Id));
        Assert.Equal(
            chapters.Count,
            vectors.Chunks(work.Id, query, every, every.Count * 4).Select(hit => hit.Chapter).Distinct().Count());
    }

    [Fact]
    public void TheProseIsCutOnParagraphsWithAnOverlapAndNoTailIsThrownAway()
    {
        string prose = string.Join(
            "\n",
            Enumerable.Range(0, 6).Select(index => new string((char)('一' + index), 180)));

        IReadOnlyList<WorkChunk> chunks = WorkVectors.Split("Chapter-0001", prose);

        Assert.True(chunks.Count >= 2);
        Assert.Equal([0, 1], chunks.Take(2).Select(chunk => chunk.Position));
        Assert.All(chunks, chunk => Assert.Equal("Chapter-0001", chunk.Chapter));
        Assert.All(chunks, chunk => Assert.NotEmpty(chunk.Text));

        string overlap = chunks[0].Text[^WorkLedgerThresholds.ChunkOverlap..];

        Assert.StartsWith(overlap, chunks[1].Text, StringComparison.Ordinal);

        int carried = chunks.Sum(chunk => chunk.Text.Length)
            - ((chunks.Count - 1) * WorkLedgerThresholds.ChunkOverlap);

        Assert.True(carried >= prose.Replace("\n", string.Empty, StringComparison.Ordinal).Length);
    }

    [Fact]
    public void AShortTailJoinsThePreviousChunkInsteadOfStandingAlone()
    {
        string prose = new string('甲', WorkLedgerThresholds.ChunkChars) + "\n" + new string('乙', 20);

        WorkChunk only = Assert.Single(WorkVectors.Split("Chapter-0001", prose));

        Assert.EndsWith(new string('乙', 20), only.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChapterAndTheChunkVectorsLandInTheirOwnFilesUnderTheCacheRoot()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "山门前的雪停了"));

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
        Assert.True(File.Exists(fixture.Layout.ChapterVectorFile(book.WorkId)));
        Assert.True(File.Exists(fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId)));
        Assert.StartsWith(
            fixture.Layout.CacheRoot,
            fixture.Layout.IndexDirectory(book.WorkId),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSearchPutsTheChapterThatSharesTheQueryTextOnTop()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "剑光过后山门只剩雪"));
        Assert.True(Store(fixture, book, "客栈的灯芯爆了一下", second: true));

        float[] query = fixture.Embeddings.Encode("山门的雪");

        WorkVectorHit top = fixture.Vectors.Chapters(book.WorkId, query, 2)[0];

        Assert.Equal(book.FirstId, top.Chapter);

        IReadOnlyList<WorkVectorHit> chunks = fixture.Vectors.Chunks(
            book.WorkId,
            query,
            new HashSet<string>(StringComparer.Ordinal) { book.SecondId },
            5);

        Assert.All(chunks, hit => Assert.Equal(book.SecondId, hit.Chapter));
    }

    [Fact]
    public async Task AnIndexWrittenByAnotherModelIsTreatedAsEmptyInsteadOfBeingMixedIn()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));

        WorkVectors swapped = new(
            fixture.Storage,
            new FixedEmbeddings("另一个模型"),
            fixture.Manuscript,
            fixture.Store);

        Assert.Equal(0, swapped.Count(book.WorkId));
        Assert.Equal([book.FirstId, book.SecondId], swapped.Absent(book.WorkId));
    }

    [Fact]
    public async Task ATruncatedDimensionCountsAsAnotherIndexAndTheStoredWidthFollowsTheModel()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "山门前的雪停了"));

        FixedEmbeddings cut = new()
        {
            Stamp = new WorkEmbeddingStamp(FixedEmbeddings.DefaultModel, 256) { Stored = 128 }
        };

        WorkVectors shrunk = new(fixture.Storage, cut, fixture.Manuscript, fixture.Store);

        Assert.Equal(0, shrunk.Count(book.WorkId));

        Assert.True(shrunk.Replace(
            book.WorkId,
            book.VolumeId,
            book.FirstId,
            [cut.Encode("山门前的雪停了")],
            cut.Encode("山门前的雪停了")));

        Assert.Single(shrunk.Chapters(book.WorkId, VectorSlice(cut.Encode("山门"), 128), 3));
        Assert.Empty(shrunk.Chapters(book.WorkId, cut.Encode("山门"), 3));
    }

    private static float[] VectorSlice(float[] values, int width)
    {
        return global::TY.Framework.Common.Helpers.Numerics.VectorMath.Shrink(values, width);
    }

    [Fact]
    public async Task WithoutAModelNothingIsWrittenAndNothingIsClaimedToBeMissing()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkVectors blind = new(fixture.Storage, new WorkEmbeddingsAbsent(), fixture.Manuscript, fixture.Store);

        Assert.False(blind.Replace(book.WorkId, book.VolumeId, book.FirstId, [[1f, 0f]], [1f, 0f]));
        Assert.Empty(blind.Absent(book.WorkId));
        Assert.Equal(0, blind.Count(book.WorkId));
    }

    [Fact]
    public async Task ErasingAChapterTakesItsVectorsOutOfBothFiles()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.True(Store(fixture, book, "客栈的灯芯爆了一下", second: true));

        Assert.True(fixture.Vectors.Erase(book.WorkId, book.VolumeId, book.FirstId));

        Assert.Equal([book.FirstId], fixture.Vectors.Absent(book.WorkId));
        Assert.Empty(fixture.Vectors.Chunks(
            book.WorkId,
            fixture.Embeddings.Encode("雪"),
            new HashSet<string>(StringComparer.Ordinal) { book.FirstId },
            5));

        Assert.False(fixture.Vectors.Erase(book.WorkId, book.VolumeId, book.FirstId));
    }

    [Fact]
    public async Task ErasingTheLastChapterTakesTheWholeFileInsteadOfLeavingAnEmptyOne()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "山门前的雪停了"));

        string chunks = fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId);
        string heads = fixture.Layout.ChapterVectorFile(book.WorkId);

        Assert.True(File.Exists(chunks));
        Assert.True(File.Exists(heads));

        Assert.True(fixture.Vectors.Erase(book.WorkId, book.VolumeId, book.FirstId));

        Assert.False(File.Exists(chunks));
        Assert.False(File.Exists(heads));
        Assert.Equal(0, fixture.Vectors.Count(book.WorkId));
    }

    [Fact]
    public async Task DeletingTheVolumeTakesItsChunkFileWithItEvenWithNoChaptersLeft()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.True(Store(fixture, book, "客栈的灯芯爆了一下", second: true));

        string chunks = fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId);

        Assert.True(File.Exists(chunks));

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.VolumeKey, book.VolumeId, Token);

        Assert.False(File.Exists(chunks));
        Assert.False(File.Exists(fixture.Layout.ChapterVectorFile(book.WorkId)));
    }

    [Fact]
    public async Task DeletingTheOldVolumeHandsAMovedChapterItsChunksInsteadOfDroppingThem()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string later = await VolumeAsync(fixture, book.WorkId);

        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.True(Store(fixture, book, "客栈的灯芯爆了一下", second: true));

        fixture.Storage.Mutate(book.WorkId, WorkDomains.ChapterKey, entries =>
        {
            entries.Single(row => row.Id == book.SecondId).ParentId = later;

            return true;
        });

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.VolumeKey, book.VolumeId, Token);

        Assert.True(File.Exists(fixture.Layout.ChunkVectorFile(book.WorkId, later)));
        Assert.Empty(fixture.Vectors.Absent(book.WorkId));
        Assert.NotEmpty(fixture.Vectors.Chunks(
            book.WorkId,
            fixture.Embeddings.Encode("灯芯"),
            new HashSet<string>(StringComparer.Ordinal) { book.SecondId },
            5));
    }

    [Fact]
    public async Task ChunksLeftUnderTheOldVolumeByAnEarlierMoveAreSweptWhenTheChapterIsDeleted()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string later = await VolumeAsync(fixture, book.WorkId);

        Assert.True(Store(fixture, book, "山门前的雪停了"));

        Reparent(fixture, book.WorkId, book.FirstId, later);

        Assert.True(await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.ChapterKey, book.FirstId, Token));

        Assert.False(File.Exists(fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId)));
        Assert.False(File.Exists(fixture.Layout.ChapterVectorFile(book.WorkId)));
    }

    [Fact]
    public async Task ReindexingAChapterAfterAnEarlierMoveSweepsTheStaleChunksItLeftBehind()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string later = await VolumeAsync(fixture, book.WorkId);

        Assert.True(Store(fixture, book, "山门前的雪停了"));

        Reparent(fixture, book.WorkId, book.FirstId, later);

        Assert.True(fixture.Vectors.Replace(
            book.WorkId,
            later,
            book.FirstId,
            [.. WorkVectors.Split(book.FirstId, "雪化了").Select(chunk => fixture.Embeddings.Encode(chunk.Text))],
            fixture.Embeddings.Encode("雪化了")));

        Assert.False(File.Exists(fixture.Layout.ChunkVectorFile(book.WorkId, book.VolumeId)));
        Assert.Single(fixture.Vectors.Chunks(
            book.WorkId,
            fixture.Embeddings.Encode("雪"),
            new HashSet<string>(StringComparer.Ordinal) { book.FirstId },
            5));
    }

    [Fact]
    public async Task DeletingTheOldVolumeMarksAMovedChapterForRebuildingWhenItsNewVolumeHoldsAnotherModel()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string later = await VolumeAsync(fixture, book.WorkId);

        WorkIndexEntry local = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            later,
            null,
            Token))!;

        FixedEmbeddings other = new("另一个模型");
        WorkVectors swapped = new(fixture.Storage, other, fixture.Manuscript, fixture.Store);

        Assert.True(swapped.Replace(
            book.WorkId,
            later,
            local.Id,
            [other.Encode("江上起雾")],
            other.Encode("江上起雾")));

        Assert.True(Store(fixture, book, "客栈的灯芯爆了一下", second: true));

        Reparent(fixture, book.WorkId, book.SecondId, later);

        Assert.DoesNotContain(book.SecondId, fixture.Vectors.Absent(book.WorkId));

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.VolumeKey, book.VolumeId, Token);

        Assert.Contains(book.SecondId, fixture.Vectors.Absent(book.WorkId));
    }

    private static async Task<string> VolumeAsync(WorksFixture fixture, string workId)
    {
        return (await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, null, null, Token))!.Id;
    }

    private static void Reparent(WorksFixture fixture, string workId, string chapterId, string volumeId)
    {
        fixture.Storage.Mutate(
            workId,
            WorkDomains.ChapterKey,
            entries =>
            {
                entries.First(entry => entry.Id == chapterId).ParentId = volumeId;

                return true;
            });
    }

    [Fact]
    public async Task BuildingTheIndexFillsExactlyTheChaptersThatHadNoneAndReportsProgress()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.FirstId, "山门前的雪停了，他抬头看石阶。"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.SecondId, "客栈的灯芯爆了一下，茶凉透了。"));

        Assert.Equal([book.FirstId, book.SecondId], fixture.Vectors.Absent(book.WorkId));

        List<WorkVectorProgress> beats = [];

        Assert.Equal(2, await fixture.Vectors.RefillAsync(book.WorkId, new Beats(beats.Add), Token));

        Assert.Equal(new WorkVectorProgress(0, 2), beats[0]);
        Assert.Equal(new WorkVectorProgress(2, 2), beats[^1]);
        Assert.Empty(fixture.Vectors.Absent(book.WorkId));
        Assert.Equal(2, fixture.Vectors.Count(book.WorkId));
        Assert.Equal(0, await fixture.Vectors.RefillAsync(book.WorkId, null, Token));
    }

    [Fact]
    public async Task AChapterWithoutProseIsSkippedInsteadOfIndexedEmpty()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.FirstId, "山门前的雪停了。"));

        Assert.Equal(1, await fixture.Vectors.RefillAsync(book.WorkId, null, Token));
        Assert.Equal([book.SecondId], fixture.Vectors.Absent(book.WorkId));
    }

    [Fact]
    public async Task StoppingTheBuildKeepsWhatWasAlreadyBuilt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.FirstId, "山门前的雪停了。"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.SecondId, "客栈的灯芯爆了一下。"));

        using CancellationTokenSource stopping = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Vectors.RefillAsync(
                book.WorkId,
                new Beats(beat =>
                {
                    if (beat.Done >= 1)
                    {
                        stopping.Cancel();
                    }
                }),
                stopping.Token));

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
        Assert.Equal([book.SecondId], fixture.Vectors.Absent(book.WorkId));
    }

    [Fact]
    public async Task BookingAChapterIndexesItRightThereAndDeletingItTakesTheVectorsAlong()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.FirstId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal),
            "剑光过后，山门只剩雪。",
            Token);

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
        Assert.Equal([book.SecondId], fixture.Vectors.Absent(book.WorkId));

        Assert.True(await fixture.Removals.RemoveAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.FirstId,
            Token));

        Assert.Equal(0, fixture.Vectors.Count(book.WorkId));
    }

    [Fact]
    public async Task DeletingAVolumeTakesTheVectorsOfEveryChapterUnderIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.FirstId, "山门前的雪停了。"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.SecondId, "客栈的灯芯爆了一下。"));
        Assert.Equal(2, await fixture.Vectors.RefillAsync(book.WorkId, null, Token));

        Assert.True(await fixture.Removals.RemoveAsync(
            book.WorkId,
            WorkDomains.VolumeKey,
            book.VolumeId,
            Token));

        Assert.Equal(0, fixture.Vectors.Count(book.WorkId));
    }

    [Fact]
    public async Task AChapterDeletedWhileAnotherModelWasInUseLeavesNoVectorsToComeBackLater()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkEmbeddingStamp first = fixture.Embeddings.Stamp;

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.FirstId, "山门前的雪停了。"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.SecondId, "客栈的灯芯爆了一下。"));
        Assert.Equal(2, await fixture.Vectors.RefillAsync(book.WorkId, null, Token));

        fixture.Embeddings.Reroute(WorkEmbeddingStamp.Measured("在线模型"));

        Assert.True(await fixture.Removals.RemoveAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.FirstId,
            Token));

        fixture.Embeddings.Reroute(first);

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
        Assert.Empty(fixture.Vectors.Absent(book.WorkId));
        Assert.DoesNotContain(
            book.FirstId,
            fixture.Vectors.Chapters(book.WorkId, fixture.Embeddings.Encode("雪"), 5)
                .Select(hit => hit.Chapter));
    }

    [Fact]
    public async Task TheIndexOfTheModelYouLeftIsStillThereWhenYouComeBackWithoutRebuilding()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkEmbeddingStamp first = fixture.Embeddings.Stamp;

        Assert.True(Store(fixture, book, "山门前的雪停了"));
        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));

        fixture.Embeddings.Reroute(WorkEmbeddingStamp.Measured("在线模型"));

        Assert.Equal(0, fixture.Vectors.Count(book.WorkId));

        fixture.Embeddings.Reroute(first);

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
    }

    private sealed class Beats : IProgress<WorkVectorProgress>
    {
        private readonly Action<WorkVectorProgress> _report;

        public Beats(Action<WorkVectorProgress> report)
        {
            _report = report;
        }

        public void Report(WorkVectorProgress value)
        {
            _report(value);
        }
    }

    private static bool Store(WorksFixture fixture, Book book, string prose, bool second = false)
    {
        string chapterId = second ? book.SecondId : book.FirstId;

        IReadOnlyList<WorkChunk> chunks = WorkVectors.Split(chapterId, prose);

        return fixture.Vectors.Replace(
            book.WorkId,
            book.VolumeId,
            chapterId,
            [.. chunks.Select(chunk => fixture.Embeddings.Encode(chunk.Text))],
            fixture.Embeddings.Encode(prose));
    }

    private sealed record Book(string WorkId, string VolumeId, string FirstId, string SecondId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        return new Book(work.Id, volume.Id, first.Id, second.Id);
    }
}
