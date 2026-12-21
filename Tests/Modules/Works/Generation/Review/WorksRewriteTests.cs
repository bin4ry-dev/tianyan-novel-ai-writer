using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRewriteTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void APassingReviewAsksForNothing()
    {
        using WorksFixture fixture = new();

        Assert.Equal(string.Empty, fixture.Rewrite.Ask(AgentReview.Clean, true));

        Assert.Equal(
            string.Empty,
            fixture.Rewrite.Ask(
                new AgentReview(
                    true,
                    [WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭", "角色状态")]),
                true));
    }

    [Fact]
    public void TheFeedbackIsThreeBlocksAndNamesTheRulesThatFailed()
    {
        using WorksFixture fixture = new();

        string asked = fixture.Rewrite.Ask(
            new AgentReview(
                false,
                [
                    WorkLedgerRules.Issue(WorkLedgerRules.ChangesUnknownEntity, "Faction-0404"),
                    WorkLedgerRules.Issue(WorkLedgerRules.ConflictBackward, "Conflict-0001", "climax", "active")
                ]),
            true);

        Assert.Contains(WorkLedgerRules.ChangesUnknownEntity, asked, StringComparison.Ordinal);
        Assert.Contains("Faction-0404", asked, StringComparison.Ordinal);
        Assert.Contains(WorkLedgerRules.ConflictBackward, asked, StringComparison.Ordinal);

        WorkSchemaRewrite words = fixture.Schemas.Rewrite;

        Assert.Contains(words.Preamble!, asked, StringComparison.Ordinal);
        Assert.Contains(words.Issues!, asked, StringComparison.Ordinal);
        Assert.Contains(words.Baseline!, asked, StringComparison.Ordinal);
        Assert.Contains(words.Contract!, asked, StringComparison.Ordinal);
    }

    [Fact]
    public void AtMostFiveProblemsGoBackSoTheFeedbackNeverOutgrowsTheTask()
    {
        using WorksFixture fixture = new();

        List<AgentIssue> issues =
        [
            .. Enumerable
                .Range(1, WorkLedgerThresholds.RewriteIssues + 4)
                .Select(number => WorkLedgerRules.Issue(
                    WorkLedgerRules.ChangesUnknownEntity,
                    "Faction-" + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)))
        ];

        string asked = fixture.Rewrite.Ask(new AgentReview(false, issues), true);

        Assert.Equal(
            WorkLedgerThresholds.RewriteIssues,
            asked.Split('\n').Count(line => line.TrimStart().StartsWith("- ", StringComparison.Ordinal)));

        Assert.DoesNotContain("Faction-0009", asked, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheChangesGoAgainWhenTheProseItselfWasFine()
    {
        using WorksFixture fixture = new();

        AgentReview ledgerOnly = new(
            false,
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesUnknownEntity, "Faction-0404")]);

        Assert.False(WorkRewrite.Prose(ledgerOnly));
        Assert.Contains(
            fixture.Schemas.Rewrite.ChangesOnly!,
            fixture.Rewrite.Ask(ledgerOnly, true),
            StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnparsedRoundAsksForTheProseAndTheChangesTogetherBecauseNothingWasKept()
    {
        using WorksFixture fixture = new();

        AgentReview broken = new(
            false,
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesShapeBroken)]);

        Assert.False(WorkRewrite.Prose(broken));

        string asked = fixture.Rewrite.Ask(broken, false);

        Assert.Contains(fixture.Schemas.Rewrite.Whole!, asked, StringComparison.Ordinal);
        Assert.DoesNotContain(fixture.Schemas.Rewrite.ChangesOnly!, asked, StringComparison.Ordinal);
        Assert.Contains(fixture.Schemas.Rewrite.Contract!, asked, StringComparison.Ordinal);

        string carried = fixture.Rewrite.Ask(broken, true);

        Assert.Contains(fixture.Schemas.Rewrite.ChangesOnly!, carried, StringComparison.Ordinal);
        Assert.DoesNotContain(fixture.Schemas.Rewrite.Whole!, carried, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnparsedFirstRoundNeverAsksTheModelToLeaveTheProseEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall loose = new(work.Id, WorkDomains.ManuscriptKey)
        {
            ScopeId = chapter.Id,
            Generated = Json("\"只是一段裸文本\"")
        };

        AgentReview review = await agent.ReviewAsync(loose, Token);

        Assert.False(review.Passed);
        Assert.Equal(WorkLedgerRules.ChangesShapeBroken, Assert.Single(review.Issues).RuleKey);

        string asked = await agent.RetryAsync(loose, review, Token);

        Assert.Contains(fixture.Schemas.Rewrite.Whole!, asked, StringComparison.Ordinal);
        Assert.DoesNotContain(fixture.Schemas.Rewrite.ChangesOnly!, asked, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWholeChapterGoesAgainWhenTheProseItselfIsTheProblem()
    {
        using WorksFixture fixture = new();

        foreach (string ruleKey in new[]
        {
            WorkLedgerRules.WordCountOff,
            WorkLedgerRules.ParagraphRepeated,
            WorkLedgerRules.HalvesRepeated,
            WorkLedgerRules.ProseRefused
        })
        {
            AgentReview review = new(false, [WorkLedgerRules.Issue(ruleKey, "甲", "乙")]);

            Assert.True(WorkRewrite.Prose(review), ruleKey);
            Assert.DoesNotContain(
                fixture.Schemas.Rewrite.ChangesOnly!,
                fixture.Rewrite.Ask(review, true),
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                fixture.Schemas.Rewrite.Whole!,
                fixture.Rewrite.Ask(review, false),
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ProseRewritesPolishRepolishesAndEveryStructuredDomainRefillsMissingFields()
    {
        using WorksFixture fixture = new();

        Assert.Equal(WorkLedgerThresholds.RewriteRounds, fixture.Domain(WorkDomains.ManuscriptKey).Retries);
        Assert.Equal(WorkLedgerThresholds.PolishRounds, fixture.Domain(WorkDomains.PolishKey).Retries);

        Assert.All(
            WorkAgentDomains.Keys.Where(key => !WorkDomains.WritesProse(key)),
            key => Assert.Equal(WorkLedgerThresholds.StructuredRounds, fixture.Domain(key).Retries));
    }

    [Fact]
    public void AnOutputThatNeverParsedAsksForAWholeJsonAgainInsteadOfNamingFields()
    {
        using WorksFixture fixture = new();

        string asked = fixture.Rewrite.Refill(new AgentReview(
            false,
            [WorkLedgerRules.Issue(WorkLedgerRules.OutputShapeBroken, "拆书笔记")]));

        Assert.Equal(fixture.Schemas.Rewrite.Reshape, asked);
        Assert.NotEqual(string.Empty, asked);

        Assert.DoesNotContain(fixture.Schemas.Rewrite.Refill!, asked, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFieldsStillComeBackNamedOneByOne()
    {
        using WorksFixture fixture = new();

        string asked = fixture.Rewrite.Refill(new AgentReview(
            false,
            [WorkLedgerRules.Issue(WorkLedgerRules.FieldsMissing, "Keywords、PlotStructure")]));

        Assert.Contains(fixture.Schemas.Rewrite.Refill!, asked, StringComparison.Ordinal);
        Assert.Contains("Keywords", asked, StringComparison.Ordinal);
        Assert.Contains("PlotStructure", asked, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRulesThatDemandAWholeRewriteAreExactlyTheSixProseOnes()
    {
        Assert.Equal(
            [
                WorkLedgerRules.WordCountOff,
                WorkLedgerRules.ProseEmpty,
                WorkLedgerRules.ParagraphRepeated,
                WorkLedgerRules.HalvesRepeated,
                WorkLedgerRules.OpeningRepeated,
                WorkLedgerRules.ProseRefused
            ],
            WorkLedgerRules.All.Where(rule => rule.Rewrites).Select(rule => rule.Key));
    }

    [Fact]
    public async Task AChangesOnlyRetryKeepsTheProseSoTheModelNeverCopiesItBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);
        const string prose = "剑光过后，山门只剩雪。他在雪里站了很久，才想起该走了。";

        AgentDomainCall first = new(work.Id, WorkDomains.ManuscriptKey)
        {
            ScopeId = chapter.Id,
            Generated = Produced(prose, "\"FactionStates\":[{\"Faction\":\"Faction-0404\",\"Status\":\"覆灭\"}]")
        };

        AgentReview one = await agent.ReviewAsync(first, Token);

        Assert.False(one.Passed);
        Assert.False(WorkRewrite.Prose(one));

        string asked = await agent.RetryAsync(first, one, Token);

        Assert.Contains(fixture.Schemas.Rewrite.ChangesOnly!, asked, StringComparison.Ordinal);

        AgentDomainCall second = new(work.Id, WorkDomains.ManuscriptKey)
        {
            ScopeId = chapter.Id,
            Generated = Produced(
                string.Empty,
                $"\"CharacterStates\":[{{\"Character\":\"{character.Id}\",\"Level\":\"筑基\"}}]")
        };

        AgentReview two = await agent.ReviewAsync(second, Token);

        Assert.True(two.Passed, string.Join(" / ", two.Issues.Select(issue => issue.RuleKey)));

        await agent.WriteAsync(fixture.Stamped(second), Token);

        Assert.Equal(prose, await fixture.Manuscript.ReadAsync(work.Id, chapter.Id, Token));
        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(work.Id, chapter.Id));

        WorkLedgerEntry stored = Assert.Single(
            fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History);

        Assert.Equal(character.Id, WorkLedgerStore.Text(stored, "Character"));
    }

    private static JsonElement Produced(string prose, string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All
                .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        using JsonDocument document = JsonDocument.Parse(
            "{\"text\":" + JsonSerializer.Serialize(prose) + ",\"changes\":{" + body + "," + filled + "}}");

        return document.RootElement.Clone();
    }

    private static JsonElement Json(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }
}
