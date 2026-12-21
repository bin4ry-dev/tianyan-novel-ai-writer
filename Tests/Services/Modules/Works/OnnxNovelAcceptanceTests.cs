using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.ML.Tokenizers;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using global::TY.Tests.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class OnnxNovelAcceptanceTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string WorkId = NovelStorageFixture.WorkId;

    [Fact(Explicit = true)]
    public async Task ReportFullNovelIndexRecallAndRecovery()
    {
        string target = OnnxProbe.Required(OnnxProbe.OutputVariable);
        string seed = OnnxProbe.Required("TY_NOVEL_STORAGE");
        string directory = Path.GetDirectoryName(Path.GetFullPath(target))!;
        NovelStorageFixture fixture = new(seed, Path.Combine(directory, "Storage"));
        Stopwatch clock = Stopwatch.StartNew();
        JsonArray readings = [];
        SortedDictionary<string, string> manuscriptBefore = NovelStorageFixture.Hashes(fixture.Paths.ProjectsRoot);

        try
        {
            WorkIndexEntry[] chapters = fixture.Chapters;
            string[] bodies = chapters.Select(row => fixture.Manuscript.Read(WorkId, row.Id)).ToArray();
            Assert.NotEmpty(chapters);
            Assert.Equal(chapters.Length, chapters.Select(row => row.Id).Distinct().Count());
            Assert.All(chapters, chapter => Assert.False(string.IsNullOrEmpty(chapter.ParentId)));
            int nonempty = bodies.Count(body => body.Length > 0);
            int volumes = fixture.Storage.Entries(WorkId, WorkDomains.VolumeKey).Count;
            using OnnxEmbeddings local = OnnxProbe.Build();
            using TracedEmbeddings embeddings = new(local);
            WorkVectors vectors = new(fixture.Storage, embeddings, fixture.Manuscript, fixture.Store);
            Assert.True(local.Stamp.IsKnown);
            readings.Add(OnnxProbe.Read("模型未加载", clock));
            float[] warm = (await local.EncodeAsync(["同一部小说的完整索引与召回"], WorkEmbeddingKind.Query, Token)).Single();
            readings.Add(OnnxProbe.Read("模型已加载空闲", clock));
            int completed = 0;
            long started = Stopwatch.GetTimestamp();
            long allocation = GC.GetTotalAllocatedBytes();
            InlineProgress progress = new(value =>
            {
                completed = value.Done;

                if (value.Done > 0 && value.Done % 50 == 0)
                {
                    readings.Add(OnnxProbe.Read($"完成第{value.Done}章", clock));
                    Console.WriteLine($"本地全书索引 {value.Done}/{value.Total}");
                }
            });
            int built = await vectors.RefillAsync(WorkId, progress, Token);
            double indexMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long indexBytes = GC.GetTotalAllocatedBytes() - allocation;
            Assert.Equal(chapters.Length, completed);
            Assert.Equal(nonempty, built);
            Assert.Equal(nonempty, vectors.Count(WorkId));
            Assert.Equal(chapters.Where((_, index) => bodies[index].Length == 0).Select(row => row.Id).Order(), vectors.Absent(WorkId).Order());
            Assert.Equal(nonempty * 2, embeddings.Calls);
            Assert.Equal(manuscriptBefore, NovelStorageFixture.Hashes(fixture.Paths.ProjectsRoot));
            readings.Add(OnnxProbe.Read("全书索引后", clock));
            string inputHash = embeddings.InputHash();
            string tokenHash = embeddings.TokenHash();
            string vectorHash = embeddings.VectorHash();
            var indexFiles = NovelStorageFixture.Hashes(fixture.Layout.IndexDirectory(WorkId));
            Assert.Equal(volumes + 1, indexFiles.Keys.Count(path => path.EndsWith(".json", StringComparison.Ordinal)));
            Assert.DoesNotContain(indexFiles.Keys, path => path.EndsWith(".tmp", StringComparison.Ordinal));
            List<object> ranks = [];
            List<double> queriesMs = [];
            List<(float[] Query, WorkVectorHit[] Heads, WorkVectorHit[] Chunks)> expected = [];

            for (int index = 0; index < 30; index++)
            {
                int chosen = index * (chapters.Length - 1) / 29;
                string body = bodies[chosen];

                if (body.Length == 0)
                {
                    continue;
                }

                string query = body.Substring(body.Length / 3, Math.Min(90, body.Length - body.Length / 3));
                started = Stopwatch.GetTimestamp();
                float[] encoded = (await embeddings.EncodeAsync([query], WorkEmbeddingKind.Query, Token)).Single();
                WorkVectorHit[] heads = [.. vectors.Chapters(WorkId, encoded, 10)];
                HashSet<string> reach = new(heads.Select(hit => hit.Chapter), StringComparer.Ordinal);
                WorkVectorHit[] chunks = [.. vectors.Chunks(WorkId, encoded, reach, 5)];
                queriesMs.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                Assert.NotEmpty(heads);
                Assert.NotEmpty(chunks);
                Assert.All(chunks, hit => Assert.Contains(hit.Chapter, reach));
                ranks.Add(new { Source = chapters[chosen].Id, Heads = heads, Chunks = chunks });
                expected.Add((encoded, heads, chunks));
            }

            string queryVectorHash = embeddings.VectorHash();
            WorkStorage reopened = new(fixture.Layout, new JsonStore());
            WorkScaleStore scale = new(fixture.Layout, reopened, new JsonStore(), TimeProvider.System, NullLogger<WorkScaleStore>.Instance);
            WorkPositions positions = new(reopened, scale, new JsonStore(), NullLogger<WorkPositions>.Instance);
            WorkManuscript reread = new(reopened, TimeProvider.System, positions, NullLogger<WorkManuscript>.Instance, new JsonStore());
            WorkVectors cold = new(reopened, embeddings, reread, new JsonStore());

            foreach (var row in expected)
            {
                Assert.Equal(row.Heads, cold.Chapters(WorkId, row.Query, 10));
                Assert.Equal(row.Chunks, cold.Chunks(WorkId, row.Query, new HashSet<string>(row.Heads.Select(hit => hit.Chapter), StringComparer.Ordinal), 5));
            }

            int beforeRepeat = embeddings.Calls;
            Assert.Equal(0, await vectors.RefillAsync(WorkId, null, Token));
            Assert.Equal(beforeRepeat, embeddings.Calls);
            Assert.Equal(indexFiles, NovelStorageFixture.Hashes(fixture.Layout.IndexDirectory(WorkId)));
            readings.Add(OnnxProbe.Read("召回及冷读后", clock));
            await Task.Delay(TimeSpan.FromSeconds(60), Token);
            readings.Add(OnnxProbe.Read("自然空闲60秒", clock));
            string recovery = await CheckRecovery(fixture, vectors, local, chapters, bodies, expected[0]);
            Assert.Equal(warm, (await local.EncodeAsync(["同一部小说的完整索引与召回"], WorkEmbeddingKind.Query, Token)).Single());
            JsonObject report = new()
            {
                ["指纹"] = OnnxProbe.Fingerprint(),
                ["章节数"] = chapters.Length,
                ["非空章数"] = nonempty,
                ["卷数"] = volumes,
                ["正文字符数"] = bodies.Sum(body => (long)body.Length),
                ["建索引毫秒"] = indexMs,
                ["建索引分配字节"] = indexBytes,
                ["查询毫秒"] = JsonSerializer.SerializeToNode(queriesMs),
                ["读数"] = readings,
                ["输入SHA256"] = inputHash,
                ["分词SHA256"] = tokenHash,
                ["原始向量SHA256"] = vectorHash,
                ["包含查询向量SHA256"] = queryVectorHash,
                ["索引文件SHA256"] = JsonSerializer.SerializeToNode(indexFiles),
                ["三十位置排名与分数"] = JsonSerializer.SerializeToNode(ranks),
                ["恢复验证"] = recovery,
                ["生成接口调用"] = 0,
                ["产品界面启动"] = false
            };
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(target, report.ToJsonString(OnnxEmbeddingsPerformanceTests.Pretty), Token);

            foreach (JsonNode? reading in readings)
            {
                output.WriteLine(OnnxProbe.Line(reading!.AsObject()));
            }

            output.WriteLine($"完整{chapters.Length}章，成功索引{built}章，耗时{indexMs:F1}毫秒；30位置查询、冷读、备份、取消与恢复通过。");
        }
        finally
        {
            fixture.VerifySeed();
        }
    }

    private static async Task<string> CheckRecovery(
        NovelStorageFixture fixture,
        WorkVectors vectors,
        OnnxEmbeddings embeddings,
        WorkIndexEntry[] chapters,
        string[] bodies,
        (float[] Query, WorkVectorHit[] Heads, WorkVectorHit[] Chunks) expected)
    {
        int first = Array.FindIndex(bodies, body => body.Length > 0);
        WorkIndexEntry chapter = chapters[first];
        string original = bodies[first];
        string changed = original + "\n本地验收临时修改，原始种子不变。";
        Assert.True(await fixture.Manuscript.TryWriteAsync(WorkId, chapter.Id, changed, Token));
        string file = fixture.Layout.ManuscriptFile(WorkId, chapter.Id);
        Assert.Equal(original, await File.ReadAllTextAsync(file + WorkManuscript.BackupSuffix, Token));
        Assert.Equal(changed, fixture.Manuscript.Read(WorkId, chapter.Id));

        using (FileStream held = new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            Assert.False(await fixture.Manuscript.TryWriteAsync(WorkId, chapter.Id, changed + "写失败", Token));
        }

        Assert.Equal(changed, fixture.Manuscript.Read(WorkId, chapter.Id));
        Assert.Equal(original, await File.ReadAllTextAsync(file + WorkManuscript.BackupSuffix, Token));
        Assert.False(File.Exists(file + WorkManuscript.TempSuffix));
        Assert.True(await fixture.Manuscript.TryWriteAsync(WorkId, chapter.Id, original, Token));
        Assert.Equal(changed, await File.ReadAllTextAsync(file + WorkManuscript.BackupSuffix, Token));

        using (CancellationTokenSource stopped = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            stopped.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Manuscript.TryWriteAsync(WorkId, chapter.Id, changed, stopped.Token));
        }

        Assert.Equal(original, fixture.Manuscript.Read(WorkId, chapter.Id));
        Assert.True(vectors.Erase(WorkId, chapter.ParentId!, chapter.Id));

        using (CancellationTokenSource stopped = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            stopped.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vectors.RefillAsync(WorkId, null, stopped.Token));
        }

        Assert.Contains(chapter.Id, vectors.Absent(WorkId));
        Assert.Equal(1, await vectors.RefillAsync(WorkId, null, Token));
        Assert.Equal(expected.Heads, vectors.Chapters(WorkId, expected.Query, 10));
        Assert.Equal(expected.Chunks, vectors.Chunks(WorkId, expected.Query, new HashSet<string>(expected.Heads.Select(hit => hit.Chapter), StringComparer.Ordinal), 5));
        WorkIndexEntry[] removed = chapters.Where((_, index) => bodies[index].Length > 0).Take(3).ToArray();
        Assert.Equal(3, removed.Length);

        foreach (WorkIndexEntry row in removed)
        {
            Assert.True(vectors.Erase(WorkId, row.ParentId!, row.Id));
        }

        using (CancellationTokenSource interrupted = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            InlineProgress progress = new(value =>
            {
                if (value.Done == 1)
                {
                    interrupted.Cancel();
                }
            });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vectors.RefillAsync(WorkId, progress, interrupted.Token));
        }

        Assert.DoesNotContain(removed[0].Id, vectors.Absent(WorkId));
        Assert.All(removed.Skip(1), row => Assert.Contains(row.Id, vectors.Absent(WorkId)));
        Assert.Equal(2, await vectors.RefillAsync(WorkId, null, Token));
        Assert.Equal(expected.Heads, vectors.Chapters(WorkId, expected.Query, 10));
        Assert.Equal(expected.Chunks, vectors.Chunks(WorkId, expected.Query, new HashSet<string>(expected.Heads.Select(hit => hit.Chapter), StringComparer.Ordinal), 5));
        string index = fixture.Layout.ChapterVectorFile(WorkId);
        byte[] before = await File.ReadAllBytesAsync(index, Token);
        Assert.True(await vectors.IndexAsync(WorkId, chapter.ParentId!, chapter.Id, original, Token));
        Assert.Equal(before, await File.ReadAllBytesAsync(index + JsonStore.BackupSuffix, Token));
        Atomic(index, "{"u8.ToArray());
        vectors.Forget();
        Assert.Equal(expected.Heads, vectors.Chapters(WorkId, expected.Query, 10));
        Atomic(index, before);
        vectors.Forget();
        Assert.Equal(expected.Heads, vectors.Chapters(WorkId, expected.Query, 10));
        embeddings.Release();
        Assert.False(embeddings.Loaded);
        Assert.True(await vectors.IndexAsync(WorkId, chapter.ParentId!, chapter.Id, original, Token));
        Assert.True(embeddings.Loaded);
        Assert.Equal(expected.Heads, vectors.Chapters(WorkId, expected.Query, 10));
        Assert.Equal(expected.Chunks, vectors.Chunks(WorkId, expected.Query, new HashSet<string>(expected.Heads.Select(hit => hit.Chapter), StringComparer.Ordinal), 5));

        return "正文原子保存、上一版、占用失败、已取消写入、缺章取消与补建、索引损坏备份回退、重开与模型重载后排名分数一致";
    }

    [Fact(Explicit = true)]
    public async Task ReportNaturalTenMinuteIdleRelease()
    {
        string target = OnnxProbe.Required(OnnxProbe.OutputVariable);
        Stopwatch clock = Stopwatch.StartNew();
        JsonArray readings = [];
        using OnnxEmbeddings embeddings = OnnxProbe.Build();
        Assert.True(embeddings.Stamp.IsKnown);
        readings.Add(OnnxProbe.Read("未加载", clock));
        float[] expected = (await embeddings.EncodeAsync(["本地自然空闲后向量保持一致"], WorkEmbeddingKind.Query, Token)).Single();
        readings.Add(OnnxProbe.Read("已加载", clock));
        Stopwatch idle = Stopwatch.StartNew();
        bool observedAtNine = false;
        int nextSample = 60;

        while (embeddings.Loaded && idle.Elapsed < TimeSpan.FromMinutes(12))
        {
            await Task.Delay(TimeSpan.FromSeconds(1), Token);

            if (idle.Elapsed.TotalSeconds >= nextSample)
            {
                readings.Add(OnnxProbe.Read($"自然空闲{nextSample}秒", clock));

                if (nextSample == 540)
                {
                    Assert.True(embeddings.Loaded);
                    observedAtNine = true;
                }

                nextSample += 60;
            }
        }

        Assert.True(observedAtNine);
        Assert.False(embeddings.Loaded);
        Assert.True(idle.Elapsed >= TimeSpan.FromMinutes(10));
        double releasedSeconds = idle.Elapsed.TotalSeconds;
        readings.Add(OnnxProbe.Read("计时器自然释放后", clock));
        long reload = Stopwatch.GetTimestamp();
        float[] actual = (await embeddings.EncodeAsync(["本地自然空闲后向量保持一致"], WorkEmbeddingKind.Query, Token)).Single();
        double reloadMs = Stopwatch.GetElapsedTime(reload).TotalMilliseconds;
        Assert.Equal(expected, actual);
        readings.Add(OnnxProbe.Read("重载后", clock));
        JsonObject report = new()
        {
            ["指纹"] = OnnxProbe.Fingerprint(),
            ["释放观察秒数"] = releasedSeconds,
            ["重载查询毫秒"] = reloadMs,
            ["读数"] = readings,
            ["主动调用Sweep或Release"] = false,
            ["强制GC"] = false,
            ["向量逐位一致"] = true
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        await File.WriteAllTextAsync(target, report.ToJsonString(OnnxEmbeddingsPerformanceTests.Pretty), Token);
        output.WriteLine($"自然计时器在{releasedSeconds:F1}秒观察到释放，重载查询{reloadMs:F1}毫秒，向量逐位一致。");
    }

    private static void Atomic(string path, byte[] bytes)
    {
        string temporary = path + ".acceptance-" + Guid.NewGuid().ToString("N");

        using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(true);
        }

        File.Move(temporary, path, true);
    }

    private sealed class InlineProgress(Action<WorkVectorProgress> action) : IProgress<WorkVectorProgress>
    {
        public void Report(WorkVectorProgress value) => action(value);
    }

    private sealed class TracedEmbeddings : IWorkEmbeddings, IDisposable
    {
        private readonly OnnxEmbeddings _inner;
        private readonly IncrementalHash _inputs = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly IncrementalHash _tokens = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly IncrementalHash _vectors = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly OnnxEmbeddingProfile _profile;
        private readonly BertTokenizer _tokenizer;

        public TracedEmbeddings(OnnxEmbeddings inner)
        {
            _inner = inner;
            _profile = JsonSerializer.Deserialize<OnnxEmbeddingProfile>(File.ReadAllText(Path.Combine(OnnxProbe.ModelDirectory, OnnxEmbeddings.ProfileFileName)))!;
            using FileStream vocabulary = File.OpenRead(Path.Combine(OnnxProbe.ModelDirectory, _profile.Vocabulary));
            _tokenizer = BertTokenizer.Create(vocabulary, new BertOptions
            {
                LowerCaseBeforeTokenization = _profile.LowerCase,
                IndividuallyTokenizeCjk = true,
                RemoveNonSpacingMarks = false
            });
        }

        public WorkEmbeddingStamp Stamp => _inner.Stamp;

        public event Action? Changed { add => _inner.Changed += value; remove => _inner.Changed -= value; }

        public int Calls { get; private set; }

        public async ValueTask<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, WorkEmbeddingKind kind, CancellationToken token)
        {
            Calls++;
            _inputs.AppendData(BitConverter.GetBytes((int)kind));
            _inputs.AppendData(BitConverter.GetBytes(texts.Count));

            foreach (string text in texts)
            {
                byte[] body = Encoding.UTF8.GetBytes(text);
                _inputs.AppendData(BitConverter.GetBytes(body.Length));
                _inputs.AppendData(body);
                string prefix = kind == WorkEmbeddingKind.Query ? _profile.QueryPrefix : _profile.PassagePrefix;
                IReadOnlyList<int> ids = _tokenizer.EncodeToIds(prefix + text, _profile.MaxTokens, out _, out _);
                _tokens.AppendData(BitConverter.GetBytes((int)kind));
                _tokens.AppendData(BitConverter.GetBytes(ids.Count));

                foreach (int id in ids)
                {
                    _tokens.AppendData(BitConverter.GetBytes(id));
                }
            }

            IReadOnlyList<float[]> vectors = await _inner.EncodeAsync(texts, kind, token);
            Assert.Equal(texts.Count, vectors.Count);

            foreach (float[] vector in vectors)
            {
                Assert.Equal(Stamp.Dimension, vector.Length);
                Assert.All(vector, cell => Assert.True(float.IsFinite(cell)));
                _vectors.AppendData(MemoryMarshal.AsBytes(vector.AsSpan()));
            }

            return vectors;
        }

        public string InputHash() => Convert.ToHexString(_inputs.GetCurrentHash());

        public string TokenHash() => Convert.ToHexString(_tokens.GetCurrentHash());

        public string VectorHash() => Convert.ToHexString(_vectors.GetCurrentHash());

        public void Dispose()
        {
            _inputs.Dispose();
            _tokens.Dispose();
            _vectors.Dispose();
        }
    }
}
