using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Numerics;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class OnnxEmbeddingsEquivalenceTests(ITestOutputHelper output)
{
    private const string Magic = "TYVEC1";

    private const int EntityGroup = 12;

    private const int TopK = 5;

    private const float NearTie = 0.002f;

    private const float NearThreshold = 0.01f;

    private static readonly string[] Passes = ["prod", "single", "perturb"];

    private static readonly string[] Groups = ["chunk", "head", "entity", "edge", "query"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task DumpVectorsForTheFixedCorpus()
    {
        string target = OnnxProbe.Required(OnnxProbe.OutputVariable);
        OnnxCorpus corpus = OnnxCorpus.Load(OnnxProbe.Required(OnnxProbe.CorpusVariable));
        SortedDictionary<string, float[]> vectors = new(StringComparer.Ordinal);
        JsonObject timings = new();

        using OnnxEmbeddings embeddings = OnnxProbe.Build();

        Assert.True(embeddings.Stamp.IsKnown);

        await Encode(embeddings, ["预热"], WorkEmbeddingKind.Query);

        timings["prod 正文块"] = await Timed(async () =>
        {
            for (int chapter = 0; chapter < corpus.Chapters.Count; chapter++)
            {
                IReadOnlyList<WorkChunk> chunks = WorkVectors.Split(Id(chapter), corpus.Chapters[chapter]);
                IReadOnlyList<float[]> parts = await Encode(embeddings, [.. chunks.Select(chunk => chunk.Text)], WorkEmbeddingKind.Passage);

                Put(vectors, "prod", "chunk", chunks.Select(chunk => $"{chunk.Chapter}#{chunk.Position:D2}"), parts);
            }
        });

        timings["prod 章首"] = await Timed(async () =>
        {
            for (int chapter = 0; chapter < corpus.Chapters.Count; chapter++)
            {
                IReadOnlyList<float[]> whole = await Encode(embeddings, [Head(corpus.Chapters[chapter])], WorkEmbeddingKind.Passage);

                Put(vectors, "prod", "head", [Id(chapter)], whole);
            }
        });

        timings["prod 条目"] = await Timed(async () =>
        {
            for (int start = 0; start < corpus.Entities.Count; start += EntityGroup)
            {
                await EncodeEntities(embeddings, vectors, "prod", corpus.Entities, start, EntityGroup);
            }
        });

        IReadOnlyList<float[]> edges = await Encode(embeddings, corpus.Edges, WorkEmbeddingKind.Passage);

        Put(vectors, "prod", "edge", Enumerable.Range(0, corpus.Edges.Count).Select(Two), edges);

        timings["single 查询"] = await Timed(async () =>
        {
            for (int index = 0; index < corpus.Queries.Count; index++)
            {
                Put(vectors, "single", "query", [Two(index)], await Encode(embeddings, [corpus.Queries[index]], WorkEmbeddingKind.Query));
            }
        });

        timings["single 正文块"] = await Timed(async () =>
        {
            for (int chapter = 0; chapter < corpus.Chapters.Count; chapter++)
            {
                foreach (WorkChunk chunk in WorkVectors.Split(Id(chapter), corpus.Chapters[chapter]))
                {
                    Put(vectors, "single", "chunk", [$"{chunk.Chapter}#{chunk.Position:D2}"], await Encode(embeddings, [chunk.Text], WorkEmbeddingKind.Passage));
                }
            }
        });

        timings["single 条目"] = await Timed(async () =>
        {
            for (int index = 0; index < corpus.Entities.Count; index++)
            {
                Put(vectors, "single", "entity", [Three(index)], await Encode(embeddings, [corpus.Entities[index]], WorkEmbeddingKind.Passage));
            }
        });

        for (int index = 0; index < corpus.Edges.Count; index++)
        {
            Put(vectors, "single", "edge", [Two(index)], await Encode(embeddings, [corpus.Edges[index]], WorkEmbeddingKind.Passage));
        }

        timings["perturb 正文块"] = await Timed(async () =>
        {
            for (int chapter = 0; chapter < corpus.Chapters.Count; chapter++)
            {
                IReadOnlyList<WorkChunk> before = WorkVectors.Split(Id(chapter), corpus.Chapters[chapter]);
                IReadOnlyList<WorkChunk> after = WorkVectors.Split(Id(chapter), string.Concat(corpus.Chapters[chapter], "\n", corpus.Extras[chapter]));
                IReadOnlyList<float[]> parts = await Encode(embeddings, [.. after.Select(chunk => chunk.Text)], WorkEmbeddingKind.Passage);

                for (int position = 0; position < after.Count; position++)
                {
                    if (position < before.Count && string.Equals(before[position].Text, after[position].Text, StringComparison.Ordinal))
                    {
                        vectors[$"perturb|chunk|{Id(chapter)}#{position:D2}"] = parts[position];
                    }
                }
            }
        });

        timings["perturb 条目"] = await Timed(async () =>
        {
            await EncodeEntities(embeddings, vectors, "perturb", corpus.Entities, 0, EntityGroup / 2);

            for (int start = EntityGroup / 2; start < corpus.Entities.Count; start += EntityGroup)
            {
                await EncodeEntities(embeddings, vectors, "perturb", corpus.Entities, start, EntityGroup);
            }
        });

        List<string> reversed = [.. corpus.Edges.AsEnumerable().Reverse()];
        IReadOnlyList<float[]> flipped = await Encode(embeddings, reversed, WorkEmbeddingKind.Passage);

        Put(vectors, "perturb", "edge", Enumerable.Range(0, corpus.Edges.Count).Reverse().Select(Two), flipped);

        Write(target, vectors);

        JsonObject sidecar = new()
        {
            ["指纹"] = OnnxProbe.Fingerprint(),
            ["语料"] = corpus.Describe(),
            ["耗时毫秒"] = timings,
            ["向量条数"] = vectors.Count
        };

        File.WriteAllText(Path.ChangeExtension(target, ".json"), sidecar.ToJsonString(OnnxEmbeddingsPerformanceTests.Pretty));

        output.WriteLine($"导出 {vectors.Count} 条向量到 {target}");
        output.WriteLine(timings.ToJsonString(OnnxEmbeddingsPerformanceTests.Pretty));
    }

    [Fact(Explicit = true)]
    public void CompareTwoDumps()
    {
        string target = OnnxProbe.Required(OnnxProbe.OutputVariable);
        string basePath = OnnxProbe.Required(OnnxProbe.BaseVariable);
        string nextPath = OnnxProbe.Required(OnnxProbe.NextVariable);
        Dictionary<string, float[]> left = Load(basePath);
        Dictionary<string, float[]> right = Load(nextPath);

        Assert.Equal(left.Keys.Order(StringComparer.Ordinal), right.Keys.Order(StringComparer.Ordinal));

        JsonObject drift = new();

        foreach (string pass in Passes)
        {
            foreach (string group in Groups)
            {
                List<(float[] Left, float[] Right)> pairs = Matched(Picked(left, pass, group), Picked(right, pass, group));

                if (pairs.Count > 0)
                {
                    drift[$"{pass} {group}"] = Drift(pairs);
                }
            }
        }

        JsonObject wobble = new();

        foreach (string group in new[] { "chunk", "entity", "edge" })
        {
            wobble[$"prod↔perturb {group}"] = Drift(Matched(Picked(left, "prod", group), Picked(left, "perturb", group)));
            wobble[$"prod↔single {group}"] = Drift(Matched(Picked(left, "prod", group), Picked(left, "single", group)));
        }

        Dictionary<string, float[]> leftQueries = Picked(left, "single", "query");
        Dictionary<string, float[]> rightQueries = Picked(right, "single", "query");
        Dictionary<string, float[]> leftChunks = Stored(left, "prod", "chunk");

        JsonObject ranking = new()
        {
            ["新旧 正文块"] = Rank(leftQueries, leftChunks, rightQueries, Stored(right, "prod", "chunk")),
            ["新旧 章首"] = Rank(leftQueries, Stored(left, "prod", "head"), rightQueries, Stored(right, "prod", "head")),
            ["旧码自身 正文块 prod↔perturb"] = Rank(leftQueries, leftChunks, leftQueries, Overlaid(leftChunks, Stored(left, "perturb", "chunk")))
        };

        Dictionary<string, float[]> leftProbes = Narrowed(Picked(left, "single", "entity"));

        JsonObject dedupe = new()
        {
            ["新旧"] = Dedupe(leftProbes, Stored(left, "prod", "entity"), Narrowed(Picked(right, "single", "entity")), Stored(right, "prod", "entity")),
            ["旧码自身 prod↔perturb"] = Dedupe(leftProbes, Stored(left, "prod", "entity"), leftProbes, Stored(left, "perturb", "entity"))
        };

        JsonObject report = new()
        {
            ["旧"] = Path.GetFileName(Path.GetDirectoryName(basePath)),
            ["新"] = Path.GetFileName(Path.GetDirectoryName(nextPath)),
            ["新旧逐条"] = drift,
            ["旧码自身批组合波动"] = wobble,
            ["召回排名"] = ranking,
            ["查重判定"] = dedupe
        };

        string text = report.ToJsonString(OnnxEmbeddingsPerformanceTests.Pretty);

        File.WriteAllText(target, text);
        output.WriteLine(text);
    }

    private static JsonObject Rank(
        Dictionary<string, float[]> leftQueries,
        Dictionary<string, float[]> leftStored,
        Dictionary<string, float[]> rightQueries,
        Dictionary<string, float[]> rightStored)
    {
        int total = 0;
        int sameOrder = 0;
        int sameFirst = 0;
        int tied = 0;
        float widest = 0f;

        foreach ((string id, float[] query) in leftQueries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            List<(string Id, float Score)> before = Top(query, leftStored, TopK + 1);
            List<(string Id, float Score)> after = Top(rightQueries[id], rightStored, TopK + 1);

            total++;

            if (before.Take(TopK).Select(hit => hit.Id).SequenceEqual(after.Take(TopK).Select(hit => hit.Id)))
            {
                sameOrder++;
            }

            if (before.Count > 0 && after.Count > 0 && before[0].Id == after[0].Id)
            {
                sameFirst++;
            }

            for (int index = 1; index < before.Count; index++)
            {
                if (before[index - 1].Score - before[index].Score < NearTie)
                {
                    tied++;

                    break;
                }
            }

            foreach ((string hit, float score) in before.Take(TopK))
            {
                if (rightStored.TryGetValue(hit, out float[]? moved))
                {
                    widest = Math.Max(widest, Math.Abs(score - VectorMath.Dot(rightQueries[id], moved)));
                }
            }
        }

        return new JsonObject
        {
            ["查询数"] = total,
            ["前五次序相同"] = sameOrder,
            ["第一名相同"] = sameFirst,
            ["前六名内有近并列的查询"] = tied,
            ["前五名分数最大变化"] = Math.Round(widest, 6)
        };
    }

    private static List<(string Id, float Score)> Top(float[] query, Dictionary<string, float[]> stored, int count)
    {
        return
        [
            .. stored
                .Select(pair => (Id: pair.Key, Score: VectorMath.Dot(query, pair.Value)))
                .OrderByDescending(hit => hit.Score)
                .ThenBy(hit => hit.Id, StringComparer.Ordinal)
                .Take(count)
        ];
    }

    private static JsonObject Dedupe(
        Dictionary<string, float[]> leftProbes,
        Dictionary<string, float[]> leftStored,
        Dictionary<string, float[]> rightProbes,
        Dictionary<string, float[]> rightStored)
    {
        int total = 0;
        int agreed = 0;
        int flagged = 0;
        int near = 0;
        float widest = 0f;

        foreach ((string id, float[] probe) in leftProbes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            float before = Nearest(probe, leftStored, id);
            float after = Nearest(rightProbes[id], rightStored, id);
            bool was = before >= WorkLedgerThresholds.DuplicateSimilarity;
            bool now = after >= WorkLedgerThresholds.DuplicateSimilarity;

            total++;
            agreed += was == now ? 1 : 0;
            flagged += was ? 1 : 0;
            near += Math.Abs(before - WorkLedgerThresholds.DuplicateSimilarity) < NearThreshold ? 1 : 0;
            widest = Math.Max(widest, Math.Abs(before - after));
        }

        return new JsonObject
        {
            ["条目数"] = total,
            ["判定一致"] = agreed,
            ["旧码判为重复"] = flagged,
            ["距阈值 0.01 内"] = near,
            ["最近邻分数最大变化"] = Math.Round(widest, 6)
        };
    }

    private static float Nearest(float[] probe, Dictionary<string, float[]> stored, string self)
    {
        float best = float.NegativeInfinity;

        foreach ((string id, float[] vector) in stored)
        {
            if (!string.Equals(id, self, StringComparison.Ordinal))
            {
                best = Math.Max(best, VectorMath.Dot(probe, vector));
            }
        }

        return float.IsNegativeInfinity(best) ? 0f : best;
    }

    private static JsonObject Drift(List<(float[] Left, float[] Right)> pairs)
    {
        int bitwise = 0;
        int packed = 0;
        double widest = 0d;
        double lowest = 1d;

        foreach ((float[] before, float[] after) in pairs)
        {
            if (before.Length == after.Length
                && MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.AsSpan())))
            {
                bitwise++;
            }

            if (Packed(before, after))
            {
                packed++;
            }

            if (before.Length == 0 || before.Length != after.Length)
            {
                continue;
            }

            for (int index = 0; index < before.Length; index++)
            {
                widest = Math.Max(widest, Math.Abs((double)before[index] - after[index]));
            }

            lowest = Math.Min(lowest, Cosine(before, after));
        }

        return new JsonObject
        {
            ["条数"] = pairs.Count,
            ["逐位相同"] = bitwise,
            ["int8 落盘相同"] = packed,
            ["单维最大差"] = widest,
            ["最低余弦"] = Math.Round(lowest, 9)
        };
    }

    private static bool Packed(float[] before, float[] after)
    {
        if (before.Length == 0 || after.Length == 0)
        {
            return before.Length == after.Length;
        }

        (sbyte[] left, float leftScale) = VectorMath.Quantize(VectorMath.Shrink(before, before.Length));
        (sbyte[] right, float rightScale) = VectorMath.Quantize(VectorMath.Shrink(after, after.Length));

        return left.AsSpan().SequenceEqual(right) && BitConverter.SingleToInt32Bits(leftScale) == BitConverter.SingleToInt32Bits(rightScale);
    }

    private static double Cosine(float[] left, float[] right)
    {
        double dot = 0d;
        double leftNorm = 0d;
        double rightNorm = 0d;

        for (int index = 0; index < left.Length; index++)
        {
            dot += (double)left[index] * right[index];
            leftNorm += (double)left[index] * left[index];
            rightNorm += (double)right[index] * right[index];
        }

        return leftNorm <= 0d || rightNorm <= 0d ? 1d : dot / Math.Sqrt(leftNorm * rightNorm);
    }

    private static Dictionary<string, float[]> Load(string path)
    {
        using BinaryReader reader = new(File.OpenRead(path), Encoding.UTF8);

        Assert.Equal(Magic, reader.ReadString());

        int count = reader.ReadInt32();
        Dictionary<string, float[]> vectors = new(count, StringComparer.Ordinal);

        for (int index = 0; index < count; index++)
        {
            string key = reader.ReadString();
            float[] vector = new float[reader.ReadInt32()];
            byte[] raw = reader.ReadBytes(vector.Length * sizeof(float));

            Assert.Equal(vector.Length * sizeof(float), raw.Length);

            Buffer.BlockCopy(raw, 0, vector, 0, raw.Length);
            vectors[key] = vector;
        }

        return vectors;
    }

    private static void Write(string path, SortedDictionary<string, float[]> vectors)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        using BinaryWriter writer = new(File.Create(path), Encoding.UTF8);

        writer.Write(Magic);
        writer.Write(vectors.Count);

        foreach ((string key, float[] vector) in vectors)
        {
            writer.Write(key);
            writer.Write(vector.Length);
            writer.Write(MemoryMarshal.AsBytes(vector.AsSpan()));
        }
    }

    private static async Task EncodeEntities(
        OnnxEmbeddings embeddings,
        SortedDictionary<string, float[]> vectors,
        string pass,
        List<string> entities,
        int start,
        int size)
    {
        int count = Math.Min(size, entities.Count - start);

        if (count <= 0)
        {
            return;
        }

        IReadOnlyList<float[]> encoded = await Encode(embeddings, entities.GetRange(start, count), WorkEmbeddingKind.Passage);

        Put(vectors, pass, "entity", Enumerable.Range(start, count).Select(Three), encoded);
    }

    private static async Task<IReadOnlyList<float[]>> Encode(OnnxEmbeddings embeddings, IReadOnlyList<string> texts, WorkEmbeddingKind kind)
    {
        IReadOnlyList<float[]> encoded = await embeddings.EncodeAsync(texts, kind, Token);

        Assert.Equal(texts.Count, encoded.Count);

        return encoded;
    }

    private static void Put(
        SortedDictionary<string, float[]> vectors,
        string pass,
        string group,
        IEnumerable<string> ids,
        IReadOnlyList<float[]> encoded)
    {
        int index = 0;

        foreach (string id in ids)
        {
            vectors[$"{pass}|{group}|{id}"] = encoded[index];
            index++;
        }

        Assert.Equal(encoded.Count, index);
    }

    private static async Task<double> Timed(Func<Task> action)
    {
        long started = Stopwatch.GetTimestamp();

        await action();

        return Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static string Id(int chapter)
    {
        return $"c{chapter:D3}";
    }

    private static string Two(int index)
    {
        return index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Three(int index)
    {
        return index.ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Head(string prose)
    {
        return prose.Length <= WorkLedgerThresholds.ChunkChars ? prose : prose[..WorkLedgerThresholds.ChunkChars];
    }

    private static Dictionary<string, float[]> Picked(Dictionary<string, float[]> vectors, string pass, string group)
    {
        string prefix = $"{pass}|{group}|";

        return vectors
            .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key[prefix.Length..], pair => pair.Value, StringComparer.Ordinal);
    }

    private static Dictionary<string, float[]> Stored(Dictionary<string, float[]> vectors, string pass, string group)
    {
        Dictionary<string, float[]> stored = new(StringComparer.Ordinal);

        foreach ((string id, float[] vector) in Picked(vectors, pass, group))
        {
            (sbyte[] quantized, float scale) = VectorMath.Quantize(VectorMath.Shrink(vector, vector.Length));

            if (scale > 0f)
            {
                stored[id] = VectorMath.Restore(quantized, scale);
            }
        }

        return stored;
    }

    private static Dictionary<string, float[]> Narrowed(Dictionary<string, float[]> vectors)
    {
        return vectors.ToDictionary(pair => pair.Key, pair => VectorMath.Shrink(pair.Value, pair.Value.Length), StringComparer.Ordinal);
    }

    private static Dictionary<string, float[]> Overlaid(Dictionary<string, float[]> under, Dictionary<string, float[]> over)
    {
        Dictionary<string, float[]> merged = new(under, StringComparer.Ordinal);

        foreach ((string id, float[] vector) in over)
        {
            merged[id] = vector;
        }

        return merged;
    }

    private static List<(float[] Left, float[] Right)> Matched(Dictionary<string, float[]> left, Dictionary<string, float[]> right)
    {
        return
        [
            .. left.Keys
                .Where(right.ContainsKey)
                .Order(StringComparer.Ordinal)
                .Select(id => (left[id], right[id]))
        ];
    }
}
