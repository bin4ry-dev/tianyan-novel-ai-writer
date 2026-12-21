using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksDedupTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEntryThatRepeatsAnExistingSiblingNameIsFlagged()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        JsonObject character = new() { ["title"] = "林昭" };

        AgentIssue issue = Assert.Single(Run(fixture, work.Id, WorkDomains.CharacterKey, character));

        Assert.Equal(WorkLedgerRules.SiblingDuplicate, issue.RuleKey);
    }

    [Fact]
    public async Task TwoEntriesInTheSameBatchSharingANameAreFlagged()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        JsonObject batch = new()
        {
            ["entries"] = new JsonArray(
                new JsonObject { ["title"] = "甲" },
                new JsonObject { ["title"] = "甲" })
        };

        AgentIssue issue = Assert.Single(Run(fixture, work.Id, WorkDomains.CharacterKey, batch));

        Assert.Equal(WorkLedgerRules.SiblingDuplicate, issue.RuleKey);
    }

    [Fact]
    public async Task DistinctNamesAreClean()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        JsonObject character = new() { ["title"] = "沈砚" };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.CharacterKey, character));
    }

    [Fact]
    public async Task ReSavingTheSameEntryIsNotFlaggedAgainstItself()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry self = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        JsonObject character = new() { ["title"] = "林昭" };
        JsonObject arguments = new() { [WorkArguments.Entry] = self.Id };

        Assert.Empty(Run(fixture, work.Id, WorkDomains.CharacterKey, character, arguments));
    }

    [Fact]
    public async Task ABracketAnnotationIsStrippedBeforeComparing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        JsonObject character = new() { ["title"] = "林昭（主角）" };

        Assert.Single(Run(fixture, work.Id, WorkDomains.CharacterKey, character));
    }

    [Fact]
    public async Task AnEntryThatMirrorsAnExistingSiblingByContentIsFlaggedEvenWithADifferentName()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        const string identity = "出身寒门自幼习剑拜入青云门下苦修十载剑法大成名动一方";
        const string personality = "沉默寡言外冷内热重情重义心志坚定不改初衷遇强则强愈挫愈勇";

        await IndexedCharacterAsync(fixture, work.Id, "沈青山", identity, personality);

        JsonObject twin = new()
        {
            ["title"] = "另有其名",
            ["Identity"] = identity,
            ["Personality"] = personality
        };

        AgentIssue issue = Assert.Single(
            await RunVectorAsync(fixture, work.Id, WorkDomains.CharacterKey, twin));

        Assert.Equal(WorkLedgerRules.SiblingDuplicate, issue.RuleKey);
    }

    [Fact]
    public async Task ContentThatSharesNoGroundWithSiblingsStaysClean()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await IndexedCharacterAsync(
            fixture,
            work.Id,
            "沈青山",
            "出身寒门自幼习剑拜入青云门下苦修十载剑法大成名动一方",
            "沉默寡言外冷内热重情重义心志坚定不改初衷遇强则强愈挫愈勇");

        JsonObject merchant = new()
        {
            ["title"] = "周半城",
            ["Identity"] = "行商富贾远近闻名囤积居奇操控米价",
            ["Personality"] = "圆滑逐利见风使舵唯利是图"
        };

        Assert.Empty(await RunVectorAsync(fixture, work.Id, WorkDomains.CharacterKey, merchant));
    }

    private static async Task<string> IndexedCharacterAsync(
        WorksFixture fixture,
        string workId,
        string title,
        string identity,
        string personality)
    {
        string category = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.CharacterKey,
            null,
            category,
            Token))!;

        Dictionary<string, JsonElement> fields = new(System.StringComparer.Ordinal)
        {
            ["Identity"] = WorkPlaceholders.Word(identity),
            ["Personality"] = WorkPlaceholders.Word(personality)
        };

        await fixture.Entries.WriteAsync(workId, WorkDomains.CharacterKey, entry.Id, fields, title, category, Token);
        await fixture.EntityVectors.IndexAsync(workId, WorkDomains.CharacterKey, entry.Id, Token);

        return entry.Id;
    }

    private static async Task<IReadOnlyList<AgentIssue>> RunVectorAsync(
        WorksFixture fixture,
        string workId,
        string domainKey,
        JsonNode generated,
        JsonNode? arguments = null)
    {
        WorkDedup dedup = new(WorkDomains.Find(domainKey)!, fixture.Storage, fixture.EntityVectors);

        AgentDomainCall call = new(workId, domainKey) { Generated = Element(generated) };

        if (arguments is not null)
        {
            call = call with { Arguments = Element(arguments) };
        }

        return await dedup.VectorAsync(call, Token);
    }

    private static IReadOnlyList<AgentIssue> Run(
        WorksFixture fixture,
        string workId,
        string domainKey,
        JsonNode generated,
        JsonNode? arguments = null)
    {
        WorkDedup dedup = new(WorkDomains.Find(domainKey)!, fixture.Storage, fixture.EntityVectors);

        AgentDomainCall call = new(workId, domainKey) { Generated = Element(generated) };

        if (arguments is not null)
        {
            call = call with { Arguments = Element(arguments) };
        }

        return dedup.Run(call);
    }

    private static JsonElement Element(JsonNode node)
    {
        using JsonDocument document = JsonDocument.Parse(node.ToJsonString());

        return document.RootElement.Clone();
    }
}
