using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Assistant.Models;

public enum ToolVerdict
{
    Unsettled,
    Native,
    Emulate
}

public sealed class ToolProbes
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<ModelLearningScope, Lazy<Task<ToolVerdict>>> _running = new();

    private readonly ConcurrentDictionary<ModelLearningScope, byte> _unsettled = new();

    public ToolProbes(TimeSpan? timeout = null)
    {
        Timeout = timeout ?? DefaultTimeout;
    }

    public TimeSpan Timeout { get; }

    public bool Unsettled(ModelLearningScope scope)
    {
        return _unsettled.ContainsKey(scope);
    }

    public async Task DrainAsync(CancellationToken token)
    {
        Task<ToolVerdict>[] pending = [.. _running.Values.Where(item => item.IsValueCreated).Select(item => item.Value)];
        await Task.WhenAll(pending).WaitAsync(token).ConfigureAwait(false);
    }

    public void Forget(ModelLearningScope scope)
    {
        _unsettled.TryRemove(scope, out _);
    }

    public async Task<ToolVerdict> RunAsync(
        ModelLearningScope scope,
        Func<CancellationToken, Task<ToolVerdict>> probe,
        CancellationToken token)
    {
        Lazy<Task<ToolVerdict>> running = _running.GetOrAdd(
            scope,
            _ => new Lazy<Task<ToolVerdict>>(() => Bounded(scope, probe)));

        return await running.Value.WaitAsync(token);
    }

    private async Task<ToolVerdict> Bounded(
        ModelLearningScope scope,
        Func<CancellationToken, Task<ToolVerdict>> probe)
    {
        try
        {
            using CancellationTokenSource bound = new(Timeout);

            ToolVerdict verdict = await probe(bound.Token);

            if (verdict == ToolVerdict.Unsettled)
            {
                _unsettled[scope] = 0;
            }
            else
            {
                _unsettled.TryRemove(scope, out _);
            }

            return verdict;
        }
        finally
        {
            _running.TryRemove(scope, out _);
        }
    }
}

public static class PromptDrops
{
    public const int Ratio = 16;

    public const int Floor = 4000;

    public static bool Dropped(long? reported, long sent)
    {
        return reported is > 0 && sent >= Floor && reported.Value * Ratio < sent;
    }

    public static long? Reported(UsageDetails? usage)
    {
        if (usage?.InputTokenCount is not { } input || input <= 0)
        {
            return null;
        }

        long total = input + (usage.CachedInputTokenCount ?? 0);

        if (usage.AdditionalCounts is { } extra)
        {
            foreach (KeyValuePair<string, long> pair in extra)
            {
                if (pair.Key.Contains("cache", StringComparison.OrdinalIgnoreCase))
                {
                    total += pair.Value;
                }
            }
        }

        return total;
    }

    public static long? Reported(IList<AIContent> contents, long? standing)
    {
        foreach (AIContent content in contents)
        {
            if (content is UsageContent usage && Reported(usage.Details) is { } seen)
            {
                standing = standing is { } held ? Math.Max(held, seen) : seen;
            }
        }

        return standing;
    }

    public static long Sent(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        long weight = Dense(options?.Instructions);

        foreach (AITool tool in options?.Tools ?? [])
        {
            weight += Dense(tool.Name) + Dense(tool.Description);

            if (tool is AIFunctionDeclaration { JsonSchema.ValueKind: not JsonValueKind.Undefined } declared)
            {
                weight += Dense(declared.JsonSchema.GetRawText());
            }
        }

        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                weight += content switch
                {
                    TextContent text => Dense(text.Text),
                    TextReasoningContent reasoning => Dense(reasoning.Text),
                    FunctionCallContent call => Dense(ToolMarkup.Call(call.Name, call.Arguments)),
                    FunctionResultContent result => Dense(result.Result?.ToString()),
                    _ => 0
                };
            }
        }

        return weight;
    }

    private static long Dense(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        long count = 0;

        foreach (char letter in text)
        {
            if (!char.IsWhiteSpace(letter))
            {
                count++;
            }
        }

        return count;
    }
}

public sealed class ToolEmulationChatClient : DelegatingChatClient
{
    public const string ProbeTool = "tianyan_probe";

    private readonly ModelLearningStore _store;

    private readonly ModelLearningScope _scope;

    private readonly ToolProbes _probes;

    private readonly bool _watch;

    private readonly ILogger<ToolEmulationChatClient> _logger;
    private readonly object _lifetime = new();
    private int _probing;
    private bool _disposed;

    protected override void Dispose(bool disposing)
    {
        if (!disposing)
        {
            base.Dispose(false);

            return;
        }

        bool release;

        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            release = _probing == 0;
        }

        if (release)
        {
            base.Dispose(true);
        }
    }

    private async Task<ToolVerdict> HeldProbeAsync(CancellationToken token)
    {
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _probing++;
        }

        try
        {
            return await ProbeAsync(token).ConfigureAwait(false);
        }
        finally
        {
            bool release;

            lock (_lifetime)
            {
                release = --_probing == 0 && _disposed;
            }

            if (release)
            {
                try
                {
                    base.Dispose(true);
                }
                catch (Exception failure)
                {
                    _logger.LogWarning(failure, "工具探测完成后的客户端释放失败");
                }
            }
        }
    }

    public ToolEmulationChatClient(
        IChatClient inner,
        ModelLearningStore store,
        ModelLearningScope scope,
        ToolProbes probes,
        bool watch,
        ILogger<ToolEmulationChatClient> logger)
        : base(inner)
    {
        _store = store;
        _scope = scope;
        _probes = probes;
        _watch = watch;
        _logger = logger;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> carried = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        ToolVerdict verdict = await VerdictAsync(options, cancellationToken);

        if (verdict == ToolVerdict.Emulate)
        {
            return Rewritten(await Sent(carried, options, cancellationToken, emulate: true));
        }

        ChatResponse response;

        try
        {
            response = await Sent(carried, options, cancellationToken);
        }
        catch (Exception failure) when (Rejected(failure, options))
        {
            await _store.LearnAsync(_scope, RejectedCapability.Tools);

            return Rewritten(await Sent(carried, options, cancellationToken, emulate: true));
        }

        long sent = _watch ? PromptDrops.Sent(carried, options) : 0;
        long? reported = PromptDrops.Reported(response.Usage);

        if (_watch && PromptDrops.Dropped(reported, sent))
        {
            await CaughtAsync(reported!.Value, sent);

            return Rewritten(await Sent(carried, options, cancellationToken, emulate: true));
        }

        await SettledAsync(verdict, Invoked(response.Messages.SelectMany(message => message.Contents)));

        return response;
    }

    private async Task CaughtAsync(long reported, long sent)
    {
        _logger.LogWarning(
            "{Model} 回报的输入只有 {Reported} token，发出去的却有约 {Sent} 字，判定中转把系统提示与工具丢了，改走文本协议",
            _scope.ModelId,
            reported,
            sent);

        await _store.LearnAsync(_scope, RejectedCapability.Tools);
    }

    private Task<ChatResponse> Sent(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken token,
        bool emulate = false)
    {
        return emulate
            ? base.GetResponseAsync(
                ToolProtocol.Render(messages, options, ToolProtocol.Protocol(options)),
                ToolProtocol.Shaped(options),
                token)
            : base.GetResponseAsync(messages, options, token);
    }

    private ChatResponse Rewritten(ChatResponse response)
    {
        foreach (ChatMessage message in response.Messages)
        {
            if (message.Role != ChatRole.Assistant)
            {
                continue;
            }

            ToolMarkupReader reader = new();

            message.Contents = Rewrite(message.Contents, reader, flush: true);
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> carried = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        ToolVerdict verdict = await VerdictAsync(options, cancellationToken);

        if (verdict == ToolVerdict.Emulate)
        {
            await foreach (ChatResponseUpdate update in Emulated(carried, options, cancellationToken))
            {
                yield return update;
            }

            yield break;
        }

        IAsyncEnumerator<ChatResponseUpdate> stream = base
            .GetStreamingResponseAsync(carried, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        long sent = _watch ? PromptDrops.Sent(carried, options) : 0;
        long? reported = null;
        bool yielded = false;
        bool rejected = false;
        bool dropped = false;
        bool called = false;

        try
        {
            while (true)
            {
                ChatResponseUpdate update;

                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }

                    update = stream.Current;
                }
                catch (Exception failure) when (!yielded && Rejected(failure, options))
                {
                    rejected = true;

                    break;
                }

                reported = PromptDrops.Reported(update.Contents, reported);

                if (!yielded && _watch && PromptDrops.Dropped(reported, sent))
                {
                    dropped = true;

                    break;
                }

                yielded = true;
                called |= Invoked(update.Contents);

                yield return update;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }

        if (!rejected && !dropped)
        {
            bool caught = _watch && PromptDrops.Dropped(reported, sent);

            if (caught)
            {
                await CaughtAsync(reported!.Value, sent);
            }

            await SettledAsync(verdict, called && !caught);

            yield break;
        }

        if (dropped)
        {
            await CaughtAsync(reported!.Value, sent);
        }
        else
        {
            await _store.LearnAsync(_scope, RejectedCapability.Tools);
        }

        await foreach (ChatResponseUpdate update in Emulated(carried, options, cancellationToken))
        {
            yield return update;
        }
    }

    private async IAsyncEnumerable<ChatResponseUpdate> Emulated(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        [EnumeratorCancellation] CancellationToken token)
    {
        ToolMarkupReader reader = new();
        string? messageId = null;

        IAsyncEnumerable<ChatResponseUpdate> stream = base.GetStreamingResponseAsync(
            ToolProtocol.Render(messages, options, ToolProtocol.Protocol(options)),
            ToolProtocol.Shaped(options),
            token);

        await foreach (ChatResponseUpdate update in stream)
        {
            if (update.MessageId is { Length: > 0 } seen)
            {
                messageId = seen;
            }

            update.Contents = Rewrite(update.Contents, reader, flush: false);

            yield return update;
        }

        List<AIContent> tail = Drain(reader.Flush());

        if (tail.Count > 0)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, tail) { MessageId = messageId };
        }
    }

    private List<AIContent> Rewrite(IList<AIContent> contents, ToolMarkupReader reader, bool flush)
    {
        List<AIContent> rewritten = [];

        foreach (AIContent content in contents)
        {
            if (content is TextContent text)
            {
                rewritten.AddRange(Drain(reader.Read(text.Text)));

                continue;
            }

            rewritten.Add(content);
        }

        if (flush)
        {
            rewritten.AddRange(Drain(reader.Flush()));
        }

        return rewritten;
    }

    private List<AIContent> Drain(IReadOnlyList<ToolMarkupReader.Segment> segments)
    {
        List<AIContent> drained = [];

        foreach (ToolMarkupReader.Segment segment in segments)
        {
            if (!segment.IsCall)
            {
                if (segment.Text.Length > 0)
                {
                    drained.Add(new TextContent(segment.Text));
                }

                continue;
            }

            if (ToolMarkup.TryParse(segment.Text, out string? name, out Dictionary<string, object?>? arguments))
            {
                drained.Add(new FunctionCallContent(Called(), name, arguments));

                continue;
            }

            _logger.LogWarning("模型给的工具调用解析不出来，按正文原样留下：{Body}", segment.Text);

            drained.Add(new TextContent(string.Concat(
                ToolMarkupReader.CallOpen,
                segment.Text,
                ToolMarkupReader.CallClose)));
        }

        return drained;
    }

    private static string Called()
    {
        return "call_" + Guid.NewGuid().ToString("N")[..24];
    }

    private async Task SettledAsync(ToolVerdict verdict, bool called)
    {
        if (verdict != ToolVerdict.Unsettled)
        {
            return;
        }

        if (called)
        {
            await _store.VerifyToolsAsync(_scope);

            _logger.LogInformation("{Model} 在真实调用里原生调用了工具，判定透传工具，之后不再探测", _scope.ModelId);
        }

        _probes.Forget(_scope);
    }

    private static bool Invoked(IEnumerable<AIContent> contents)
    {
        return contents.OfType<FunctionCallContent>().Any();
    }

    private static bool Rejected(Exception failure, ChatOptions? options)
    {
        return options?.Tools is { Count: > 0 }
            && failure is not OperationCanceledException
            && !ModelFailover.IsClientFault(failure)
            && RejectionWords.Read(failure) == RejectedCapability.Tools;
    }

    private async Task<ToolVerdict> VerdictAsync(ChatOptions? options, CancellationToken token)
    {
        ModelLearningRow learned = _store.Find(_scope);

        if (learned.ToolsRejected)
        {
            return ToolVerdict.Emulate;
        }

        if (options?.Tools is not { Count: > 0 })
        {
            return ToolVerdict.Native;
        }

        if (learned.ToolsVerified)
        {
            return ToolVerdict.Native;
        }

        return _probes.Unsettled(_scope)
            ? ToolVerdict.Unsettled
            : await _probes.RunAsync(_scope, HeldProbeAsync, token);
    }

    private async Task<ToolVerdict> ProbeAsync(CancellationToken token)
    {
        ChatOptions asked = new()
        {
            Tools = [AIFunctionFactory.Create(Pinged, ProbeTool, ModelsText.DirectiveProbeTool)],
            ToolMode = ChatToolMode.Auto,
            AllowMultipleToolCalls = false
        };

        try
        {
            ChatResponse response = await base.GetResponseAsync(
                [new ChatMessage(ChatRole.User, ModelsText.DirectiveProbeAsk(ProbeTool))],
                asked,
                token);

            bool called = response.Messages
                .SelectMany(message => message.Contents)
                .OfType<FunctionCallContent>()
                .Any();

            if (called)
            {
                await _store.VerifyToolsAsync(_scope);

                return ToolVerdict.Native;
            }

            _logger.LogWarning(
                "{Model} 挂了工具却一个都没调，判定这个端点不透传工具，改走文本协议",
                _scope.ModelId);

            await _store.LearnAsync(_scope, RejectedCapability.Tools);

            return ToolVerdict.Emulate;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("{Model} 的工具探测超时，这一轮按原生发送", _scope.ModelId);

            return ToolVerdict.Unsettled;
        }
        catch (Exception failure)
        {
            if (!ModelFailover.IsClientFault(failure)
                && RejectionWords.Read(failure) == RejectedCapability.Tools)
            {
                await _store.LearnAsync(_scope, RejectedCapability.Tools);

                return ToolVerdict.Emulate;
            }

            _logger.LogWarning(failure, "{Model} 的工具探测没能下结论，这一轮按原生发送", _scope.ModelId);

            return ToolVerdict.Unsettled;
        }
    }

    private static string Pinged()
    {
        return ProbeTool;
    }
}
