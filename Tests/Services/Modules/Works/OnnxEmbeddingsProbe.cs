using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Services.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

internal static class OnnxProbe
{
    public const string OutputVariable = "TY_PROBE_OUTPUT";

    public const string CorpusVariable = "TY_PROBE_CORPUS";

    public const string RepeatVariable = "TY_PROBE_REPEAT";

    public const string BaseVariable = "TY_PROBE_BASE";

    public const string NextVariable = "TY_PROBE_NEXT";

    private const double Mebibyte = 1024d * 1024d;

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    private const string Characters =
        "的一是在不了有和人这中大为上个国我以要他时来用们生到作地于出就分对成会可主发年动同工也能下过子说产种面而方后多定行学法所民得经十三之进着等部度家电力里如水化高自二理起小物现实加量都两体制机当使点从业本去把性好应开它合还因由其些然前外天政四日那社义事平形相全表间样与关各重新线内数正心反你明看原又么利比或但质气第向道命此变条只没结解问意建月公无系军很情者最立代想已通并提直题党程展五果料象员革位入常文总次品式活设及管特件长求老头基资边流路级少图山统接知较将组见计别她手角期根论运农指几九区强放决西被干做必战先回则任取据处府";

    public static string ModelDirectory { get; } = Path.Combine(
        AppContext.BaseDirectory,
        "Services",
        "Modules",
        "Works",
        "Resources",
        OnnxEmbeddings.FolderName);

    public static OnnxEmbeddings Build()
    {
        return new OnnxEmbeddings(ModelDirectory, TimeProvider.System, NullLogger<OnnxEmbeddings>.Instance);
    }

    public static string Required(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);

        Assert.False(
            string.IsNullOrWhiteSpace(value),
            $"测量入口要从 Scripts\\调试\\测量嵌入.ps1 启动，缺环境变量 {name}");

        return value!.Trim();
    }

    public static int Repeat()
    {
        return int.TryParse(Environment.GetEnvironmentVariable(RepeatVariable), out int parsed) && parsed > 0
            ? parsed
            : 5;
    }

    public static string Prose(int length, int seed)
    {
        Random random = new(seed);
        StringBuilder text = new(length + 256);
        int run = 0;
        int target = random.Next(60, 200);

        while (text.Length < length)
        {
            text.Append(Characters[random.Next(Characters.Length)]);
            run++;

            if (run < target)
            {
                continue;
            }

            text.Append("。\n");
            run = 0;
            target = random.Next(60, 200);
        }

        return text.ToString().TrimEnd('\n');
    }

    public static string Plain(int length, int seed)
    {
        string flat = Prose(length * 2, seed)
            .Replace("。", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);

        return flat[..length];
    }

    public static string Hash(string path)
    {
        using FileStream stream = File.OpenRead(path);

        return Convert.ToHexString(SHA256.HashData(stream))[..16];
    }

    public static JsonObject Fingerprint()
    {
        return new JsonObject
        {
            ["运行时"] = RuntimeInformation.FrameworkDescription,
            ["系统"] = RuntimeInformation.OSDescription,
            ["逻辑核"] = Environment.ProcessorCount,
            ["构建"] = Configuration,
            ["OnnxRuntime"] = Version(typeof(Microsoft.ML.OnnxRuntime.InferenceSession)),
            ["Tokenizers"] = Version(typeof(Microsoft.ML.Tokenizers.BertTokenizer)),
            ["模型"] = Hash(Path.Combine(ModelDirectory, "model.onnx")),
            ["词表"] = Hash(Path.Combine(ModelDirectory, "vocab.txt")),
            ["档案"] = Hash(Path.Combine(ModelDirectory, OnnxEmbeddings.ProfileFileName)),
            ["主程序集"] = Hash(typeof(OnnxEmbeddings).Assembly.Location)
        };
    }

    public static JsonObject Read(string stage, Stopwatch clock)
    {
        Counters counters = new() { Size = (uint)Marshal.SizeOf<Counters>() };

        Assert.True(K32GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size));

        return new JsonObject
        {
            ["阶段"] = stage,
            ["毫秒"] = Math.Round(clock.Elapsed.TotalMilliseconds),
            ["私有提交"] = Mib(counters.PrivateUsage),
            ["工作集"] = Mib(counters.WorkingSetSize),
            ["私有工作集"] = Mib(counters.PrivateWorkingSetSize),
            ["峰值工作集"] = Mib(counters.PeakWorkingSetSize),
            ["峰值私有提交"] = Mib(counters.PeakPagefileUsage),
            ["托管堆"] = Math.Round(GC.GetTotalMemory(false) / Mebibyte, 1)
        };
    }

    public static string Line(JsonObject reading)
    {
        return $"{reading["阶段"]}：私有提交 {reading["私有提交"]} MiB，工作集 {reading["工作集"]} MiB，"
            + $"峰值工作集 {reading["峰值工作集"]} MiB，峰值私有提交 {reading["峰值私有提交"]} MiB，托管堆 {reading["托管堆"]} MiB";
    }

    private static double Mib(nuint value)
    {
        return Math.Round((double)value / Mebibyte, 1);
    }

    private static string Version(Type type)
    {
        return type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? type.Assembly.GetName().Version?.ToString()
            ?? string.Empty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32GetProcessMemoryInfo(IntPtr process, ref Counters counters, uint size);
}
