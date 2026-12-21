using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSlotReviewTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ABatchThatReusesAnIndexFailsReviewAndNamesTheIndexAndTheSlots()
    {
        using WorksFixture fixture = new();

        AgentDomainCall prepared = await ChaptersAsync(fixture);
        AgentReview review = await ReviewAsync(fixture, prepared, 1, 2, 2, 2);

        Assert.False(review.Passed);

        AgentIssue repeated = Assert.Single(review.Issues, issue => issue.RuleKey == WorkLedgerRules.SlotRepeated);

        Assert.Equal(AgentIssueSeverity.Error, repeated.Severity);
        Assert.Equal("2", repeated.Arguments[0]);
        Assert.Equal(
            WorkSlotPlan.Join(WorkInjection.Slots(prepared.Arguments).Select(slot => slot.Index)),
            repeated.Arguments[1]);
    }

    [Fact]
    public async Task AnIndexOutsideTheSlotsOnlyWarnsSoTheMatchedEntriesStillLand()
    {
        using WorksFixture fixture = new();

        AgentDomainCall prepared = await ChaptersAsync(fixture);
        AgentReview review = await ReviewAsync(fixture, prepared, 1, 99);

        Assert.True(review.Passed, string.Join(" / ", review.Issues.Select(issue => issue.RuleKey)));

        AgentIssue unknown = Assert.Single(review.Issues, issue => issue.RuleKey == WorkLedgerRules.SlotUnknown);

        Assert.Equal(AgentIssueSeverity.Warning, unknown.Severity);
        Assert.Equal("99", unknown.Arguments[0]);
    }

    [Fact]
    public async Task OneEntryPerSlotRaisesNoSlotIssueAtAll()
    {
        using WorksFixture fixture = new();

        AgentDomainCall prepared = await ChaptersAsync(fixture);
        AgentReview review = await ReviewAsync(fixture, prepared, 1, 2, 3);

        Assert.DoesNotContain(
            review.Issues,
            issue => issue.RuleKey is WorkLedgerRules.SlotRepeated or WorkLedgerRules.SlotUnknown);
    }

    [Fact]
    public async Task TheRetryForARepeatedIndexTellsTheModelWhichIndexesItMayUse()
    {
        using WorksFixture fixture = new();

        AgentDomainCall prepared = await ChaptersAsync(fixture);
        AgentReview review = await ReviewAsync(fixture, prepared, 1, 1);

        string asked = fixture.Rewrite.Refill(review);

        Assert.NotEqual(string.Empty, asked);
        Assert.Contains("（1）", asked, StringComparison.Ordinal);
        Assert.Contains(
            WorkSlotPlan.Join(WorkInjection.Slots(prepared.Arguments).Select(slot => slot.Index)),
            asked,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ARepeatedIndexIsNeverBoundToASlotEvenOnce()
    {
        IReadOnlyList<WorkSlot> slots =
        [
            new WorkSlot(1, 245, string.Empty, string.Empty),
            new WorkSlot(2, 246, string.Empty, string.Empty),
            new WorkSlot(3, 247, string.Empty, string.Empty)
        ];

        WorkSlotPlan plan = WorkSlotPlan.Of([1, 2, 2, 2, 7], slots);

        Assert.False(plan.Clean);
        Assert.Equal([2], plan.Repeated);
        Assert.Equal([7], plan.Unknown);
        Assert.Equal([1], plan.Bound.Keys);
        Assert.Equal(245, plan.Bound[1].ChapterNumber);
    }

    private static async Task<AgentDomainCall> ChaptersAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        await fixture.AllocateAsync(work.Id, 20, Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        using JsonDocument arguments = JsonDocument.Parse(
            "{\"" + WorkArguments.Query + "\":\"排章节\",\"" + WorkArguments.Proceed + "\":true}");

        return (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ChapterKey)
            {
                ScopeId = volume.Id,
                Arguments = arguments.RootElement.Clone(),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;
    }

    private static async Task<AgentReview> ReviewAsync(
        WorksFixture fixture,
        AgentDomainCall prepared,
        params int[] indexes)
    {
        JsonArray entries = [];
        int title = 0;

        foreach (int index in indexes)
        {
            entries.Add(Chapter(index, "章名" + ++title));
        }

        using JsonDocument generated = JsonDocument.Parse(new JsonObject { ["entries"] = entries }.ToJsonString());

        return await fixture.Domain(WorkDomains.ChapterKey).ReviewAsync(
            prepared with { Generated = generated.RootElement.Clone() },
            Token);
    }

    private static JsonObject Chapter(int index, string title)
    {
        JsonObject entry = new() { ["index"] = index, ["title"] = title };

        foreach (WorkFieldRow row in WorkFields.Filled(WorkDomains.ChapterKey, WorkFieldFill.Generated))
        {
            entry[row.Key] = Sample(row, title);
        }

        return entry;
    }

    private static JsonNode Sample(WorkFieldRow row, string title)
    {
        return row.Kind switch
        {
            WorkFieldKind.Number => JsonValue.Create(1),
            WorkFieldKind.Reference when row.Multiple => new JsonArray(),
            WorkFieldKind.Reference => JsonValue.Create(string.Empty),
            WorkFieldKind.Choice => JsonValue.Create(row.Choices.Count > 0 ? row.Choices[0].Key : title),
            WorkFieldKind.Table => new JsonArray(Row(row.Children, title)),
            _ => JsonValue.Create(title + row.Key)
        };
    }

    private static JsonObject Row(IReadOnlyList<WorkFieldRow> children, string title)
    {
        JsonObject row = [];

        foreach (WorkFieldRow child in children)
        {
            row[child.Key] = child.Kind switch
            {
                WorkFieldKind.Reference when child.Multiple => new JsonArray(JsonValue.Create("示例")),
                _ => Sample(child, title)
            };
        }

        return row;
    }
}
