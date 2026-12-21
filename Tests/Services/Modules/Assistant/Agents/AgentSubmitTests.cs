using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentSubmitTests
{
    private const string WorkId = "Work-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static AgentDomainCall Call(SampleDomain domain)
    {
        return new AgentDomainCall(WorkId, domain.Key)
        {
            Arguments = Json("{\"" + WorkSchemasQuery + "\":\"铺一条\"}")
        };
    }

    private const string WorkSchemasQuery = "query";

    private static JsonElement Json(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }

    [Fact]
    public async Task TheSubmitToolArgumentsBecomeTheGeneratedResultNotTheClosingText()
    {
        SampleDomain domain = new() { ResultViaTool = true };

        using AgentsFixture agents = new(domain);

        agents.Scripted
            .Calling("c1", GenerationTools.Submit, new Dictionary<string, object?> { ["title"] = "交稿标题" })
            .Turn()
            .Says("done");

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.Equal(JsonValueKind.Object, run!.Generated.ValueKind);
        Assert.True(run.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("交稿标题", title.GetString());
    }

    [Fact]
    public async Task AModelThatSkipsTheSubmitToolStillFallsBackToParsingItsText()
    {
        SampleDomain domain = new() { ResultViaTool = true };

        using AgentsFixture agents = new(domain);

        agents.Scripted.Says("{\"title\":\"文本回退\"}");

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.True(run!.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("文本回退", title.GetString());
    }

    [Fact]
    public async Task AReadBeforeSubmitIsNotMistakenForTheResult()
    {
        SampleDomain domain = new() { ResultViaTool = true };

        using AgentsFixture agents = new(domain);

        agents.Scripted
            .Calling("c1", GenerationTools.List, new Dictionary<string, object?> { ["domainKey"] = domain.Key })
            .Turn()
            .Calling("c2", GenerationTools.Submit, new Dictionary<string, object?> { ["title"] = "读后交稿" })
            .Turn()
            .Says("done");

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.True(run!.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("读后交稿", title.GetString());
    }

    [Fact]
    public async Task ADomainThatDoesNotSubmitViaToolKeepsReadingItsTextAsBefore()
    {
        SampleDomain domain = new() { ResultViaTool = false };

        using AgentsFixture agents = new(domain);

        agents.Scripted.Says("{\"title\":\"旧路径\"}");

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.True(run!.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("旧路径", title.GetString());
    }

    [Fact]
    public async Task ADomainThatCannotStreamStillLandsThroughTheNonStreamingFallback()
    {
        SampleDomain domain = new() { ResultViaTool = false };

        using AgentsFixture agents = new(domain);

        agents.Scripted.FailStreamingTimes = 1;
        agents.Scripted.Says("{\"title\":\"回退也能写\"}").Reports(100, 20);

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.True(run!.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("回退也能写", title.GetString());
        Assert.Equal(100, run.InputTokens);
        Assert.Equal(20, run.OutputTokens);
    }

    [Fact]
    public async Task AFailedToolRoundRetriesAndStillLandsACleanResult()
    {
        SampleDomain domain = new() { ResultViaTool = true, Retries = 1 };

        domain.Verdicts.Enqueue(new AgentReview(false, []));
        domain.Verdicts.Enqueue(AgentReview.Clean);

        using AgentsFixture agents = new(domain);

        agents.Scripted
            .Calling("r0r", GenerationTools.List, new Dictionary<string, object?> { ["domainKey"] = domain.Key })
            .Turn()
            .Calling("r0s", GenerationTools.Submit, new Dictionary<string, object?> { ["title"] = "草稿A" })
            .Turn()
            .Calling("r1s", GenerationTools.Submit, new Dictionary<string, object?> { ["title"] = "终稿B" })
            .Turn();

        AgentDomainCall call = Call(domain);

        AgentAttempt? attempt = await AgentRewrites.RunAsync(
            domain,
            new AgentPreparation(call),
            agents.Group,
            null,
            null,
            Token);

        Assert.NotNull(attempt);
        Assert.True(attempt!.Review.Passed);
        Assert.True(attempt.Call.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("终稿B", title.GetString());
        Assert.Equal(3, agents.Scripted.Calls);

        string saved = agents.Sessions.Raw(WorkId, domain.Key, null) ?? string.Empty;

        Assert.Empty(Orphans(saved));
    }

    [Fact]
    public async Task SubmittingEndsTheRoundWithoutAskingTheModelForAClosingLine()
    {
        SampleDomain domain = new() { ResultViaTool = true };

        using AgentsFixture agents = new(domain);

        agents.Scripted
            .Calling("c1", GenerationTools.Submit, new Dictionary<string, object?> { ["title"] = "一次交稿" })
            .Turn();

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.True(run!.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("一次交稿", title.GetString());
        Assert.Equal(1, agents.Scripted.Calls);

        string saved = agents.Sessions.Raw(WorkId, domain.Key, null) ?? string.Empty;

        Assert.Empty(Orphans(saved));
        Assert.Empty(Unanswered(saved));
    }

    [Fact]
    public async Task ASubmitFollowedByAnotherCallInTheSameReplyLetsThatCallFinishFirst()
    {
        SampleDomain domain = new() { ResultViaTool = true };

        using AgentsFixture agents = new(domain);

        agents.Scripted
            .Calling("c1", GenerationTools.Submit, new Dictionary<string, object?> { ["title"] = "先交" })
            .Calling("c2", GenerationTools.List, new Dictionary<string, object?> { ["domainKey"] = domain.Key })
            .Turn()
            .Says("done");

        AgentDomainRun? run = await agents.Group.RunDomainAsync(domain, Call(domain), AgentInjection.None, Token);

        Assert.NotNull(run);
        Assert.True(run!.Generated.TryGetProperty("title", out JsonElement title));
        Assert.Equal("先交", title.GetString());
        Assert.Equal(2, agents.Scripted.Calls);

        string saved = agents.Sessions.Raw(WorkId, domain.Key, null) ?? string.Empty;

        Assert.Empty(Unanswered(saved));
    }

    private static IReadOnlyList<string> Unanswered(string session)
    {
        if (session.Length == 0)
        {
            return [];
        }

        HashSet<string> calls = new(System.StringComparer.Ordinal);
        HashSet<string> results = new(System.StringComparer.Ordinal);

        using JsonDocument document = JsonDocument.Parse(session);

        Walk(document.RootElement, calls, results);

        calls.ExceptWith(results);

        return [.. calls];
    }

    private static IReadOnlyList<string> Orphans(string session)
    {
        if (session.Length == 0)
        {
            return [];
        }

        HashSet<string> calls = new(System.StringComparer.Ordinal);
        HashSet<string> results = new(System.StringComparer.Ordinal);

        using JsonDocument document = JsonDocument.Parse(session);

        Walk(document.RootElement, calls, results);

        results.ExceptWith(calls);

        return [.. results];
    }

    private static void Walk(JsonElement node, HashSet<string> calls, HashSet<string> results)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                string kind = node.TryGetProperty("$type", out JsonElement type) && type.ValueKind == JsonValueKind.String
                    ? type.GetString() ?? string.Empty
                    : string.Empty;

                if (kind is "functionCall" or "functionResult"
                    && node.TryGetProperty("callId", out JsonElement id)
                    && id.ValueKind == JsonValueKind.String
                    && id.GetString() is { Length: > 0 } callId)
                {
                    (kind == "functionCall" ? calls : results).Add(callId);
                }

                foreach (JsonProperty property in node.EnumerateObject())
                {
                    Walk(property.Value, calls, results);
                }

                break;

            case JsonValueKind.Array:
                foreach (JsonElement item in node.EnumerateArray())
                {
                    Walk(item, calls, results);
                }

                break;
        }
    }
}
