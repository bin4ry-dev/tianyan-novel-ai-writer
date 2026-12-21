using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class OnnxEmbeddingsPerformanceTests(ITestOutputHelper output)
{
    private const int ChapterChars = 3300;

    private const int EntryChars = 1100;

    private const int EntryCount = 8;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportMemoryAndTimingForTheChapterAndEntryShapes()
    {
        string target = OnnxProbe.Required(OnnxProbe.OutputVariable);
        int repeat = OnnxProbe.Repeat();

        string chapter = OnnxProbe.Prose(ChapterChars, 7);
        string[] chunks = [.. WorkVectors.Split("probe-chapter", chapter).Select(chunk => chunk.Text)];
        string head = chapter.Length <= WorkLedgerThresholds.ChunkChars ? chapter : chapter[..WorkLedgerThresholds.ChunkChars];
        string[] entries = [.. Enumerable.Range(0, EntryCount).Select(index => OnnxProbe.Plain(EntryChars, 100 + index))];
        string query = OnnxProbe.Plain(30, 300);

        Stopwatch clock = Stopwatch.StartNew();
        JsonArray readings = new();

        using OnnxEmbeddings embeddings = OnnxProbe.Build();

        Assert.True(embeddings.Stamp.IsKnown);

        readings.Add(OnnxProbe.Read("构造后", clock));

        double load = await Timed(embeddings, [query], WorkEmbeddingKind.Query);

        readings.Add(OnnxProbe.Read("加载并编码一条查询后", clock));

        List<double> passages = [];
        List<double> longs = [];
        List<double> queries = [];

        for (int round = 0; round <= repeat; round++)
        {
            passages.Add(await Timed(embeddings, chunks, WorkEmbeddingKind.Passage)
                + await Timed(embeddings, [head], WorkEmbeddingKind.Passage));

            if (round == 0)
            {
                readings.Add(OnnxProbe.Read("正文形状后", clock));
            }
        }

        for (int round = 0; round <= repeat; round++)
        {
            longs.Add(await Timed(embeddings, entries, WorkEmbeddingKind.Passage));

            if (round == 0)
            {
                readings.Add(OnnxProbe.Read("长条目形状后", clock));
            }
        }

        List<double> doubles = [];

        for (int round = 0; round <= repeat; round++)
        {
            doubles.Add(await Timed(embeddings, [.. entries, .. entries], WorkEmbeddingKind.Passage));

            if (round == 0)
            {
                readings.Add(OnnxProbe.Read("两批长条目后", clock));
            }
        }

        for (int round = 0; round <= repeat; round++)
        {
            queries.Add(await Timed(embeddings, [query], WorkEmbeddingKind.Query));
        }

        readings.Add(OnnxProbe.Read("全部形状跑完", clock));

        await Task.Delay(TimeSpan.FromSeconds(5), Token);

        readings.Add(OnnxProbe.Read("空闲 5 秒后", clock));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        readings.Add(OnnxProbe.Read("诊断用强制回收后", clock));

        JsonObject report = new()
        {
            ["指纹"] = OnnxProbe.Fingerprint(),
            ["输入"] = new JsonObject
            {
                ["正文块数"] = chunks.Length,
                ["正文块字数"] = Numbers(chunks.Select(chunk => (double)chunk.Length)),
                ["章首字数"] = head.Length,
                ["长条目条数"] = entries.Length,
                ["长条目字数"] = EntryChars,
                ["查询字数"] = query.Length,
                ["重复"] = repeat
            },
            ["读数"] = readings,
            ["耗时"] = new JsonObject
            {
                ["首次加载并编码查询"] = Math.Round(load, 1),
                ["正文形状首轮"] = Math.Round(passages[0], 1),
                ["正文形状"] = Numbers(passages.Skip(1)),
                ["长条目形状首轮"] = Math.Round(longs[0], 1),
                ["长条目形状"] = Numbers(longs.Skip(1)),
                ["两批长条目形状"] = Numbers(doubles.Skip(1)),
                ["单条查询"] = Numbers(queries.Skip(1))
            }
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        File.WriteAllText(target, report.ToJsonString(Pretty));

        foreach (JsonNode? reading in readings)
        {
            output.WriteLine(OnnxProbe.Line(reading!.AsObject()));
        }

        output.WriteLine($"正文形状中位 {Median(passages.Skip(1)):F1} 毫秒，长条目形状中位 {Median(longs.Skip(1)):F1} 毫秒，两批长条目中位 {Median(doubles.Skip(1)):F1} 毫秒，单条查询中位 {Median(queries.Skip(1)):F1} 毫秒");
    }

    internal static JsonSerializerOptions Pretty { get; } = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static async Task<double> Timed(OnnxEmbeddings embeddings, string[] texts, WorkEmbeddingKind kind)
    {
        long started = Stopwatch.GetTimestamp();

        IReadOnlyList<float[]> vectors = await embeddings.EncodeAsync(texts, kind, Token);

        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        Assert.Equal(texts.Length, vectors.Count);

        return elapsed;
    }

    internal static JsonArray Numbers(IEnumerable<double> values)
    {
        JsonArray array = new();

        foreach (double value in values)
        {
            array.Add(Math.Round(value, 1));
        }

        return array;
    }

    internal static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];

        if (sorted.Length == 0)
        {
            return 0d;
        }

        return sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2d;
    }
}
