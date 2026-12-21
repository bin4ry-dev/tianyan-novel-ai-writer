using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using global::TY.Tests.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class OnnxEmbeddingsScenarioTests(ITestOutputHelper output)
{
    private const int Characters = 8;

    private const int Written = 10;

    private const int Indexed = 20;

    private const int RecallQueries = 6;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportRefillDedupeAndChapterBookingOnRealStorage()
    {
        string target = OnnxProbe.Required(OnnxProbe.OutputVariable);
        OnnxCorpus corpus = OnnxCorpus.Load(OnnxProbe.Required(OnnxProbe.CorpusVariable));
        Stopwatch clock = Stopwatch.StartNew();
        JsonArray readings = new();

        using WorksFixture fixture = new();
        using OnnxEmbeddings embeddings = OnnxProbe.Build();

        JsonStore store = new();
        WorkVectors vectors = new(fixture.Storage, embeddings, fixture.Manuscript, store);
        WorkEntityVectors entities = new(fixture.Storage, embeddings, fixture.Entries, store);
        string field = WorkFields.For(WorkDomains.CharacterKey).First(row => row.Kind == WorkFieldKind.Text).Key;

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
        List<string> chapters = [];

        for (int index = 0; index < Indexed + Written; index++)
        {
            chapters.Add((await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!.Id);
        }

        for (int index = 0; index < Indexed; index++)
        {
            Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[index], corpus.Chapters[index], Token));
        }

        readings.Add(OnnxProbe.Read("准备完", clock));

        long started = Stopwatch.GetTimestamp();
        int refilled = await vectors.RefillAsync(work.Id, null, Token);
        double refill = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        Assert.Equal(Indexed, refilled);

        readings.Add(OnnxProbe.Read("补建索引后", clock));

        List<double> nearest = [];
        List<string> declared = [];

        started = Stopwatch.GetTimestamp();

        for (int index = 0; index < Characters; index++)
        {
            string body = corpus.Entities[index];
            string title = body.Split('\n')[0];
            long asked = Stopwatch.GetTimestamp();

            _ = await entities.NearestAsync(work.Id, WorkDomains.CharacterKey, body, null, Token);

            nearest.Add(Stopwatch.GetElapsedTime(asked).TotalMilliseconds);

            string id = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, title + index)!.Id;

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.CharacterKey,
                id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [field] = JsonValues.Of(body) },
                token: Token);

            declared.Add(id);
        }

        Assert.Equal(Characters, await entities.IndexManyAsync(work.Id, WorkDomains.CharacterKey, declared, Token));

        double dedupe = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        readings.Add(OnnxProbe.Read("角色查重与入账后", clock));

        List<double> booked = [];
        List<double> recalled = [];

        for (int index = 0; index < Written; index++)
        {
            string chapterId = chapters[Indexed + index];
            string prose = corpus.Chapters[Indexed + index];

            started = Stopwatch.GetTimestamp();

            Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapterId, prose, Token));
            Assert.True(await vectors.IndexAsync(work.Id, volume.Id, chapterId, prose, Token));

            booked.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

            started = Stopwatch.GetTimestamp();

            HashSet<string> behind = new(chapters.Take(Indexed + index), StringComparer.Ordinal);

            for (int query = 0; query < RecallQueries; query++)
            {
                string text = corpus.Queries[((index * RecallQueries) + query) % corpus.Queries.Count];
                IReadOnlyList<float[]> asked = await embeddings.EncodeAsync([text], WorkEmbeddingKind.Query, Token);

                Assert.NotEmpty(vectors.Chapters(work.Id, asked[0], 3));
                Assert.NotEmpty(vectors.Chunks(work.Id, asked[0], behind, 3));
            }

            _ = await entities.SearchTextAsync(work.Id, WorkDomains.CharacterKey, prose[..200], 3, Token);

            recalled.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

            readings.Add(OnnxProbe.Read($"第 {index + 1} 章入账与召回后", clock));
        }

        await Task.Delay(TimeSpan.FromSeconds(5), Token);

        readings.Add(OnnxProbe.Read("空闲 5 秒后", clock));

        JsonObject report = new()
        {
            ["指纹"] = OnnxProbe.Fingerprint(),
            ["语料"] = corpus.Describe(),
            ["读数"] = readings,
            ["耗时"] = new JsonObject
            {
                ["补建索引 20 章"] = Math.Round(refill, 1),
                ["8 个角色查重并入账"] = Math.Round(dedupe, 1),
                ["单个角色查重"] = OnnxEmbeddingsPerformanceTests.Numbers(nearest),
                ["一章正文入账"] = OnnxEmbeddingsPerformanceTests.Numbers(booked),
                ["一章召回"] = OnnxEmbeddingsPerformanceTests.Numbers(recalled)
            }
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        File.WriteAllText(target, report.ToJsonString(OnnxEmbeddingsPerformanceTests.Pretty));

        foreach (JsonNode? reading in readings)
        {
            output.WriteLine(OnnxProbe.Line(reading!.AsObject()));
        }

        output.WriteLine($"补建索引 {refill:F0} 毫秒，查重入账 {dedupe:F0} 毫秒，一章入账中位 {OnnxEmbeddingsPerformanceTests.Median(booked):F0} 毫秒，一章召回中位 {OnnxEmbeddingsPerformanceTests.Median(recalled):F0} 毫秒");
    }
}
