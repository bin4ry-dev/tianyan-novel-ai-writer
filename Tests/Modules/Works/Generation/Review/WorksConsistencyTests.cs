using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksConsistencyTests
{
    private const string Hero = "Character-0001";

    private const string Rival = "Character-0002";

    private const string Third = "Character-0003";

    private const int Now = 10;

    [Fact]
    public void EveryConsistencyRuleIsReachedByTheChangesItWasWrittenFor()
    {
        (string Partition, WorkLedgerEntry[] Rows, WorkLedgerEntry[] Before)[] cases =
        [
            (WorkLedger.ForeshadowingsKey, [Row(Now, ("Foreshadow", "Plot-0001"), (WorkLedger.ActionField, WorkLedger.Setup))],
                [Row(1, ("Foreshadow", "Plot-0001"), (WorkLedger.ActionField, WorkLedger.Reveal))]),
            (WorkLedger.ForeshadowingsKey, [Row(Now, ("Foreshadow", "Plot-0002"), (WorkLedger.ActionField, WorkLedger.Reveal))], []),
            (WorkLedger.ConflictsKey, [Row(Now, ("Conflict", "Plot-0003"), ("Status", "Active"))],
                [Row(1, ("Conflict", "Plot-0003"), ("Status", "Climax"))]),
            (WorkLedger.CharacterStatesKey, [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.RelationsField, Trust(Rival, 40)))], []),
            (WorkLedger.CharacterStatesKey, [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, "乙"))],
                [Row(1, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, "甲"))]),
            (WorkLedger.CharacterStatesKey, [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LostAbilitiesField, new[] { "飞行" }))], []),
            (WorkLedger.CharacterPlacesKey,
                [
                    Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.ToField, "Place-0001")),
                    Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.FromField, "Place-0002"), (WorkLedger.ToField, "Place-0003"))
                ],
                []),
            (WorkLedger.PropsKey, [Row(Now, ("Prop", "Prop-0001"), (WorkLedger.FromField, Rival), (WorkLedger.ToField, Third))],
                [Row(1, ("Prop", "Prop-0001"), (WorkLedger.ToField, Hero))]),
            (WorkLedger.CharacterStatesKey, [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.RelationsField, Trust(Rival, 5, -5)))], []),
            (WorkLedger.PledgesKey, [Row(Now, ("Pledge", "Pledge-0001"), ("Status", "Broken"))],
                [Row(1, ("Pledge", "Pledge-0001"), ("Status", "Fulfilled"))]),
            (WorkLedger.DeadlinesKey, [Row(Now, ("Deadline", "Deadline-0001"), ("Status", "Active"))], []),
            (WorkLedger.DeadlinesKey, [Row(Now, ("Deadline", "Deadline-0002"), ("Status", "Active"))],
                [Row(1, ("Deadline", "Deadline-0002"), ("Status", "Met"), (WorkLedger.DueField, 5))]),
            (WorkLedger.SecretsKey, [Row(Now, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { Hero }))],
                [Row(1, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { Hero }), ("Status", "Hidden"))]),
            (WorkLedger.SecretsKey, [Row(Now, ("Secret", "Secret-0002"), ("Status", "Hidden"))],
                [Row(1, ("Secret", "Secret-0002"), ("Status", "Revealed"))])
        ];

        HashSet<string> reached = new(StringComparer.Ordinal);

        foreach ((string partition, WorkLedgerEntry[] rows, WorkLedgerEntry[] before) in cases)
        {
            reached.UnionWith(Keys(Judge(partition, rows, before)));
        }

        Assert.Equal(
            WorkLedgerRules.Consistency.Select(rule => rule.Key).Order(StringComparer.Ordinal),
            reached.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(WorkLedger.ConflictsKey, "Conflict", "Resolved", "Active", WorkLedgerRules.ConflictBackward)]
    [InlineData(WorkLedger.ConflictsKey, "Conflict", "Climax", "Pending", WorkLedgerRules.ConflictBackward)]
    [InlineData(WorkLedger.SecretsKey, "Secret", "Revealed", "Hidden", WorkLedgerRules.SecretStatusBackward)]
    [InlineData(WorkLedger.PledgesKey, "Pledge", "Fulfilled", "Broken", WorkLedgerRules.PledgeStatusBackward)]
    [InlineData(WorkLedger.PledgesKey, "Pledge", "Broken", "Fulfilled", WorkLedgerRules.PledgeStatusBackward)]
    [InlineData(WorkLedger.PledgesKey, "Pledge", "Broken", "Active", WorkLedgerRules.PledgeStatusBackward)]
    [InlineData(WorkLedger.DeadlinesKey, "Deadline", "Met", "Missed", WorkLedgerRules.DeadlineStatusBackward)]
    [InlineData(WorkLedger.DeadlinesKey, "Deadline", "Missed", "Active", WorkLedgerRules.DeadlineStatusBackward)]
    public void ASettledOutcomeCannotBeChangedAndAnOpenOneCannotStepBack(
        string partition,
        string anchor,
        string was,
        string now,
        string rule)
    {
        string field = WorkLedger.Ladder(partition)!.Key;

        IReadOnlyList<AgentIssue> issues = Judge(
            partition,
            [Row(Now, (anchor, "X-0001"), (field, now), (WorkLedger.DueField, 9))],
            [Row(1, (anchor, "X-0001"), (field, was), (WorkLedger.DueField, 9))]);

        AgentIssue issue = Assert.Single(issues, found => found.RuleKey == rule);

        Assert.Equal(AgentIssueSeverity.Error, issue.Severity);
        Assert.Equal(["X-0001", was, now], issue.Arguments);
    }

    [Theory]
    [InlineData(WorkLedger.ConflictsKey, "Conflict", "Pending", "Climax")]
    [InlineData(WorkLedger.ConflictsKey, "Conflict", "Active", "Resolved")]
    [InlineData(WorkLedger.SecretsKey, "Secret", "Hidden", "Revealed")]
    [InlineData(WorkLedger.PledgesKey, "Pledge", "Active", "Broken")]
    [InlineData(WorkLedger.DeadlinesKey, "Deadline", "Active", "Missed")]
    [InlineData(WorkLedger.ConflictsKey, "Conflict", "Resolved", "Resolved")]
    public void MovingForwardOrRestatingTheSameOutcomeIsFine(string partition, string anchor, string was, string now)
    {
        string field = WorkLedger.Ladder(partition)!.Key;

        Assert.Empty(Judge(
            partition,
            [Row(Now, (anchor, "X-0001"), (field, now), (WorkLedger.DueField, 9))],
            [Row(1, (anchor, "X-0001"), (field, was), (WorkLedger.DueField, 9))]));
    }

    [Fact]
    public void AStepBackInsideOneChapterIsCaughtEvenWithNothingBeforeIt()
    {
        IReadOnlyList<AgentIssue> issues = Judge(
            WorkLedger.ConflictsKey,
            [
                Row(Now, ("Conflict", "Plot-0001"), ("Status", "Active")),
                Row(Now, ("Conflict", "Plot-0001"), ("Status", "Pending"))
            ],
            []);

        Assert.Equal(["Plot-0001", "Active", "Pending"], Assert.Single(issues).Arguments);
    }

    [Fact]
    public void TheBaselineIsTheFoldedStateSoAnEventOnlyRowNeverHidesTheOutcome()
    {
        IReadOnlyList<AgentIssue> issues = Judge(
            WorkLedger.ConflictsKey,
            [Row(Now, ("Conflict", "Plot-0001"), ("Status", "Active"))],
            [
                Row(1, ("Conflict", "Plot-0001"), ("Status", "Resolved")),
                Row(2, ("Conflict", "Plot-0001"), ("Event", "余波"))
            ]);

        Assert.Equal(WorkLedgerRules.ConflictBackward, Assert.Single(issues).RuleKey);
    }

    [Fact]
    public void ALevelThatChangesNeedsACauseButAFirstOrRepeatedLevelDoesNot()
    {
        WorkLedgerEntry[] before = [Row(1, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, "甲"))];

        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Rival), (WorkLedger.LevelField, "甲"))],
            before));
        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, " 甲 "))],
            before));
        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, "乙"), (WorkLedger.KeyEventField, "比试落败"))],
            before));
        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, "乙"), (WorkLedger.CausedByField, "升职"))],
            before));

        AgentIssue issue = Assert.Single(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LevelField, "乙"))],
            before));

        Assert.Equal(WorkLedgerRules.LevelChangedWithoutEvent, issue.RuleKey);
        Assert.Equal(AgentIssueSeverity.Warning, issue.Severity);
        Assert.Equal([Hero, "甲", "乙"], issue.Arguments);
    }

    [Fact]
    public void OnlyANewlyLostAbilityAsksForACauseAndALossRegainedEarlierCountsAgain()
    {
        WorkLedgerEntry[] before =
        [
            Row(1, (WorkLedger.CharacterField, Hero), (WorkLedger.LostAbilitiesField, new[] { "飞行" }), (WorkLedger.KeyEventField, "重伤")),
            Row(2, (WorkLedger.CharacterField, Hero), (WorkLedger.LostAbilitiesField, new[] { "职位" }), (WorkLedger.KeyEventField, "被裁")),
            Row(3, (WorkLedger.CharacterField, Hero), (WorkLedger.GainedAbilitiesField, new[] { "职位" }))
        ];

        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LostAbilitiesField, new[] { "飞行" }))],
            before));

        AgentIssue issue = Assert.Single(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LostAbilitiesField, new[] { "飞行", "职位" }))],
            before));

        Assert.Equal(WorkLedgerRules.AbilityLostWithoutEvent, issue.RuleKey);
        Assert.Equal([Hero, "职位"], issue.Arguments);
        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.LostAbilitiesField, new[] { "职位" }), (WorkLedger.CausedByField, "再次被裁"))],
            before));
    }

    [Fact]
    public void TrustIsJudgedOnTheNetChangeOfTheWholeChapterAndAZeroIsNeitherWay()
    {
        AgentIssue tooLarge = Assert.Single(Judge(
            WorkLedger.CharacterStatesKey,
            [
                Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.RelationsField, Trust(Rival, 20))),
                Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.RelationsField, Trust(Rival, 20)))
            ],
            []));

        Assert.Equal(WorkLedgerRules.TrustDeltaTooLarge, tooLarge.RuleKey);
        Assert.Equal(Hero, tooLarge.Arguments[0]);
        Assert.Equal(Rival, tooLarge.Arguments[1]);

        Assert.Empty(Judge(
            WorkLedger.CharacterStatesKey,
            [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.RelationsField, Trust(Rival, 0, -5)))],
            []));

        Assert.Equal(
            [WorkLedgerRules.RelationContradiction],
            Keys(Judge(
                WorkLedger.CharacterStatesKey,
                [Row(Now, (WorkLedger.CharacterField, Hero), (WorkLedger.RelationsField, Trust(Rival, 40, -40)))],
                [])));
    }

    [Fact]
    public void APropIsFollowedHandToHandInsideOneChapterAndADropLeavesNoHolderToContradict()
    {
        WorkLedgerEntry[] before = [Row(1, ("Prop", "Prop-0001"), (WorkLedger.ToField, Hero))];

        Assert.Empty(Judge(
            WorkLedger.PropsKey,
            [
                Row(Now, ("Prop", "Prop-0001"), (WorkLedger.FromField, Hero), (WorkLedger.ToField, Rival)),
                Row(Now, ("Prop", "Prop-0001"), (WorkLedger.FromField, Rival), (WorkLedger.ToField, Third))
            ],
            before));

        Assert.Empty(Judge(
            WorkLedger.PropsKey,
            [
                Row(Now, ("Prop", "Prop-0001"), (WorkLedger.FromField, Hero), ("Status", "遗落")),
                Row(Now, ("Prop", "Prop-0001"), (WorkLedger.FromField, Third), (WorkLedger.ToField, Rival))
            ],
            before));

        AgentIssue issue = Assert.Single(Judge(
            WorkLedger.PropsKey,
            [Row(Now, ("Prop", "Prop-0001"), (WorkLedger.FromField, Rival), (WorkLedger.ToField, Third))],
            before));

        Assert.Equal(["Prop-0001", Hero, Rival], issue.Arguments);
    }

    [Fact]
    public void AKnowerIsRepeatedAgainstEveryoneWhoEverLearnedTheSecretNotJustTheLastChapter()
    {
        WorkLedgerEntry[] before =
        [
            Row(1, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { Hero }), ("Status", "Hidden")),
            Row(5, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { Rival }))
        ];

        AgentIssue issue = Assert.Single(Judge(
            WorkLedger.SecretsKey,
            [Row(Now, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { Hero, Third }))],
            before));

        Assert.Equal(WorkLedgerRules.SecretKnowerRepeated, issue.RuleKey);
        Assert.Equal(AgentIssueSeverity.Notice, issue.Severity);
        Assert.Equal([Hero, "Secret-0001"], issue.Arguments);
    }

    [Fact]
    public void AnOpenDeadlineWithoutADueChapterIsFlaggedOnceAndAKnownDueOrASettledOneIsNot()
    {
        Assert.Single(Judge(
            WorkLedger.DeadlinesKey,
            [
                Row(Now, ("Deadline", "Deadline-0001"), ("Status", "Active")),
                Row(Now, ("Deadline", "Deadline-0001"), ("Trigger", "城门关闭"))
            ],
            []));

        Assert.Empty(Judge(
            WorkLedger.DeadlinesKey,
            [Row(Now, ("Deadline", "Deadline-0001"), ("Trigger", "城门关闭"))],
            [Row(1, ("Deadline", "Deadline-0001"), ("Status", "Active"), (WorkLedger.DueField, 30))]));

        Assert.Empty(Judge(
            WorkLedger.DeadlinesKey,
            [Row(Now, ("Deadline", "Deadline-0001"), ("Status", "Missed"))],
            []));
    }

    [Fact]
    public void ARevealWithoutAnySetupOnTheLedgerOnlyWarnsAndAPrerequisiteSetupCountsAsPlanted()
    {
        WorkLedgerEntry reveal = Row(Now, ("Foreshadow", "Plot-0002"), (WorkLedger.ActionField, WorkLedger.Reveal));

        AgentIssue issue = Assert.Single(Judge(WorkLedger.ForeshadowingsKey, [reveal], []));

        Assert.Equal(WorkLedgerRules.ForeshadowRevealBeforeSetup, issue.RuleKey);
        Assert.Equal(AgentIssueSeverity.Warning, issue.Severity);

        Assert.Empty(Judge(
            WorkLedger.ForeshadowingsKey,
            [reveal],
            [Row(3, ("Foreshadow", "Plot-0001"), (WorkLedger.ActionField, WorkLedger.Setup))],
            plotId => plotId == "Plot-0002" ? ["Plot-0001"] : []));

        Assert.Empty(Judge(
            WorkLedger.ForeshadowingsKey,
            [Row(Now, ("Foreshadow", "Plot-0001"), (WorkLedger.ActionField, WorkLedger.Setup)), reveal],
            [],
            plotId => plotId == "Plot-0002" ? ["Plot-0001"] : []));

        Assert.Empty(Judge(
            WorkLedger.ForeshadowingsKey,
            [reveal],
            [Row(3, ("Foreshadow", "Plot-0002"), (WorkLedger.ActionField, WorkLedger.Setup))]));
    }

    [Fact]
    public void ARowThatOnlyCarriesTheSystemCellsIsNotADeclarationAndIsNeverJudged()
    {
        Assert.Empty(Judge(
            WorkLedger.DeadlinesKey,
            [
                Row(
                    Now,
                    ("Deadline", "Deadline-0001"),
                    (WorkLedger.OverdueField, WorkLedger.Late),
                    (WorkLedger.ImportanceField, nameof(WorkLedgerImportance.Important)))
            ],
            []));
    }

    private static IReadOnlyList<AgentIssue> Judge(
        string partition,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlyList<WorkLedgerEntry> before,
        Func<string, IReadOnlyList<string>>? prerequisites = null)
    {
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = new(StringComparer.Ordinal)
        {
            [partition] = before
        };

        return WorkConsistency.Check(
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal) { [partition] = rows },
            WorkLedgerStore.Upto(trail, Chapter(Now)),
            prerequisites ?? (_ => []));
    }

    private static IReadOnlyList<string> Keys(IReadOnlyList<AgentIssue> issues)
    {
        return [.. issues.Select(issue => issue.RuleKey)];
    }

    private static string Chapter(int number)
    {
        return WorkIdentity.Compose(WorkDomains.ChapterKey, number);
    }

    private static WorkLedgerEntry Row(int chapter, params (string Key, object Value)[] cells)
    {
        WorkLedgerEntry entry = new() { Chapter = Chapter(chapter) };

        foreach ((string key, object value) in cells)
        {
            entry.Fields[key] = value switch
            {
                int number => WorkPlaceholders.Number(number),
                string[] words => WorkPlaceholders.Words(words),
                JsonElement element => element,
                _ => WorkPlaceholders.Word(value.ToString()!)
            };
        }

        return entry;
    }

    private static JsonElement Trust(string target, params int[] deltas)
    {
        string body = string.Join(
            ",",
            deltas.Select(delta => "{\"" + WorkLedger.TargetField + "\":\"" + target + "\",\""
                + WorkLedger.TrustDeltaField + "\":" + delta + "}"));

        using JsonDocument document = JsonDocument.Parse("[" + body + "]");

        return document.RootElement.Clone();
    }
}
