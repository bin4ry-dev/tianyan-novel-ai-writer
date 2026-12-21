using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksLedgerTests
{
    private static IEnumerable<WorkLedgerField> Fields =>
        WorkLedger.All.SelectMany(row => row.Fields);

    private static IEnumerable<WorkLedgerField> Children =>
        Fields.SelectMany(cell => cell.Children);

    [Fact]
    public void TheLedgerCarriesTwelvePartitionsAndTheirKeysAreAsciiAndUnique()
    {
        Assert.Equal(12, WorkLedger.All.Count);
        Assert.Equal(12, WorkLedger.Keys.Distinct(StringComparer.Ordinal).Count());

        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            Assert.True(row.Key.All(char.IsAsciiLetter), row.Key);
            Assert.False(string.IsNullOrWhiteSpace(row.Name), row.Key);
            Assert.NotEmpty(row.Fields);
        }

        Assert.NotNull(WorkLedger.Find(WorkLedger.TimelineKey));
        Assert.Null(WorkLedger.Find("Nope"));
        Assert.False(WorkLedger.Declares("Nope"));
    }

    [Fact]
    public void EveryPartitionShapeIsWorkedOutOnceAndHandedOutAgain()
    {
        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            Assert.Same(WorkLedger.References(row.Key), WorkLedger.References(row.Key));
            Assert.Same(WorkLedger.Plain(row.Key), WorkLedger.Plain(row.Key));

            Assert.Equal(
                row.Fields.Where(field => field.Kind == WorkLedgerFieldKind.Reference)
                    .Concat(row.Fields.SelectMany(field => field.Children)
                        .Where(child => child.Kind == WorkLedgerFieldKind.Reference))
                    .Select(field => field.Key)
                    .Order(StringComparer.Ordinal),
                WorkLedger.References(row.Key).Select(field => field.Key).Order(StringComparer.Ordinal));

            Assert.Equal(
                row.Fields
                    .FirstOrDefault(field => field is
                    {
                        Kind: WorkLedgerFieldKind.Reference,
                        Required: true,
                        Multiple: false
                    })
                    ?.Key,
                WorkLedger.Anchor(row.Key));

            Assert.Equal(
                row.Fields.FirstOrDefault(field => field.Kind == WorkLedgerFieldKind.Choice
                    && field.Key != WorkLedger.ImportanceField),
                WorkLedger.Ladder(row.Key));
        }

        Assert.Empty(WorkLedger.References("Nope"));
        Assert.Empty(WorkLedger.Plain("Nope"));
        Assert.Null(WorkLedger.Anchor("Nope"));
        Assert.Null(WorkLedger.Ladder("Nope"));
    }

    [Fact]
    public void EveryPartitionEndsOnTheSameThreeFixedFields()
    {
        Assert.Equal(
            [WorkLedger.ImportanceField, WorkLedger.CausedByField, WorkLedger.KeyEventField],
            WorkLedger.Fixed.Select(field => field.Key));

        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            Assert.Equal(
                WorkLedger.Fixed.Select(field => field.Key),
                row.Fields.TakeLast(WorkLedger.Fixed.Count).Select(field => field.Key));
        }

        Assert.Equal(
            [.. Enum.GetNames<WorkLedgerImportance>()],
            WorkLedger.Fixed[0].Values);
    }

    [Fact]
    public void TheMergeModeIsATableCellAndAllThreeAreInUse()
    {
        Assert.Equal(
            5,
            WorkLedger.All.Count(row => row.Merge == WorkLedgerMerge.Accumulate));
        Assert.Equal(2, WorkLedger.All.Count(row => row.Merge == WorkLedgerMerge.Replace));
        Assert.Equal(5, WorkLedger.All.Count(row => row.Merge == WorkLedgerMerge.Mixed));
    }

    [Fact]
    public void OnlyTheTimelineHoldsASingleEntryPerChapter()
    {
        WorkLedgerRow single = Assert.Single(WorkLedger.All, row => row.Single);

        Assert.Equal(WorkLedger.TimelineKey, single.Key);
    }

    [Fact]
    public void EveryReferencePointsAtARegisteredDomainOrAtTheRegistry()
    {
        foreach (WorkLedgerField field in Fields.Concat(Children))
        {
            if (field.Kind != WorkLedgerFieldKind.Reference)
            {
                Assert.Null(field.ReferenceKey);
                Assert.False(field.Appendable, field.Key);

                continue;
            }

            Assert.NotNull(field.ReferenceKey);

            bool known = WorkDomains.Find(field.ReferenceKey) is not null
                || WorkLedger.IsRegistry(field.ReferenceKey);

            Assert.True(known, field.ReferenceKey);
        }
    }

    [Fact]
    public void OnlyTheThreeDesignedKindsAndTheFourTrackedKindsMayBeAppendedTo()
    {
        string[] appendable =
        [
            .. WorkLedger.Keys
                .SelectMany(WorkLedger.References)
                .Where(field => field.Appendable)
                .Select(field => field.ReferenceKey!)
                .Distinct(StringComparer.Ordinal)
        ];

        Assert.Equal(
            [
                WorkDomains.CharacterKey,
                WorkDomains.PlaceKey,
                WorkDomains.FactionKey,
                WorkLedger.PropKind,
                WorkLedger.SecretKind,
                WorkLedger.PledgeKind,
                WorkLedger.DeadlineKind
            ],
            appendable);
    }

    [Fact]
    public void EveryAppendableFieldNamesTheGridItTakesTheDisplayNameFrom()
    {
        foreach (string key in WorkLedger.Keys)
        {
            WorkLedgerRow row = WorkLedger.Find(key)!;

            foreach (WorkLedgerField field in WorkLedger.References(key).Where(field => field.Appendable))
            {
                Assert.NotNull(field.NameKey);
                Assert.Contains(
                    row.Fields,
                    carried => carried.Key == field.NameKey
                        && carried.Kind == WorkLedgerFieldKind.Text);
            }
        }
    }

    [Fact]
    public void EveryDesignedKindAppendsIntoADraftThatPointsBackAtItsDomain()
    {
        foreach (string domainKey in new[]
        {
            WorkDomains.CharacterKey,
            WorkDomains.FactionKey,
            WorkDomains.PlaceKey
        })
        {
            string kind = Assert.IsType<string>(WorkLedger.Draft(domainKey));

            Assert.True(WorkLedger.IsRegistry(kind), kind);
            Assert.True(WorkLedger.IsDrafted(kind), kind);
            Assert.Equal(domainKey, WorkLedger.Designed(kind));
            Assert.Equal(kind, WorkLedger.Storing(domainKey));
        }

        Assert.Null(WorkLedger.Draft(WorkDomains.PlotKey));
        Assert.Null(WorkLedger.Designed(WorkLedger.PropKind));
        Assert.False(WorkLedger.IsDrafted(WorkLedger.PropKind));
        Assert.Equal(WorkLedger.PropKind, WorkLedger.Storing(WorkLedger.PropKind));
        Assert.Null(WorkLedger.Storing(WorkDomains.PlotKey));
    }

    [Fact]
    public void TheRegistryKnowsSevenKindsAndEachCarriesADisplayName()
    {
        Assert.Equal(
            [
                WorkLedger.PropKind,
                WorkLedger.SecretKind,
                WorkLedger.PledgeKind,
                WorkLedger.DeadlineKind,
                WorkLedger.DraftCharacterKind,
                WorkLedger.DraftFactionKind,
                WorkLedger.DraftPlaceKind
            ],
            WorkLedger.EntityKinds);

        Assert.All(WorkLedger.Entities, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        Assert.All(WorkLedger.EntityKinds, kind => Assert.True(kind.All(char.IsAsciiLetter), kind));

        Assert.False(WorkLedger.IsRegistry(WorkDomains.CharacterKey));
        Assert.Null(WorkLedger.Entity("Nope"));
    }

    [Fact]
    public void TheLedgerStaysOutOfTheDomainTableAndTheFieldTable()
    {
        foreach (string key in WorkLedger.Keys.Concat(WorkLedger.EntityKinds))
        {
            Assert.Null(WorkDomains.Find(key));
            Assert.Empty(WorkFields.For(key));
            Assert.False(SheetPages.Opens(key), key);
        }
    }

    [Fact]
    public void TheChangesSchemaCarriesAllTwelvePartitionsAndRequiresEveryOne()
    {
        JsonElement schema = WorkChanges.Schema;

        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());

        Assert.Equal(
            WorkLedger.Keys,
            schema.GetProperty("properties").EnumerateObject().Select(property => property.Name));

        Assert.Equal(
            WorkLedger.Keys,
            schema.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public void ElevenPartitionsComeOutAsArraysAndTheTimelineComesOutAsAnObject()
    {
        JsonElement properties = WorkChanges.Schema.GetProperty("properties");

        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            JsonElement node = properties.GetProperty(row.Key);

            if (row.Single)
            {
                Assert.Equal("object", node.GetProperty("type").GetString());

                continue;
            }

            Assert.Equal("array", node.GetProperty("type").GetString());
            Assert.Equal("object", node.GetProperty("items").GetProperty("type").GetString());
        }

        Assert.Equal(
            11,
            WorkLedger.All.Count(row => !row.Single));
    }

    [Fact]
    public void EveryEntryInTheSchemaMatchesThePartitionTableFieldForField()
    {
        JsonElement properties = WorkChanges.Schema.GetProperty("properties");

        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            JsonElement node = properties.GetProperty(row.Key);
            JsonElement entry = row.Single ? node : node.GetProperty("items");

            Assert.Equal(
                row.Fields.Select(field => field.Key),
                entry.GetProperty("properties").EnumerateObject().Select(property => property.Name));

            Assert.Equal(
                row.Fields.Select(field => field.Key),
                entry.GetProperty("required").EnumerateArray().Select(value => value.GetString()));

            foreach (WorkLedgerField field in row.Fields)
            {
                JsonElement shape = entry.GetProperty("properties").GetProperty(field.Key);

                if (field.Kind == WorkLedgerFieldKind.Table || field.Multiple)
                {
                    Assert.Equal("array", shape.GetProperty("type").GetString());

                    continue;
                }

                Assert.Equal(
                    field.Kind == WorkLedgerFieldKind.Number ? "integer" : "string",
                    shape.GetProperty("type").GetString());

                if (field.Values.Count > 0)
                {
                    Assert.Equal(
                        field.Values,
                        shape.GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
                }
            }
        }
    }

    [Fact]
    public void TheConsistencyRulesCoverNineFamiliesAndEveryRuleRendersItsOwnSentence()
    {
        Assert.Equal(9, WorkLedgerRules.Families.Count);
        Assert.Equal(14, WorkLedgerRules.Consistency.Count);
        Assert.Equal(13, WorkLedgerRules.Allocation.Count);
        Assert.Equal(21, WorkLedgerRules.Packaging.Count);
        Assert.Equal(20, WorkLedgerRules.Prose.Count);
        Assert.Equal(3, WorkLedgerRules.Registry.Count);
        Assert.Equal(4, WorkLedgerRules.Fields.Count);
        Assert.Equal(6, WorkLedgerRules.Reference.Count);
        Assert.Single(WorkLedgerRules.Duplicate);
        Assert.Equal(82, WorkLedgerRules.All.Count);
        Assert.Equal(
            WorkLedgerRules.All.Count,
            WorkLedgerRules.All.Select(rule => rule.Key).Distinct(StringComparer.Ordinal).Count());

        foreach (WorkLedgerRule rule in WorkLedgerRules.All)
        {
            AgentIssue issue = WorkLedgerRules.Issue(rule.Key, "甲", "乙", "丙", "丁");

            Assert.Equal(rule.Severity, issue.Severity);
            Assert.Equal(AgentIssueState.Open, issue.State);

            string sentence = WorkLedgerRules.Message(issue);

            Assert.False(string.IsNullOrWhiteSpace(sentence), rule.Key);
            Assert.NotEqual(rule.Key, sentence);
        }
    }

    [Fact]
    public void TheReferenceRulesOnlyWarnAndNeverPullTheEntryIntoARewriteRound()
    {
        foreach (WorkLedgerRule rule in WorkLedgerRules.Reference)
        {
            Assert.Equal(AgentIssueSeverity.Warning, rule.Severity);
            Assert.False(rule.Rewrites, rule.Key);
            Assert.False(rule.Blocking, rule.Key);
            Assert.False(WorkLedgerRules.Rewrites(rule.Key), rule.Key);
        }
    }

    [Fact]
    public void OnlyTheDeclaredStructuralBlockersBlockAndTheRestAreWarningsOrNotices()
    {
        Assert.Equal(
            [
                WorkLedgerRules.PlotBudgetConflict,
                WorkLedgerRules.AllocationNoPlots,
                WorkLedgerRules.AllocationCycle,
                WorkLedgerRules.AllocationChapterMismatch,
                WorkLedgerRules.FrameChanged,
                WorkLedgerRules.PackagePlotUnplaced
            ],
            WorkLedgerRules.All.Where(rule => rule.Blocking).Select(rule => rule.Key));

        Assert.True(WorkLedgerRules.Blocks(WorkLedgerRules.AllocationCycle));
        Assert.False(WorkLedgerRules.Blocks(WorkLedgerRules.AllocationEmptyVolume));
        Assert.False(WorkLedgerRules.Blocks("Nope"));

        Assert.Equal(
            AgentIssueSeverity.Notice,
            WorkLedgerRules.Find(WorkLedgerRules.SecretKnowerRepeated)!.Severity);
    }

    [Fact]
    public void EveryRuleAlwaysRunsAndNoneOfThemCarriesASwitchOrAGenre()
    {
        Assert.Null(typeof(WorkLedgerRule).GetProperty("Switchable"));
        Assert.Null(typeof(WorkLedgerRule).GetProperty("Default"));
        Assert.Null(typeof(WorkLedgerRules).GetProperty("Switches"));
        Assert.Null(typeof(WorkLedgerRules).GetMethod("Enabled"));
        Assert.Null(typeof(WorkLedgerRules).GetMethod("Defaults"));
        Assert.Null(typeof(WorkLedgerWords).GetMethod("Powered"));
        Assert.Null(typeof(WorkLedgerRules).Assembly.GetType("TY.Modules.Works.WorkSwitches"));
    }

    [Fact]
    public void ARuleWhoseFixLiesInAnEarlierChapterOnlyWarnsAndTheContradictionsStillFail()
    {
        Assert.Equal(
            AgentIssueSeverity.Warning,
            WorkLedgerRules.Find(WorkLedgerRules.ForeshadowRevealBeforeSetup)!.Severity);
        Assert.Equal(
            AgentIssueSeverity.Warning,
            WorkLedgerRules.Find(WorkLedgerRules.LevelChangedWithoutEvent)!.Severity);

        foreach (string backward in new[]
        {
            WorkLedgerRules.ConflictBackward,
            WorkLedgerRules.ForeshadowRepeatedSetup,
            WorkLedgerRules.SecretStatusBackward,
            WorkLedgerRules.PledgeStatusBackward,
            WorkLedgerRules.DeadlineStatusBackward
        })
        {
            Assert.Equal(AgentIssueSeverity.Error, WorkLedgerRules.Find(backward)!.Severity);
        }
    }

    [Fact]
    public void EveryStatusLadderNamesTheOutcomesThatSettleItAndTheyIncludeItsClosingOnes()
    {
        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            if (WorkLedger.Ladder(partition.Key) is not { } ladder || ladder.Key == WorkLedger.OverdueField)
            {
                continue;
            }

            Assert.NotEmpty(ladder.Final);
            Assert.All(ladder.Final, value => Assert.Contains(value, ladder.Values));
            Assert.All(ladder.Closing, value => Assert.Contains(value, ladder.Final));
        }

        Assert.Equal(["Fulfilled", "Broken"], WorkLedger.Ladder(WorkLedger.PledgesKey)!.Final);
        Assert.Equal(["Met", "Missed"], WorkLedger.Ladder(WorkLedger.DeadlinesKey)!.Final);
        Assert.Equal(["Revealed"], WorkLedger.Ladder(WorkLedger.SecretsKey)!.Final);
    }

    [Fact]
    public void TheThresholdsAreTheOnesTheLedgerDocumentNames()
    {
        Assert.Equal(3, WorkLedgerThresholds.CriticalPerChapter);
        Assert.Equal(30, WorkLedgerThresholds.TrustDeltaPerChapter);
        Assert.Equal(5, WorkLedgerThresholds.MissedReportVolumes);

        Assert.Equal(0.4, WorkLedgerThresholds.OpeningRepeat, 3);
        Assert.Equal(0.6, WorkLedgerThresholds.ParagraphRepeat, 3);
        Assert.Equal(0.5, WorkLedgerThresholds.HalfRepeat, 3);

        Assert.True(WorkLedgerThresholds.WordCountFloor < 1);
        Assert.True(WorkLedgerThresholds.WordCountCeiling > 1);
    }

    [Fact]
    public void TheRecallAndFirstSightQuotasAreOpenAndTheRendererCapsByTheirSum()
    {
        Assert.Equal(2, WorkLedgerThresholds.RecallForeshadowChapters);
        Assert.Equal(1, WorkLedgerThresholds.RecallCharacterChapters);
        Assert.Equal(2, WorkLedgerThresholds.RecallGeneralChapters);
        Assert.Equal(5, WorkLedgerThresholds.RecallChapters);
        Assert.Equal(500, WorkLedgerThresholds.RecallExcerpt);
        Assert.Equal(3, WorkLedgerThresholds.FirstSightEntries);
        Assert.Equal(500, WorkLedgerThresholds.FirstSightExcerpt);

        Assert.False(WorkRecallQuota.Table.Idle);
        Assert.Equal(WorkLedgerThresholds.RecallChapters, WorkRecallQuota.Table.Total);
        Assert.Equal(WorkLedgerThresholds.FirstSightEntries, WorkRecallQuota.Table.Sightings);
    }

    [Fact]
    public void TheImportanceKeywordsAreOneSetWithNoWordInBothTiers()
    {
        Assert.Equal(45, WorkLedgerWords.Critical.Count);
        Assert.Equal(119, WorkLedgerWords.Important.Count);

        Assert.Empty(WorkLedgerWords.Critical.Intersect(WorkLedgerWords.Important, StringComparer.Ordinal));

        Assert.Equal(
            WorkLedgerWords.Critical.Count,
            WorkLedgerWords.Critical.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            WorkLedgerWords.Important.Count,
            WorkLedgerWords.Important.Distinct(StringComparer.Ordinal).Count());

        Assert.Equal(WorkLedgerImportance.Critical, WorkLedgerWords.Weigh("在此陨落"));
        Assert.Equal(WorkLedgerImportance.Important, WorkLedgerWords.Weigh("突破筑基"));
        Assert.Equal(WorkLedgerImportance.Normal, WorkLedgerWords.Weigh("喝了一碗汤"));
        Assert.Equal(WorkLedgerImportance.Normal, WorkLedgerWords.Weigh(string.Empty));
    }

    [Fact]
    public void TheColourTableTellsBlackFromGoldAndSkipsWhatItDoesNotKnow()
    {
        Assert.NotEmpty(WorkLedgerWords.Colors);
        Assert.Equal(
            WorkLedgerWords.Colors.Count,
            WorkLedgerWords.Colors.Select(row => row.Tier).Distinct(StringComparer.Ordinal).Count());

        Assert.All(WorkLedgerWords.Colors, row => Assert.True(row.Tier.All(char.IsAsciiLetter), row.Tier));
        Assert.All(WorkLedgerWords.Colors, row => Assert.NotEmpty(row.Writings));

        Assert.NotEqual(WorkLedgerWords.Tier("一头金发"), WorkLedgerWords.Tier("一头黑发"));
        Assert.False(WorkLedgerWords.Agree("一头金发", "乌黑长发"));

        Assert.Equal(WorkLedgerWords.UnknownColor, WorkLedgerWords.Tier("琥珀色瞳孔"));
        Assert.True(WorkLedgerWords.Agree("琥珀色瞳孔", "金色瞳孔"));

        Assert.Equal(WorkLedgerWords.Tier("月白长发"), WorkLedgerWords.Tier("银白长发"));
    }

    [Fact]
    public void TheAllocationSentencesLeftTheAlgorithmAndLiveInTheRuleTable()
    {
        string body = File.ReadAllText(Path.Combine(Root(), "Modules", "Works", "Shared", "Skeleton", "Works.Allocation.cs"));

        Assert.DoesNotContain("WorksText.", body, StringComparison.Ordinal);
        Assert.Contains("WorkLedgerRules.Issue", body, StringComparison.Ordinal);
    }

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }
}
