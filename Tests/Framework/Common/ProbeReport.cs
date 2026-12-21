using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace TY.Tests.Framework.Common;

public sealed class ProbeReport
{
    public const string OutputVariable = "TY_PROBE_OUTPUT";

    public const string RepeatVariable = "TY_PROBE_REPEAT";

    private const int Inline = 400;

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Dictionary<string, string> _outputs = new(StringComparer.Ordinal);

    private readonly Dictionary<string, List<double>> _milliseconds = new(StringComparer.Ordinal);

    private readonly Dictionary<string, List<double>> _allocated = new(StringComparer.Ordinal);

    private readonly Dictionary<string, List<double>> _counted = new(StringComparer.Ordinal);

    public ProbeReport(string probe)
    {
        Probe = probe;
        Target = Environment.GetEnvironmentVariable(OutputVariable) is { Length: > 0 } path ? path.Trim() : string.Empty;
        Repeat = int.TryParse(Environment.GetEnvironmentVariable(RepeatVariable), out int parsed) && parsed > 0 ? parsed : 5;
    }

    public string Probe { get; }

    public string Target { get; }

    public int Repeat { get; }

    public bool Warming { get; set; }

    public void Output(string name, string value)
    {
        string kept = value.Length <= Inline
            ? value
            : $"长度 {value.Length}，SHA256 {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..24]}";

        if (_outputs.TryGetValue(name, out string? earlier))
        {
            Assert.True(string.Equals(earlier, kept, StringComparison.Ordinal), $"{name} 在同一个进程的两轮之间不一致，这一项不能拿来做新旧对照");

            return;
        }

        _outputs[name] = kept;
    }

    public void Count(string name, double value)
    {
        if (!Warming)
        {
            Add(_counted, name, value);
        }
    }

    public T Measure<T>(string name, Func<T> action)
    {
        long allocated = GC.GetTotalAllocatedBytes();
        long started = Stopwatch.GetTimestamp();

        T result = action();

        Record(name, Stopwatch.GetElapsedTime(started).TotalMilliseconds, GC.GetTotalAllocatedBytes() - allocated);

        return result;
    }

    public async Task<T> MeasureAsync<T>(string name, Func<Task<T>> action)
    {
        long allocated = GC.GetTotalAllocatedBytes();
        long started = Stopwatch.GetTimestamp();

        T result = await action();

        Record(name, Stopwatch.GetElapsedTime(started).TotalMilliseconds, GC.GetTotalAllocatedBytes() - allocated);

        return result;
    }

    private void Record(string name, double milliseconds, long allocated)
    {
        if (Warming)
        {
            return;
        }

        Add(_milliseconds, name, milliseconds);
        Add(_allocated, name, allocated);
    }

    public void Write(ITestOutputHelper output)
    {
        JsonObject outputs = new();
        JsonObject timing = new();
        JsonObject allocated = new();
        JsonObject counted = new();

        foreach ((string name, string value) in _outputs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            outputs[name] = value;
        }

        Fill(timing, _milliseconds, 3);
        Fill(allocated, _allocated, 0);
        Fill(counted, _counted, 1);

        JsonObject report = new()
        {
            ["探针"] = Probe,
            ["运行时"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["主程序集"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(global::TY.App).Assembly.Location)))[..16],
            ["重复"] = Repeat,
            ["输出"] = outputs,
            ["耗时"] = timing,
            ["分配"] = allocated,
            ["计数"] = counted
        };

        if (Target.Length > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(Target))!);
            File.WriteAllText(Target, report.ToJsonString(Pretty));
        }

        foreach ((string name, List<double> samples) in _milliseconds.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{name}：中位 {Median(samples):F3} 毫秒，分配中位 {Median(_allocated[name]):F0} 字节，样本 {samples.Count}");
        }

        foreach ((string name, List<double> samples) in _counted.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{name}：中位 {Median(samples):F1}");
        }

        foreach ((string name, string value) in _outputs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"输出 {name}：{value}");
        }
    }

    public static double Median(IReadOnlyList<double> samples)
    {
        double[] sorted = [.. samples.Order()];

        if (sorted.Length == 0)
        {
            return 0d;
        }

        return sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2d;
    }

    private static void Add(Dictionary<string, List<double>> table, string name, double value)
    {
        if (!table.TryGetValue(name, out List<double>? samples))
        {
            samples = [];
            table[name] = samples;
        }

        samples.Add(value);
    }

    private static void Fill(JsonObject target, Dictionary<string, List<double>> table, int digits)
    {
        foreach ((string name, List<double> samples) in table.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            JsonArray values = new();

            foreach (double sample in samples)
            {
                values.Add(Math.Round(sample, digits));
            }

            target[name] = values;
        }
    }
}
