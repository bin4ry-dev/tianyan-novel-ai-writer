using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using global::TY.Framework.Platform.Logging;
using Xunit;

namespace TY.Tests.Framework.Platform.Logging;

public sealed class LoggingOutputShapeTests(ITestOutputHelper output)
{
    private static readonly Regex EventLine = new(@"^\d{2}:\d{2}:\d{2} \[(?:VRB|DBG|INF|WRN|ERR|FTL)\] ", RegexOptions.CultureInvariant);

    private static readonly Regex LongTimestamp = new(@"^\d{2}:\d{2}:\d{2}\.\d", RegexOptions.CultureInvariant);

    [Fact]
    public async Task LayeredAsyncFailuresStayShortAndEveryEventStartsWithAShortTimestamp()
    {
        Exception root = await Capture(() => Layer(30));
        Exception wrapped = new InvalidOperationException("wrapper-private-message https://private.example.test", root);

        string written;

        using (WrittenLog log = new())
        {
            ILogger<LoggingOutputShapeTests> logger = log.For<LoggingOutputShapeTests>();

            logger.LogInformation("任务完成 {Count} 项", 3);
            logger.LogWarning(root, "网络调用失败，准备切换备选");
            logger.LogError(wrapped, "这一档只配了首选，它这次也失败了");
            logger.LogError(wrapped, "同一次失败被上层再报一次");

            written = log.Read();
        }

        output.WriteLine(written);

        string[] lines = written.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        string[] events = [.. lines.Where(line => EventLine.IsMatch(line))];

        Assert.Equal(4, events.Length);
        Assert.DoesNotContain(lines, line => LongTimestamp.IsMatch(line));
        Assert.DoesNotContain("private", written, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("://", written, StringComparison.Ordinal);
        Assert.DoesNotContain(".cs", written, StringComparison.Ordinal);

        string warning = Block(lines, "[WRN]");
        string error = Block(lines, "这一档只配了首选");
        string repeated = Block(lines, "同一次失败被上层再报一次");

        Assert.DoesNotContain(nameof(Layer), warning, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(Layer), repeated, StringComparison.Ordinal);

        string[] frames = Frames(error);

        Assert.Equal(nameof(Layer), Assert.Single(Methods(frames), frame => frame.Contains(nameof(Layer), StringComparison.Ordinal)));
        Assert.InRange(frames.Length, 1, LogLimits.LogStackFrames * 4);
        Assert.DoesNotContain(frames, line => line.Contains("TaskAwaiter", StringComparison.Ordinal));
        Assert.DoesNotContain(frames, line => line.Contains("ExceptionDispatchInfo", StringComparison.Ordinal));
        Assert.DoesNotContain(frames, line => line.Contains("MoveNext", StringComparison.Ordinal));
        Assert.DoesNotContain("[已截断]", error, StringComparison.Ordinal);
        Assert.InRange(Encoding.UTF8.GetByteCount(error), 1, LogLimits.EventBytes);
        Assert.InRange(warning.Split(Environment.NewLine).Length, 1, 6);
        Assert.InRange(repeated.Split(Environment.NewLine).Length, 1, 6);
    }

    [Fact]
    public async Task StreamingDecoratorChainsListEachLayerOnceInsteadOfDumpingTheRawTrace()
    {
        Exception failure = await Capture(() => Drain(Usage(Options(Emulation(Idle(Fault(Translate(Collection(Pages(Source()))))))))));

        string written;

        using (WrittenLog log = new())
        {
            ILogger<LoggingOutputShapeTests> logger = log.For<LoggingOutputShapeTests>();

            logger.LogWarning(failure, "首选模型失效，这一档没有备选可切");
            logger.LogError(failure, "这一档只配了首选，它这次也失败了");

            written = log.Read();
        }

        output.WriteLine(written);

        string[] lines = written.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        string warning = Block(lines, "[WRN]");
        string[] error = Block(lines, "[ERR]").Split(Environment.NewLine);
        int inner = Array.FindIndex(error, line => line.StartsWith("内部异常：", StringComparison.Ordinal));
        string[] outer = [nameof(Fault), nameof(Idle), nameof(Emulation), nameof(Options), nameof(Usage), nameof(Drain), nameof(Capture)];
        string[] source = [nameof(Source), nameof(Pages), nameof(Collection), nameof(Translate), nameof(Fault)];

        Assert.True(inner > 0, "错误级别的记录里找不到内部异常");
        Assert.Empty(Frames(warning));
        Assert.Equal(outer, Methods(Frames(string.Join(Environment.NewLine, error[..inner]))));
        Assert.Equal(source, Methods(Frames(string.Join(Environment.NewLine, error[inner..]))));
        Assert.Contains("HTTP 状态 402", error[1], StringComparison.Ordinal);
        Assert.DoesNotContain("网络分类 Unknown", written, StringComparison.Ordinal);
        Assert.DoesNotContain("MoveNext", written, StringComparison.Ordinal);
        Assert.DoesNotContain("IValueTaskSource", written, StringComparison.Ordinal);
        Assert.DoesNotContain("[已截断]", written, StringComparison.Ordinal);
        Assert.DoesNotContain("private", written, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("://", written, StringComparison.Ordinal);
    }

    private static string[] Frames(string block)
    {
        return [.. block.Split(Environment.NewLine)
            .Where(line => line.StartsWith("   ", StringComparison.Ordinal))
            .Select(line => line.Trim())];
    }

    private static string[] Methods(IEnumerable<string> frames)
    {
        string prefix = typeof(LoggingOutputShapeTests).FullName + ".";

        return [.. frames.Select(frame => frame.StartsWith(prefix, StringComparison.Ordinal) ? frame[prefix.Length..] : frame)];
    }

    private static async Task<int> Drain(IAsyncEnumerable<int> stream)
    {
        int total = 0;

        await foreach (int item in stream)
        {
            total += item;
        }

        return total;
    }

    private static async IAsyncEnumerable<int> Usage(IAsyncEnumerable<int> inner)
    {
        await foreach (int item in inner)
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<int> Options(IAsyncEnumerable<int> inner)
    {
        await foreach (int item in inner)
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<int> Emulation(IAsyncEnumerable<int> inner)
    {
        await foreach (int item in inner)
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<int> Idle(IAsyncEnumerable<int> inner, [EnumeratorCancellation] CancellationToken token = default)
    {
        IAsyncEnumerator<int> stream = inner.GetAsyncEnumerator(token);

        try
        {
            while (true)
            {
                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }
                }
                catch (HttpRequestException) when (!token.IsCancellationRequested)
                {
                    throw;
                }

                yield return stream.Current;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }
    }

    private static async IAsyncEnumerable<int> Fault(IAsyncEnumerable<int> inner)
    {
        IAsyncEnumerator<int> stream = inner.GetAsyncEnumerator();

        try
        {
            while (true)
            {
                bool more;

                try
                {
                    more = await stream.MoveNextAsync();
                }
                catch (InvalidOperationException failure)
                {
                    throw new HttpRequestException(
                        "private-endpoint https://private.example.test/v1",
                        failure,
                        HttpStatusCode.PaymentRequired);
                }

                if (!more)
                {
                    break;
                }

                yield return stream.Current;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }
    }

    private static async IAsyncEnumerable<int> Translate(IAsyncEnumerable<int> inner)
    {
        await foreach (int item in inner)
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<int> Collection(IAsyncEnumerable<int> inner)
    {
        await foreach (int item in inner)
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<int> Pages(IAsyncEnumerable<int> inner)
    {
        await foreach (int item in inner)
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<int> Source()
    {
        await Task.Yield();

        yield return 1;

        throw new InvalidOperationException("private-sdk-message https://private.example.test");
    }

    private static string Block(string[] lines, string marker)
    {
        int start = Array.FindIndex(lines, line => EventLine.IsMatch(line) && line.Contains(marker, StringComparison.Ordinal));

        Assert.True(start >= 0, $"写入的日志里找不到 {marker}");

        int end = Array.FindIndex(lines, start + 1, line => EventLine.IsMatch(line));

        return string.Join(Environment.NewLine, lines[start..(end < 0 ? lines.Length : end)]);
    }

    private static async Task<Exception> Capture(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception failure)
        {
            return failure;
        }

        throw new InvalidOperationException("测试用的调用链没有抛出异常");
    }

    private static async Task Layer(int depth)
    {
        await Task.Yield();

        if (depth == 0)
        {
            throw new HttpRequestException(
                "private-endpoint https://private.example.test/v1 key=private-token",
                new InvalidOperationException("private-inner-message"),
                HttpStatusCode.PaymentRequired);
        }

        await Layer(depth - 1);
    }
}
