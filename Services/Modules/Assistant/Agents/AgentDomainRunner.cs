using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentDomainRunner
{
    private readonly IAgentDirectives _directives;

    private readonly IPromptCatalog _prompts;

    private readonly ILogger _logger;

    private readonly Func<IAgentDomain, string, string?, CancellationToken, ValueTask<AgentHandle?>> _resolve;

    private readonly Func<AgentHandle, CancellationToken, ValueTask> _save;

    private readonly TimeProvider _clock;

    private readonly Func<ModelIdlePolicy> _idle;

    private readonly Func<string, IDisposable> _hold;

    public AgentDomainRunner(
        IAgentDirectives directives,
        IPromptCatalog prompts,
        ILogger logger,
        Func<IAgentDomain, string, string?, CancellationToken, ValueTask<AgentHandle?>> resolve,
        Func<AgentHandle, CancellationToken, ValueTask> save,
        TimeProvider clock,
        Func<ModelIdlePolicy> idle,
        Func<string, IDisposable> hold)
    {
        _directives = directives;
        _prompts = prompts;
        _logger = logger;
        _resolve = resolve;
        _save = save;
        _clock = clock;
        _idle = idle;
        _hold = hold;
    }

    private readonly Dictionary<string, (string Baseline, string Craft, string Contract, string Text)> _instructions = new(StringComparer.Ordinal);

    private readonly object _instructionGate = new();

    public string Instruct(IAgentDomain domain)
    {
        string baseline = domain.Instructions;
        string craft = _prompts.ForDomain(domain.Key);
        string contract = domain.OutputContract;

        lock (_instructionGate)
        {
            if (_instructions.TryGetValue(domain.Key, out var held)
                && string.Equals(held.Baseline, baseline, StringComparison.Ordinal)
                && string.Equals(held.Craft, craft, StringComparison.Ordinal)
                && string.Equals(held.Contract, contract, StringComparison.Ordinal))
            {
                return held.Text;
            }

            string text = AgentComposer.Instruct(baseline, craft, contract);

            if (_instructions.Count >= 32)
            {
                _instructions.Clear();
            }

            _instructions[domain.Key] = (baseline, craft, contract, text);

            return text;
        }
    }

    private string Body(IAgentDomain domain, AgentDomainCall call)
    {
        if (AgentRetries.Read(call.Arguments) is { Length: > 0 } retry)
        {
            return AgentComposer.Revision(retry);
        }

        return AgentComposer.Request(domain.ComposeRequest(call.Arguments), _directives.Closing);
    }

    public async ValueTask<AgentDomainRun?> RunAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        CancellationToken token,
        Action<DomainBeat>? beating = null)
    {
        using IDisposable lease = _hold(call.WorkId);
        AgentHandle? handle = await _resolve(domain, call.WorkId, call.ScopeId, token);

        if (handle is null)
        {
            beating?.Invoke(new DomainBeat(domain.Key, string.Empty, string.Empty)
            {
                Diagnostic = new(GenerationCause.ModelUnavailable) { Tool = domain.Key }
            });

            return null;
        }

        handle.Saved = false;

        ChatMessage message = new(ChatRole.User, Body(domain, call));

        handle.Submission.Shape(call.Schema);

        DomainReply reply = await ConverseAsync(handle, domain, injection, message, token, beating);

        if (GenerationDiagnostics.Finished(reply.Reason) is { } stopped)
        {
            beating?.Invoke(new DomainBeat(domain.Key, string.Empty, string.Empty)
            {
                Diagnostic = stopped with { Tool = domain.Key }
            });
        }

        _logger.LogDebug(
            "域 {DomainKey} 这一轮输入 {Input} token，其中命中缓存 {Cached} token",
            domain.Key,
            reply.InputTokens,
            reply.CachedTokens);

        await _save(handle, token);

        AgentReading? reading = handle.Submission.TryTake(out JsonElement submitted)
            ? new AgentReading(submitted, AgentOutputShape.Parsed)
            : AgentJson.Read(reply.Text);

        if (reading is not { } picked)
        {
            return null;
        }

        if (picked.Shape != AgentOutputShape.Parsed)
        {
            _logger.LogWarning(
                "域 {DomainKey} 这一轮的输出不是完整 JSON（{Shape}），已按原样尽量回收",
                domain.Key,
                picked.Shape);
        }

        return new AgentDomainRun(
            AgentJson.Clean(picked.Value),
            reply.InputTokens,
            reply.OutputTokens,
            handle.Budget)
        {
            Shape = picked.Shape
        };
    }

    public async ValueTask DiscardAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        int rounds,
        CancellationToken token)
    {
        using IDisposable lease = _hold(call.WorkId);
        AgentHandle? handle = await _resolve(domain, call.WorkId, call.ScopeId, token);

        if (handle is null
            || !handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history)
            || history is null)
        {
            return;
        }

        if (Opened(history, rounds) is not { } opened)
        {
            _logger.LogWarning(
                "域 {DomainKey} 的会话里凑不出这一轮的 {Rounds} 次请求，废稿摘不掉：{Count} 条",
                domain.Key,
                rounds + 1,
                history.Count);

            return;
        }

        handle.Saved = false;
        int dropped = history.Count - opened;

        history.RemoveRange(opened, dropped);

        AgentRepair.Mend(history, AgentRepairMode.Keep);

        handle.Session.SetInMemoryChatHistory(history);

        await _save(handle, token);

        _logger.LogDebug(
            "域 {DomainKey} 这一轮没有入账，摘掉了会话里这一轮的 {Dropped} 条消息",
            domain.Key,
            dropped);
    }

    private static int? Opened(IReadOnlyList<ChatMessage> history, int rounds)
    {
        List<int> inputs = [];

        for (int index = history.Count - 1; index >= 0 && inputs.Count <= rounds; index--)
        {
            if (history[index].Role == ChatRole.User && AgentFeedback.Read(history[index]) is null)
            {
                inputs.Add(index);
            }
        }

        return inputs.Count > rounds ? inputs[rounds] : null;
    }

    public async ValueTask ForgetAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        int rounds,
        CancellationToken token)
    {
        if (rounds <= 0)
        {
            return;
        }

        using IDisposable lease = _hold(call.WorkId);
        AgentHandle? handle = await _resolve(domain, call.WorkId, call.ScopeId, token);

        if (handle is null
            || !handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history)
            || history is null)
        {
            return;
        }

        if (Opened(history, rounds) is not { } request)
        {
            _logger.LogWarning("会话里的轮次不够摘掉 {Rounds} 轮废稿：{Count} 条", rounds, history.Count);

            return;
        }

        if (Opened(history, 0) is not { } settled)
        {
            return;
        }

        handle.Saved = false;
        history.RemoveRange(request + 1, settled - request);

        AgentRepair.Mend(history, AgentRepairMode.Keep);

        handle.Session.SetInMemoryChatHistory(history);

        await _save(handle, token);

        _logger.LogDebug("摘掉了域 {DomainKey} 会话里 {Rounds} 轮废稿", domain.Key, rounds);
    }

    private readonly record struct DomainReply(string Text, long InputTokens, long OutputTokens, long CachedTokens, string Reason);

    private async ValueTask<DomainReply> ConverseAsync(
        AgentHandle handle,
        IAgentDomain domain,
        AgentInjection injection,
        ChatMessage message,
        CancellationToken token,
        Action<DomainBeat>? beating)
    {
        handle.Injections?.Carry(handle.Session, injection);
        handle.Submission.Reset();

        if (await StreamDomainAsync(handle, domain, message, token, beating) is { } streamed)
        {
            return streamed;
        }

        _logger.LogWarning("域 {DomainKey} 的流式调用没起来，这一轮回退到非流式", domain.Key);

        handle.Injections?.Carry(handle.Session, injection);
        handle.Submission.Reset();

        AgentResponse response = await handle.Agent.RunAsync(message, handle.Session, null, token);

        return new DomainReply(
            response.Text,
            response.Usage?.InputTokenCount ?? 0,
            response.Usage?.OutputTokenCount ?? 0,
            response.Usage?.CachedInputTokenCount ?? 0,
            response.FinishReason?.Value ?? string.Empty);
    }

    private async ValueTask<DomainReply?> StreamDomainAsync(
        AgentHandle handle,
        IAgentDomain domain,
        ChatMessage message,
        CancellationToken token,
        Action<DomainBeat>? beating = null)
    {
        StringBuilder text = new();
        long input = 0;
        long output = 0;
        long cached = 0;
        bool produced = false;
        string reason = string.Empty;

        ModelIdlePolicy policy = _idle();

        await using AgentIdle idle = new(policy, _clock, quiet => beating?.Invoke(new DomainBeat(
            handle.SessionKey,
            string.Empty,
            Aside(_directives.Waiting(ModelIdlePolicy.Seconds(quiet), ModelIdlePolicy.Seconds(policy.Limit))))));

        await using IAsyncEnumerator<AgentResponseUpdate> updates = handle.Agent
            .RunStreamingAsync(message, handle.Session, null, token)
            .GetAsyncEnumerator(token);

        while (true)
        {
            try
            {
                if (!await updates.MoveNextAsync())
                {
                    break;
                }
            }
            catch (Exception error) when (ModelStallException.Find(error) is { } stalled
                && !token.IsCancellationRequested)
            {
                Stalled(handle, domain, stalled.Seconds, beating);

                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error) when (!produced && Answered(error))
            {
                _logger.LogWarning("域 {SessionKey} 的流式调用被端点明确拒绝，不再改走非流式重发，类型 {Type}",
                    handle.SessionKey, error.GetType().Name);

                throw;
            }
            catch (Exception error) when (!produced)
            {
                _logger.LogWarning("域 {SessionKey} 的流式调用一开始就失败，类型 {Type}",
                    handle.SessionKey, error.GetType().Name);

                return null;
            }

            idle.Touch();

            produced = true;

            AgentResponseUpdate update = updates.Current;

            if (update.FinishReason is { } finished)
            {
                reason = finished.Value;
            }

            if (update.Text is { Length: > 0 } chunk)
            {
                text.Append(chunk);
            }

            foreach (AIContent content in update.Contents)
            {
                switch (content)
                {
                    case UsageContent spent:
                        input = Math.Max(input, spent.Details.InputTokenCount ?? 0);
                        output += spent.Details.OutputTokenCount ?? 0;
                        cached = Math.Max(cached, spent.Details.CachedInputTokenCount ?? 0);

                        break;

                    case TextReasoningContent { Text.Length: > 0 } thinking when beating is not null:
                        beating(new DomainBeat(handle.SessionKey, string.Empty, thinking.Text));

                        break;
                }
            }
        }

        return new DomainReply(text.ToString(), input, output, cached, reason);
    }

    private void Stalled(AgentHandle handle, IAgentDomain domain, int seconds, Action<DomainBeat>? beating)
    {
        beating?.Invoke(new DomainBeat(handle.SessionKey, string.Empty, Aside(_directives.Stalled(seconds))));

        _logger.LogWarning("域 {DomainKey} 连续 {Seconds} 秒没有新输出，判定卡住并停下这一步", domain.Key, seconds);
    }

    private static string Aside(string notice)
    {
        return string.Concat("\n\n", notice);
    }

    private static bool Answered(Exception error)
    {
        for (Exception? walked = error; walked is not null; walked = walked.InnerException)
        {
            if (walked is System.Net.Http.HttpRequestException
                {
                    StatusCode: System.Net.HttpStatusCode.TooManyRequests
                        or System.Net.HttpStatusCode.Unauthorized
                        or System.Net.HttpStatusCode.Forbidden
                })
            {
                return true;
            }
        }

        return ModelFailover.IsThrottled(error);
    }
}
