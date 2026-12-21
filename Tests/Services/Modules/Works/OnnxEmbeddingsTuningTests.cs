using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Helpers.Numerics;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class OnnxEmbeddingsTuningTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportTenMinuteReleaseAndReload()
    {
        ProbeReport report = new("A4 保持十分钟空闲释放的真实模型边界与重载");
        FixedClock clock = new();
        using OnnxEmbeddings embeddings = new(OnnxProbe.ModelDirectory, clock, NullLogger<OnnxEmbeddings>.Instance);
        string[] texts = ["同一完整输入在释放之后仍然得到相同向量。"];
        IReadOnlyList<float[]> expected = await embeddings.EncodeAsync(texts, WorkEmbeddingKind.Query, Token);

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            await report.MeasureAsync("A4 热查询", async () => await embeddings.EncodeAsync(texts, WorkEmbeddingKind.Query, Token));
            clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromTicks(1));
            embeddings.Sweep();
            Assert.True(embeddings.Loaded);
            using Process process = Process.GetCurrentProcess();
            process.Refresh();
            report.Count("A4 释放前私有提交MiB", process.PrivateMemorySize64 / 1048576d);
            clock.Advance(TimeSpan.FromTicks(1));
            report.Measure("A4 空闲释放", () =>
            {
                embeddings.Sweep();

                return true;
            });
            Assert.False(embeddings.Loaded);
            process.Refresh();
            report.Count("A4 释放后私有提交MiB", process.PrivateMemorySize64 / 1048576d);
            IReadOnlyList<float[]> actual = await report.MeasureAsync("A4 重载及同一查询", async () => await embeddings.EncodeAsync(texts, WorkEmbeddingKind.Query, Token));
            Assert.Equal(expected[0], actual[0]);
            report.Output("A4 重载向量", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(actual[0].AsSpan()))));
        }

        report.Write(output);
    }

    [Fact(Explicit = true)]
    public async Task ReportThreadCountsWithoutChangingTheProductionProfile()
    {
        ProbeReport report = new("A9 本机线程数定向实验，默认值不变");
        string root = Path.Combine(Path.GetTempPath(), "天衍线程探针-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string[] passages = ["", OnnxProbe.Plain(40, 1), OnnxProbe.Plain(512, 2), OnnxProbe.Plain(1024, 3), OnnxProbe.Plain(1025, 4)];
        string[] queries = ["怎样描写小说人物？", "香港买手表哪里好"];
        List<float[]> baseline = [];

        try
        {
            foreach (int threads in new[] { 6, 1, 2, 4 })
            {
                JsonObject profile = JsonNode.Parse(File.ReadAllText(Path.Combine(OnnxProbe.ModelDirectory, OnnxEmbeddings.ProfileFileName)))!.AsObject();
                profile["Threads"] = threads;
                profile["Model"] = Path.Combine(OnnxProbe.ModelDirectory, "model.onnx");
                profile["Vocabulary"] = Path.Combine(OnnxProbe.ModelDirectory, "vocab.txt");
                File.WriteAllText(Path.Combine(root, OnnxEmbeddings.ProfileFileName), profile.ToJsonString());
                using OnnxEmbeddings embeddings = new(root, TimeProvider.System, NullLogger<OnnxEmbeddings>.Instance);
                Assert.True(embeddings.Stamp.IsKnown);

                for (int round = 0; round <= report.Repeat; round++)
                {
                    report.Warming = round == 0;
                    IReadOnlyList<float[]> vectors = await report.MeasureAsync($"A9 {threads}线程五条混合长度", async () => await embeddings.EncodeAsync(passages, WorkEmbeddingKind.Passage, Token));
                    IReadOnlyList<float[]> queryVectors = await report.MeasureAsync($"A9 {threads}线程两条查询", async () => await embeddings.EncodeAsync(queries, WorkEmbeddingKind.Query, Token));

                    if (round != 0)
                    {
                        continue;
                    }

                    List<float[]> all = [.. vectors, .. queryVectors];

                    if (threads == 6)
                    {
                        baseline = all;
                    }

                    int differing = 0;
                    int quantized = 0;
                    double drift = 0;

                    for (int row = 0; row < all.Count; row++)
                    {
                        Assert.Equal(baseline[row].Length, all[row].Length);

                        for (int cell = 0; cell < all[row].Length; cell++)
                        {
                            differing += BitConverter.SingleToInt32Bits(baseline[row][cell]) == BitConverter.SingleToInt32Bits(all[row][cell]) ? 0 : 1;
                            drift = Math.Max(drift, Math.Abs(baseline[row][cell] - all[row][cell]));
                        }

                        sbyte[] left = VectorMath.Quantize(baseline[row]).Quantized;
                        sbyte[] right = VectorMath.Quantize(all[row]).Quantized;
                        quantized += left.Zip(right).Count(pair => pair.First != pair.Second);
                    }

                    output.WriteLine($"A9 {threads}线程：向量逐位差异 {differing}，int8差异 {quantized}，最大绝对差 {drift:R}；逻辑核 {Environment.ProcessorCount}，不是低核实机验收");
                    report.Output($"A9 {threads}线程数值比较", $"逐位差异={differing};量化差异={quantized};最大差={drift:R}");
                }
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }

        report.Write(output);
    }
}
