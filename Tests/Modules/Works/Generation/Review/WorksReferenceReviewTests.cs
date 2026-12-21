using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferenceReviewTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReferenceToAMissingEntityIsFlagged()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        JsonObject faction = new() { ["title"] = "黑风寨", ["Leader"] = "查无此人" };

        IReadOnlyList<AgentIssue> issues = Run(fixture, work.Id, WorkDomains.FactionKey, faction);

        Assert.Contains(issues, issue => issue.RuleKey == WorkLedgerRules.ReferenceDangling);
    }

    [Fact]
    public async Task AReferenceByRealIdResolves()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry leader = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        JsonObject faction = new() { ["title"] = "黑风寨", ["Leader"] = leader.Id };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.FactionKey, faction));
    }

    [Fact]
    public async Task AReferenceByRealNameResolves()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        JsonObject faction = new() { ["title"] = "黑风寨", ["Leader"] = "林昭" };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.FactionKey, faction));
    }

    [Fact]
    public async Task AnIndexPlaceholderInASameDomainReferenceResolves()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        JsonObject one = new() { ["title"] = "甲", ["Relations"] = new JsonArray() };
        JsonObject two = new()
        {
            ["title"] = "乙",
            ["Relations"] = new JsonArray(new JsonObject
            {
                ["Target"] = "#1",
                ["Type"] = "师兄",
                ["Emotion"] = "信任",
                ["Note"] = "同门"
            })
        };

        JsonObject batch = new() { ["entries"] = new JsonArray(one, two) };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.CharacterKey, batch));
    }

    [Fact]
    public async Task ASameBatchNameInASelfReferenceResolves()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        JsonObject one = new() { ["title"] = "甲", ["Relations"] = new JsonArray() };
        JsonObject two = new()
        {
            ["title"] = "乙",
            ["Relations"] = new JsonArray(new JsonObject
            {
                ["Target"] = "甲",
                ["Type"] = "师兄",
                ["Emotion"] = "信任",
                ["Note"] = "同门"
            })
        };

        JsonObject batch = new() { ["entries"] = new JsonArray(one, two) };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.CharacterKey, batch));
    }

    [Fact]
    public async Task OnlyTheDanglingValueInAMultiReferenceIsFlagged()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry real = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        JsonObject faction = new()
        {
            ["title"] = "黑风寨",
            ["CoreMembers"] = new JsonArray(real.Id, "鬼影")
        };

        IReadOnlyList<AgentIssue> issues = Run(fixture, work.Id, WorkDomains.FactionKey, faction);

        AgentIssue issue = Assert.Single(issues);

        Assert.Equal(WorkLedgerRules.ReferenceDangling, issue.RuleKey);
        Assert.Contains("鬼影", issue.Arguments);
    }

    [Fact]
    public async Task ACleanEntryWithoutDanglingReferencesYieldsNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        JsonObject world = new() { ["title"] = "灵脉体系", ["HardRules"] = "只升不降" };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.WorldKey, world));
    }

    [Fact]
    public async Task AnAmbiguousNameIsFlaggedInsteadOfSilentlyResolved()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");
        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        JsonObject faction = new() { ["title"] = "黑风寨", ["Leader"] = "林昭" };

        AgentIssue issue = Assert.Single(Run(fixture, work.Id, WorkDomains.FactionKey, faction));

        Assert.Equal(WorkLedgerRules.ReferenceAmbiguous, issue.RuleKey);
        Assert.Contains("林昭", issue.Arguments);
    }

    private static IReadOnlyList<AgentIssue> Run(
        WorksFixture fixture,
        string workId,
        string domainKey,
        JsonNode generated)
    {
        WorkReferenceReview review = new(WorkDomains.Find(domainKey)!, new WorkReferenceCanon(fixture.Storage));

        return review.Run(new AgentDomainCall(workId, domainKey) { Generated = Element(generated) });
    }

    private static JsonElement Element(JsonNode node)
    {
        using JsonDocument document = JsonDocument.Parse(node.ToJsonString());

        return document.RootElement.Clone();
    }
}
