using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed record AgentAttempt(AgentDomainCall Call, AgentReview Review, int Rounds)
{
    public bool Settled { get; init; }

    public int Asked { get; init; }
}

public static class AgentRewrites
{
    public static async ValueTask<AgentAttempt?> RunAsync(
        IAgentDomain domain,
        AgentPreparation prepared,
        IDomainHost host,
        Func<AgentDomainRun, ValueTask>? spent,
        Func<AgentAttempt, ValueTask>? settled,
        CancellationToken token,
        Action<DomainBeat>? beating = null,
        Action? wrote = null,
        IAgentDomainSource? domains = null,
        ILogger? logger = null,
        Action<AgentDomainCall>? landed = null)
    {
        foreach (AgentPreparation debt in prepared.Debts)
        {
            IAgentDomain target = Owner(domain, debt, domains, logger);

            AgentAttempt? owed = await Rounds(target, debt.Call, debt.Injection, host, spent, token, beating);

            if (owed is null || (!owed.Review.Passed && target.DiscardsOnFailedReview))
            {
                continue;
            }

            AgentDomainCall written = await target.WriteAsync(owed.Call, CancellationToken.None);

            if (written.Entries.Count > 0 && !written.Revises)
            {
                wrote?.Invoke();
            }

            if (settled is not null)
            {
                await settled(owed with { Call = written });
            }
        }

        return await Paged(domain, prepared, host, spent, token, beating, wrote, landed);
    }

    private static IAgentDomain Owner(
        IAgentDomain domain,
        AgentPreparation debt,
        IAgentDomainSource? domains,
        ILogger? logger)
    {
        if (string.Equals(debt.Call.DomainKey, domain.Key, StringComparison.Ordinal))
        {
            return domain;
        }

        if (domains?.Find(debt.Call.DomainKey) is { } found)
        {
            return found;
        }

        logger?.LogWarning(
            "前置调用指向的域 {DomainKey} 找不到，改用当前域 {Current} 执行",
            debt.Call.DomainKey,
            domain.Key);

        return domain;
    }

    private static async ValueTask<AgentAttempt?> Paged(
        IAgentDomain domain,
        AgentPreparation prepared,
        IDomainHost host,
        Func<AgentDomainRun, ValueTask>? spent,
        CancellationToken token,
        Action<DomainBeat>? beating,
        Action? wrote,
        Action<AgentDomainCall>? landed)
    {
        int asked = Math.Max(1, prepared.Call.Batch);
        int stride = Math.Max(1, domain.Stride);

        if (asked <= stride)
        {
            AgentAttempt? single = await Rounds(
                domain,
                prepared.Call,
                prepared.Injection,
                host,
                spent,
                token,
                beating);

            return single is null ? null : single with { Asked = asked };
        }

        List<AgentEntryRef> written = [];
        List<string> produced = [];
        List<AgentIssue> refused = [];
        AgentAttempt? last = null;
        long tokens = 0;

        for (int done = 0; done < asked; done += stride)
        {
            int count = Math.Min(stride, asked - done);

            AgentDomainCall sliced = prepared.Call with
            {
                Arguments = domain.Slice(prepared.Call.Arguments, count, produced),
                Batch = count
            };

            AgentAttempt? attempt = await Rounds(
                domain,
                sliced,
                prepared.Injection,
                host,
                spent,
                token,
                beating);

            if (attempt is null)
            {
                break;
            }

            if (!attempt.Review.Passed && domain.DiscardsOnFailedReview)
            {
                foreach (AgentIssue issue in attempt.Review.Issues)
                {
                    if (!refused.Contains(issue))
                    {
                        refused.Add(issue);
                    }
                }

                tokens += attempt.Call.Tokens;
                last ??= attempt with { Call = attempt.Call with { Entries = [] } };

                continue;
            }

            AgentDomainCall saved = await domain.WriteAsync(attempt.Call, CancellationToken.None);

            wrote?.Invoke();
            landed?.Invoke(saved);

            tokens += saved.Tokens;
            written.AddRange(saved.Entries);

            foreach (AgentEntryRef entry in saved.Entries)
            {
                produced.Add(entry.Title);
            }

            last = attempt with { Call = saved };

            if (saved.Entries.Count == 0)
            {
                break;
            }
        }

        return last is null
            ? null
            : last with
            {
                Call = last.Call with { Entries = written, Tokens = tokens },
                Review = Merged(last.Review, refused),
                Settled = true,
                Asked = asked
            };
    }

    private static AgentReview Merged(AgentReview review, IReadOnlyList<AgentIssue> refused)
    {
        if (refused.Count == 0)
        {
            return review;
        }

        List<AgentIssue> issues = [.. review.Issues];

        foreach (AgentIssue issue in refused)
        {
            if (!issues.Contains(issue))
            {
                issues.Add(issue);
            }
        }

        return new AgentReview(review.Passed, issues);
    }

    private static ValueTask Abandoned(
        IAgentDomain domain,
        AgentDomainCall call,
        IDomainHost host,
        int rounds,
        CancellationToken token)
    {
        return domain.DiscardsOnFailedReview
            ? host.DiscardAsync(domain, call, rounds, token)
            : host.ForgetAsync(domain, call, rounds, token);
    }

    private static async ValueTask<AgentAttempt?> Rounds(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        IDomainHost host,
        Func<AgentDomainRun, ValueTask>? spent,
        CancellationToken token,
        Action<DomainBeat>? beating = null)
    {
        AgentDomainCall asked = call;
        AgentAttempt? last = null;

        for (int round = 0; round <= domain.Retries; round++)
        {
            AgentDomainRun? run = await host.RunAsync(domain, asked, injection, token, beating);

            if (run is null)
            {
                return last;
            }

            if (spent is not null)
            {
                await spent(run);
            }

            AgentDomainCall produced = call with
            {
                Generated = Merged(last?.Call.Generated, run.Generated),
                Shape = run.Shape,
                Tokens = run.Tokens
            };

            AgentReview review = await domain.ReviewAsync(produced, token);

            last = new AgentAttempt(produced, review, round);

            if (review.Passed)
            {
                await host.ForgetAsync(domain, call, round, token);

                return last;
            }

            if (round == domain.Retries)
            {
                await Abandoned(domain, call, host, round, token);

                return last;
            }

            if (await domain.RetryAsync(produced, review, token) is not { Length: > 0 } prompt)
            {
                await Abandoned(domain, call, host, round, token);

                return last;
            }

            asked = call with { Arguments = AgentRetries.Pack(prompt) };
        }

        return last;
    }

    public static JsonElement Merged(JsonElement? earlier, JsonElement current)
    {
        if (earlier is not { ValueKind: JsonValueKind.Object } kept)
        {
            return current;
        }

        if (current.ValueKind != JsonValueKind.Object)
        {
            return Filled(kept) ? kept : current;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach (JsonProperty property in current.EnumerateObject())
            {
                writer.WritePropertyName(property.Name);

                if (Filled(property.Value)
                    || !kept.TryGetProperty(property.Name, out JsonElement standing)
                    || !Filled(standing))
                {
                    property.Value.WriteTo(writer);
                }
                else
                {
                    standing.WriteTo(writer);
                }
            }

            foreach (JsonProperty property in kept.EnumerateObject())
            {
                if (current.TryGetProperty(property.Name, out _))
                {
                    continue;
                }

                writer.WritePropertyName(property.Name);

                property.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static bool Filled(JsonElement value)
    {
        return AgentArguments.Filled(value);
    }
}
