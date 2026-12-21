using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksBudgetTests
{
    [Fact]
    public void TheBaselineCarriesTheLedgerTheNameTableAndThePrefilledSkeleton()
    {
        AgentInjection injection = Render(Source(), WorkBudgetPlan.Unbounded);

        Assert.Contains("林昭", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("Character-0001", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("筑基", injection.Baseline, StringComparison.Ordinal);

        foreach (string key in WorkLedger.Keys)
        {
            Assert.Contains(key, injection.Baseline, StringComparison.Ordinal);
        }

        Assert.Contains(WorkLedger.TimelineKey + "\":{}", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains(WorkLedger.SecretsKey + "\":[]", injection.Baseline, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyLedgerSaysSoInsteadOfRenderingTwelveEmptyPartitions()
    {
        AgentInjection injection = Render(
            new WorkBudgetSource { Chapter = "Chapter-0001", Title = "第一章" },
            WorkBudgetPlan.Unbounded);

        Assert.NotEqual(string.Empty, injection.Baseline);
        Assert.DoesNotContain("Character-0001", injection.Baseline, StringComparison.Ordinal);
        Assert.Equal(string.Empty, injection.Memory);
    }

    [Fact]
    public void TheTaskLayerNamesTheChapterAndTheCastByName()
    {
        AgentInjection injection = Render(Source(), WorkBudgetPlan.Unbounded);

        Assert.Contains("Chapter-0007", injection.Task, StringComparison.Ordinal);
        Assert.Contains("第七章", injection.Task, StringComparison.Ordinal);
        Assert.Contains("林昭", injection.Task, StringComparison.Ordinal);
    }

    [Fact]
    public void GoingOverBudgetDropsTheMemoryFirstThenLeansTheDesignAndNeverTouchesTheBaseline()
    {
        WorkBudgetSource source = Source() with
        {
            Memory = new string('前', 400),
            Design = Design(60)
        };

        AgentInjection whole = Render(source, WorkBudgetPlan.Unbounded);

        Assert.NotEqual(string.Empty, whole.Memory);

        AgentInjection tight = Render(source, new WorkBudgetPlan(WorkTokens.Estimate(whole.Baseline, whole.Design)));

        Assert.Equal(string.Empty, tight.Memory);
        Assert.Equal(whole.Baseline, tight.Baseline);
        Assert.NotEqual(string.Empty, tight.Design);

        AgentInjection lean = Render(source, new WorkBudgetPlan(WorkTokens.Estimate(whole.Baseline) + 400));

        Assert.Equal(string.Empty, lean.Memory);
        Assert.Equal(whole.Baseline, lean.Baseline);
        Assert.True(lean.Design.Length < whole.Design.Length, "设计层没有转精简");

        AgentInjection floor = Render(source, new WorkBudgetPlan(WorkTokens.Estimate(whole.Baseline)));

        Assert.Equal(whole.Baseline, floor.Baseline);
        Assert.Equal(string.Empty, floor.Design);
        Assert.NotEqual(string.Empty, floor.Task);
    }

    [Fact]
    public void TheChapterDigestsAreTheLastPieceOfMemoryToGoBeforeTheMemoryIsDroppedWhole()
    {
        WorkBudgetSource source = Source() with
        {
            Memory = new string('全', 400),
            MemoryLean = new string('简', 300),
            MemoryDigest = new string('摘', 100),
            Design = Design(4)
        };

        WorkBudget budget = new(new WorkSchemas(new RecordingLogger<WorkSchemas>()));

        WorkBudgetResult whole = budget.Fit(source, WorkBudgetPlan.Unbounded);

        Assert.Equal(WorkBudgetTier.Full, whole.Tier);

        int floor = WorkTokens.Estimate(whole.Injection.Baseline, whole.Injection.Design, whole.Injection.Task);

        WorkBudgetResult lean = budget.Fit(source, new WorkBudgetPlan(floor + 300));

        Assert.Equal(WorkBudgetTier.LeanMemory, lean.Tier);
        Assert.Equal(source.MemoryLean, lean.Injection.Memory);

        WorkBudgetResult digest = budget.Fit(source, new WorkBudgetPlan(floor + 100));

        Assert.Equal(WorkBudgetTier.DigestMemory, digest.Tier);
        Assert.Equal(source.MemoryDigest, digest.Injection.Memory);
        Assert.Equal(whole.Injection.Design, digest.Injection.Design);

        WorkBudgetResult none = budget.Fit(source, new WorkBudgetPlan(floor + 50));

        Assert.Equal(WorkBudgetTier.NoMemory, none.Tier);
        Assert.Equal(string.Empty, none.Injection.Memory);
    }

    [Fact]
    public void AnEmptyFallbackDoesNotClaimATierItNeverDelivered()
    {
        WorkBudgetSource source = Source() with
        {
            Memory = new string('全', 400),
            Design = Design(4)
        };

        WorkBudget budget = new(new WorkSchemas(new RecordingLogger<WorkSchemas>()));

        WorkBudgetResult whole = budget.Fit(source, WorkBudgetPlan.Unbounded);

        int floor = WorkTokens.Estimate(whole.Injection.Baseline, whole.Injection.Design, whole.Injection.Task);

        WorkBudgetResult tight = budget.Fit(source, new WorkBudgetPlan(floor + 100));

        Assert.Equal(WorkBudgetTier.NoMemory, tight.Tier);
        Assert.Equal(string.Empty, tight.Injection.Memory);
    }

    [Fact]
    public void ThePlanIsTheModelBudgetMinusTheHistoryTheEnvelopeAndTheSafetyMargin()
    {
        AgentBudget budget = new(112_000, 20, 0.8);

        Assert.Equal(
            112_000 - 54_000 - 9_000 - WorkBudgetPlan.SafetyTokens,
            WorkBudgetPlan.For(budget, 54_000, 9_000).Tokens);

        Assert.Equal(
            112_000 - 54_000 - WorkBudgetPlan.SafetyTokens,
            WorkBudgetPlan.For(budget, 54_000, 0).Tokens);

        Assert.Equal(0, WorkBudgetPlan.For(new AgentBudget(400, 20, 0.8), 0, 0).Tokens);
        Assert.Equal(0, WorkBudgetPlan.For(budget, 54_000, 112_000).Tokens);
        Assert.Equal(WorkBudgetPlan.Unbounded, WorkBudgetPlan.For(AgentBudget.Unknown, 0, 0));
    }

    [Fact]
    public void WhenEvenTheFloorDoesNotFitTheRunIsBlockedAndTheBaselineIsStillWhole()
    {
        WorkBudgetSource source = Source() with
        {
            Memory = new string('前', 400),
            Design = Design(60)
        };

        WorkBudget budget = new(new WorkSchemas(new RecordingLogger<WorkSchemas>()));

        WorkBudgetResult whole = budget.Fit(source, WorkBudgetPlan.Unbounded);

        Assert.False(whole.Blocked);

        WorkBudgetResult stopped = budget.Fit(source, new WorkBudgetPlan(1));

        Assert.True(stopped.Blocked);
        Assert.Equal(whole.Injection.Baseline, stopped.Injection.Baseline);
        Assert.Equal(whole.Injection.Task, stopped.Injection.Task);
        Assert.Equal(string.Empty, stopped.Injection.Memory);
        Assert.Equal(string.Empty, stopped.Injection.Design);
        Assert.Equal(WorkTokens.Estimate(stopped.Injection.Baseline, stopped.Injection.Task), stopped.Tokens);
    }

    [Fact]
    public void TheDesignLayerHasAQuotaAndLeansByFamilyBeforeItCutsTheCount()
    {
        WorkPackageDesign design = new();

        foreach (int number in Enumerable.Range(1, 40))
        {
            design.Characters.Add(Person(number));
        }

        design.Places.Add(Ground());

        WorkBudgetSource source = Source() with
        {
            Design = design,
            Roster = [WorkIdentity.Compose(WorkDomains.CharacterKey, 1)]
        };

        AgentInjection whole = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Equal(WorkLedgerThresholds.DesignCharacters + 1, Listed(whole.Design));

        AgentInjection lean = Render(source, Under(whole));

        Assert.Equal(WorkLedgerThresholds.DesignCharacters + 1, Listed(lean.Design));
        Assert.Contains(
            "Personality",
            Line(lean.Design, WorkIdentity.Compose(WorkDomains.CharacterKey, 1)),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Personality",
            Line(lean.Design, WorkIdentity.Compose(WorkDomains.CharacterKey, 2)),
            StringComparison.Ordinal);
        Assert.Contains(
            "Description",
            Line(lean.Design, WorkIdentity.Compose(WorkDomains.PlaceKey, 1)),
            StringComparison.Ordinal);

        AgentInjection trimmed = Render(source, Under(lean));

        Assert.Equal(WorkLedgerThresholds.DesignCharactersLean + 1, Listed(trimmed.Design));
        Assert.Contains(
            WorkIdentity.Compose(WorkDomains.CharacterKey, 1),
            trimmed.Design,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryTheSliceAlreadyCarriesIsNotListedASecondTimeByTheWholeBookDesign()
    {
        string first = WorkIdentity.Compose(WorkDomains.CharacterKey, 1);
        string second = WorkIdentity.Compose(WorkDomains.CharacterKey, 2);
        string ground = WorkIdentity.Compose(WorkDomains.PlaceKey, 1);

        WorkPackageDesign design = new();

        design.Characters.Add(Person(1));
        design.Characters.Add(Person(2));
        design.Places.Add(Ground());

        WorkBudgetSource source = Source() with
        {
            Design = design,
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.CharacterKey] = [Person(1)],
                [WorkDomains.PlaceKey] = [Ground()]
            }
        };

        AgentInjection whole = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Equal(1, Marked(whole.Design, first));
        Assert.Equal(1, Marked(whole.Design, second));
        Assert.Equal(1, Marked(whole.Design, ground));
        Assert.Equal(3, Listed(whole.Design));

        AgentInjection hybrid = Render(source with { DescriptiveOnDemand = true }, WorkBudgetPlan.Unbounded);

        Assert.Equal(1, Marked(hybrid.Design, first));
        Assert.Equal(1, Marked(hybrid.Design, second));
        Assert.Equal(1, Marked(hybrid.Design, ground));
    }

    [Fact]
    public void TheSliceCopyIsTheOneThatSurvivesSoTheLeanFieldsAreStillThere()
    {
        string id = WorkIdentity.Compose(WorkDomains.CharacterKey, 1);

        WorkPackageRow packed = new() { Id = id, Name = "林昭" };

        packed.Fields["HairColor"] = "黑";
        packed.Fields["Personality"] = new string('性', 40);

        WorkPackageRow sliced = new() { Id = id, Name = "林昭" };

        sliced.Fields["Identity"] = new string('身', 40);
        sliced.Fields["HairColor"] = "黑";
        sliced.Fields["Want"] = new string('想', 40);
        sliced.Fields["FlawBelief"] = new string('缺', 40);
        sliced.Fields["Personality"] = new string('性', 40);

        WorkPackageDesign design = new();

        design.Characters.Add(packed);

        foreach (int number in Enumerable.Range(2, 20))
        {
            design.Characters.Add(Person(number));
        }

        WorkBudgetSource source = Source() with
        {
            Design = design,
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.CharacterKey] = [sliced]
            }
        };

        AgentInjection whole = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Equal(1, Marked(whole.Design, id));
        Assert.Contains("Identity=", Line(whole.Design, id), StringComparison.Ordinal);

        AgentInjection lean = Render(source, Under(whole));

        Assert.True(lean.Design.Length < whole.Design.Length, "设计层没有转精简");

        string line = Line(lean.Design, id);

        Assert.Contains("Identity=", line, StringComparison.Ordinal);
        Assert.Contains("Want=", line, StringComparison.Ordinal);
        Assert.Contains("FlawBelief=", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Personality=", line, StringComparison.Ordinal);
    }

    [Fact]
    public void TheNameTableOnlyCarriesIdsTheChangesMayActuallyCite()
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal)
        {
            [WorkIdentity.Compose(WorkDomains.CharacterKey, 1)] = "林昭",
            [WorkIdentity.Compose(WorkDomains.PlaceKey, 1)] = "青石巷",
            [WorkIdentity.Compose(WorkDomains.PlotKey, 1)] = "剑匣失落",
            [WorkIdentity.Compose(WorkDomains.FactionKey, 1)] = "拾遗会",
            [WorkIdentity.Compose(WorkLedger.PropKind, 1)] = "玄铁剑",
            [WorkIdentity.Compose(WorkLedger.DraftCharacterKind, 1)] = "无名剑客",
            [WorkIdentity.Compose(WorkDomains.ChapterKey, 1)] = "第一章",
            [WorkIdentity.Compose(WorkDomains.BlueprintKey, 1)] = "第一章蓝图",
            [WorkIdentity.Compose(WorkDomains.VolumeKey, 1)] = "第一卷",
            [WorkIdentity.Compose(WorkDomains.OutlineKey, 1)] = "全书大纲",
            [WorkIdentity.Compose(WorkDomains.MaterialKey, 1)] = "素材一",
            [WorkIdentity.Compose(WorkDomains.WorldKey, 1)] = "灵脉体系"
        };

        AgentInjection injection = Render(Source() with { Names = names }, WorkBudgetPlan.Unbounded);

        string table = Table(injection.Baseline, Labels());

        Assert.NotEqual(string.Empty, table);

        foreach (string id in names.Keys.Where(key => WorkLedger.Citable.Contains(Prefixed(key))))
        {
            Assert.Equal(1, Marked(table, id));
        }

        foreach (string id in names.Keys.Where(key => !WorkLedger.Citable.Contains(Prefixed(key))))
        {
            Assert.Equal(0, Marked(table, id));
        }
    }

    [Fact]
    public void TheCitableSetIsReadOffTheLedgerTableRatherThanWrittenDown()
    {
        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            foreach (WorkLedgerField field in WorkLedger.References(partition.Key))
            {
                Assert.Contains(field.ReferenceKey!, WorkLedger.Citable);
            }
        }

        foreach (WorkLedgerEntityRow row in WorkLedger.Entities)
        {
            Assert.Contains(row.Kind, WorkLedger.Citable);

            if (row.DomainKey is { Length: > 0 } domainKey)
            {
                Assert.Contains(domainKey, WorkLedger.Citable);
            }
        }

        Assert.DoesNotContain(WorkDomains.ChapterKey, WorkLedger.Citable);
        Assert.DoesNotContain(WorkDomains.BlueprintKey, WorkLedger.Citable);
        Assert.DoesNotContain(WorkDomains.OutlineKey, WorkLedger.Citable);
        Assert.DoesNotContain(WorkDomains.VolumeKey, WorkLedger.Citable);
    }

    [Fact]
    public void TheReadableListKeepsItsFirstFortyAndOnlyAddsWhatThisChapterNeeds()
    {
        WorkPackageDesign design = new();

        foreach (int number in Enumerable.Range(1, 50))
        {
            design.Characters.Add(Person(number));
        }

        foreach (int number in Enumerable.Range(1, 2))
        {
            design.Places.Add(new WorkPackageRow
            {
                Id = WorkIdentity.Compose(WorkDomains.PlaceKey, number),
                Name = "地点" + number
            });
        }

        foreach (int number in Enumerable.Range(1, 4))
        {
            design.Materials.Add(new WorkPackageRow
            {
                Id = WorkIdentity.Compose(WorkDomains.MaterialKey, number),
                Name = "素材" + number
            });
        }

        string cast = WorkIdentity.Compose(WorkDomains.CharacterKey, 45);
        string ground = WorkIdentity.Compose(WorkDomains.PlaceKey, 2);
        string thread = WorkIdentity.Compose(WorkDomains.PlotKey, 2);

        WorkPackageSlice slice = new()
        {
            Chapter = "Chapter-0007",
            Characters = [cast],
            Places = [ground],
            Plots = [thread],
            Conflicts = [thread]
        };

        WorkBudgetSource source = Source() with
        {
            Cast = [cast],
            Design = design,
            Slice = slice,
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.PlotKey] =
                [
                    new WorkPackageRow { Id = WorkIdentity.Compose(WorkDomains.PlotKey, 1), Name = "剧情1" },
                    new WorkPackageRow { Id = thread, Name = "剧情2" }
                ]
            },
            DescriptiveOnDemand = true
        };

        IReadOnlyList<string> shown = Ordered(Render(source, WorkBudgetPlan.Unbounded).Design);

        Assert.Equal(
            [.. Enumerable.Range(1, WorkLedgerThresholds.ReferenceCeiling)
                .Select(number => WorkIdentity.Compose(WorkDomains.CharacterKey, number))],
            shown.Take(WorkLedgerThresholds.ReferenceCeiling));

        Assert.Equal(
            [
                cast,
                ground,
                WorkIdentity.Compose(WorkDomains.MaterialKey, 1),
                WorkIdentity.Compose(WorkDomains.MaterialKey, 2),
                WorkIdentity.Compose(WorkDomains.MaterialKey, 3),
                thread
            ],
            shown.Skip(WorkLedgerThresholds.ReferenceCeiling));
    }

    [Fact]
    public void UnderTheCeilingTheReadableListIsExactlyWhatItWasBefore()
    {
        WorkPackageDesign design = new();

        foreach (int number in Enumerable.Range(1, 3))
        {
            design.Characters.Add(Person(number));
        }

        design.Places.Add(Ground());
        design.Materials.Add(new WorkPackageRow
        {
            Id = WorkIdentity.Compose(WorkDomains.MaterialKey, 1),
            Name = "素材1"
        });

        WorkBudgetSource source = Source() with
        {
            Cast = [WorkIdentity.Compose(WorkDomains.CharacterKey, 3)],
            Design = design,
            DescriptiveOnDemand = true
        };

        Assert.Equal(
            [
                WorkIdentity.Compose(WorkDomains.CharacterKey, 1),
                WorkIdentity.Compose(WorkDomains.CharacterKey, 2),
                WorkIdentity.Compose(WorkDomains.CharacterKey, 3),
                WorkIdentity.Compose(WorkDomains.PlaceKey, 1),
                WorkIdentity.Compose(WorkDomains.MaterialKey, 1)
            ],
            Ordered(Render(source, WorkBudgetPlan.Unbounded).Design));
    }

    private static IReadOnlyList<string> Ordered(string body)
    {
        List<string> ids = [];

        foreach (string line in body.Split('\n'))
        {
            if (!line.StartsWith("- ", StringComparison.Ordinal))
            {
                continue;
            }

            int open = line.LastIndexOf('（');
            int close = line.LastIndexOf('）');

            if (open >= 0 && close > open)
            {
                ids.Add(line[(open + 1)..close]);
            }
        }

        return ids;
    }

    private static string Prefixed(string entryId)
    {
        return entryId[..entryId.LastIndexOf('-')];
    }

    private static int Marked(string body, string entryId)
    {
        return body
            .Split('\n')
            .Count(line => line.Contains("（" + entryId + "）", StringComparison.Ordinal));
    }

    private static string Table(string baseline, WorkSchemaInjection labels)
    {
        string[] lines = baseline.Split('\n');
        int start = Array.FindIndex(
            lines,
            line => line.Trim() == (labels.Names ?? string.Empty).Trim());

        if (start < 0)
        {
            return string.Empty;
        }

        List<string> listed = [];

        for (int index = start + 1; index < lines.Length; index++)
        {
            if (!lines[index].TrimStart().StartsWith("- ", StringComparison.Ordinal))
            {
                break;
            }

            listed.Add(lines[index]);
        }

        return string.Join("\n", listed);
    }

    [Fact]
    public void TheBaselineCarriesTheProtocolIndexTheChapterPlanAndTheBlueprint()
    {
        WorkPackageRow plan = new() { Id = "Chapter-0007", Name = "第七章" };

        plan.Fields["MainGoal"] = "夺回剑匣";

        WorkPackageRow blueprint = new() { Id = "Blueprint-0007", Name = "第七章蓝图" };

        blueprint.Fields["PacingCurve"] = "缓 急 缓";
        blueprint.Fields["Resolution"] = "匣中空无一物";

        WorkBudgetSource source = Source() with
        {
            Plan = plan.Fields,
            Blueprints = [blueprint]
        };

        AgentInjection injection = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Contains("MainGoal：夺回剑匣", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("匣中空无一物", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("缓 急 缓", injection.Baseline, StringComparison.Ordinal);

        Assert.Contains("<constraints>", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("<chapter_plan>", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("<changes_skeleton>", injection.Baseline, StringComparison.Ordinal);

        Assert.Contains(
            "[" + WorkLedger.CharacterStatesKey + "]",
            injection.Baseline,
            StringComparison.Ordinal);
        Assert.Contains(WorkLedger.LostAbilitiesField, injection.Baseline, StringComparison.Ordinal);

        int empty = injection.Baseline
            .Split('\n')
            .Count(line => line.Contains(
                new WorkSchemas(new RecordingLogger<WorkSchemas>()).Labels.LedgerPartitionEmpty!,
                StringComparison.Ordinal));

        Assert.Equal(WorkLedger.All.Count - 1, empty);
    }

    [Fact]
    public void ThePrefilledSkeletonCarriesTheEntitiesThisChapterAlreadyReferences()
    {
        WorkBudgetSource source = Source() with
        {
            Slice = new WorkPackageSlice
            {
                Chapter = "Chapter-0007",
                Characters = ["Character-0001"],
                Places = ["Place-0003"]
            }
        };

        AgentInjection injection = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Contains(
            "\"" + WorkLedger.CharacterStatesKey + "\":[{\"" + WorkLedger.CharacterField + "\":\"Character-0001\"}]",
            injection.Baseline,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"" + WorkLedger.PlaceStatesKey + "\":[{\"Place\":\"Place-0003\"}]",
            injection.Baseline,
            StringComparison.Ordinal);
        Assert.Contains("\"" + WorkLedger.SecretsKey + "\":[]", injection.Baseline, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDesignLayerCarriesTheOutlineTheVolumeAndTheMaterialAndTheTaskCarriesTheWarnings()
    {
        WorkPackageDesign design = new();

        WorkPackageRow outline = new() { Id = "Outline-0001", Name = "全书大纲" };

        outline.Fields["Theme"] = "长生与人性的取舍";

        WorkPackageRow material = new() { Id = "Material-0001", Name = "本书素材" };

        material.Fields["Genre"] = "东方仙侠";

        design.Outline.Add(outline);
        design.Materials.Add(material);

        WorkPackageRow volume = new() { Id = "Volume-0001", Name = "第一卷" };

        volume.Fields["StageGoal"] = "站住脚跟";

        WorkBudgetSource source = Source() with
        {
            Design = design,
            Volume = volume,
            Warnings = ["LevelRegressed：林昭 筑基 炼气"]
        };

        AgentInjection injection = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Contains("长生与人性的取舍", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("东方仙侠", injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("全书大纲", injection.Design, StringComparison.Ordinal);
        Assert.Contains("站住脚跟", injection.Design, StringComparison.Ordinal);
        Assert.Contains("本书素材", injection.Design, StringComparison.Ordinal);
        Assert.Contains("LevelRegressed", injection.Task, StringComparison.Ordinal);
    }

    [Fact]
    public void WithNothingCompiledTheDesignLayerFallsBackToTheKeepWritingSentence()
    {
        WorkSchemaInjection labels = new WorkSchemas(new RecordingLogger<WorkSchemas>()).Labels;

        AgentInjection bare = Render(Source(), WorkBudgetPlan.Unbounded);

        Assert.Equal(labels.Continue, bare.Design.Trim());

        AgentInjection filled = Render(
            Source() with { Design = Design(1) },
            WorkBudgetPlan.Unbounded);

        Assert.DoesNotContain(labels.Continue!, filled.Design, StringComparison.Ordinal);
    }

    [Fact]
    public void HybridKeepsTheWorldRulesButListsTheDescriptiveEntriesForOnDemandReading()
    {
        WorkPackageDesign design = new();

        WorkPackageRow rule = new() { Id = "World-0001", Name = "灵脉体系" };

        rule.Fields["HardRules"] = "境界只升不降";
        design.Rules.Add(rule);
        design.Characters.Add(Person(1));
        design.Places.Add(Ground());

        WorkSchemaInjection labels = new WorkSchemas(new RecordingLogger<WorkSchemas>()).Labels;

        WorkBudgetSource source = Source() with { Design = design, DescriptiveOnDemand = true };

        AgentInjection hybrid = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Contains("境界只升不降", hybrid.Design, StringComparison.Ordinal);
        Assert.Contains(labels.DesignReadable!, hybrid.Design, StringComparison.Ordinal);
        Assert.Contains(
            WorkIdentity.Compose(WorkDomains.CharacterKey, 1),
            hybrid.Design,
            StringComparison.Ordinal);
        Assert.DoesNotContain(new string('性', 40), hybrid.Design, StringComparison.Ordinal);

        AgentInjection whole = Render(source with { DescriptiveOnDemand = false }, WorkBudgetPlan.Unbounded);

        Assert.Contains(new string('性', 40), whole.Design, StringComparison.Ordinal);
        Assert.DoesNotContain(labels.DesignReadable!, whole.Design, StringComparison.Ordinal);
    }

    [Fact]
    public void WithTheBuiltInModelTheLastTwoRungsStillShrinkTheHybridBackground()
    {
        WorkPackageDesign design = new();

        foreach (int number in Enumerable.Range(1, 30))
        {
            design.Characters.Add(Person(number));
        }

        foreach (int number in Enumerable.Range(1, WorkLedgerThresholds.DesignRules))
        {
            WorkPackageRow rule = new()
            {
                Id = WorkIdentity.Compose(WorkDomains.WorldKey, number),
                Name = "规则" + WorkAllocation.Count(number)
            };

            rule.Fields["HardRules"] = new string('律', 40);
            design.Rules.Add(rule);
        }

        foreach (int number in Enumerable.Range(1, 3))
        {
            design.Materials.Add(new WorkPackageRow
            {
                Id = WorkIdentity.Compose(WorkDomains.MaterialKey, number),
                Name = "素材" + WorkAllocation.Count(number)
            });
        }

        WorkPackageRow guild = new() { Id = WorkIdentity.Compose(WorkDomains.FactionKey, 1), Name = "拾遗会" };

        guild.Fields["Goal"] = "把落页折算成价目表";
        guild.Fields["RelationNotes"] = new string('关', WorkLedgerThresholds.FieldCeiling);

        WorkBudgetSource source = Source() with
        {
            Design = design,
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.FactionKey] = [guild]
            },
            DescriptiveOnDemand = true
        };

        WorkBudget budget = new(new WorkSchemas(new RecordingLogger<WorkSchemas>()));

        WorkBudgetResult whole = budget.Fit(source, WorkBudgetPlan.Unbounded);

        Assert.Equal(WorkBudgetTier.Full, whole.Tier);
        Assert.Contains(WorkIdentity.Compose(WorkDomains.CharacterKey, 2) + "）", whole.Injection.Design, StringComparison.Ordinal);

        WorkBudgetResult lean = budget.Fit(source, new WorkBudgetPlan(whole.Tokens - 1));

        Assert.Equal(WorkBudgetTier.LeanDesign, lean.Tier);
        Assert.True(lean.Tokens < whole.Tokens, "第四档没有把背景再收一截");
        Assert.DoesNotContain(new string('关', WorkLedgerThresholds.FieldCeiling), lean.Injection.Design, StringComparison.Ordinal);
        Assert.Contains(WorkIdentity.Compose(WorkDomains.CharacterKey, 1) + "）", lean.Injection.Design, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkIdentity.Compose(WorkDomains.CharacterKey, 2) + "）", lean.Injection.Design, StringComparison.Ordinal);
        Assert.Contains(WorkIdentity.Compose(WorkDomains.MaterialKey, 1) + "）", lean.Injection.Design, StringComparison.Ordinal);

        WorkBudgetResult trimmed = budget.Fit(source, new WorkBudgetPlan(lean.Tokens - 1));

        Assert.Equal(WorkBudgetTier.TrimmedDesign, trimmed.Tier);
        Assert.True(trimmed.Tokens < lean.Tokens, "第五档没有比第四档更短");
        Assert.Equal(
            WorkLedgerThresholds.DesignRulesLean,
            Ordered(trimmed.Injection.Design).Count(id => WorkIdentity.TryParse(id, WorkDomains.WorldKey, out _)));
        Assert.DoesNotContain(WorkIdentity.Compose(WorkDomains.MaterialKey, 1) + "）", trimmed.Injection.Design, StringComparison.Ordinal);
        Assert.Contains(WorkIdentity.Compose(WorkDomains.CharacterKey, 1) + "）", trimmed.Injection.Design, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFactionRelationNotesRideTheConstraintLaneAndDropOutOnlyWhenTheDesignGoesLean()
    {
        WorkPackageRow guild = new() { Id = WorkIdentity.Compose(WorkDomains.FactionKey, 1), Name = "拾遗会" };

        guild.Fields["Goal"] = "把落页折算成价目表";
        guild.Fields["RelationNotes"] = new string('关', WorkLedgerThresholds.FieldCeiling);

        WorkBudgetSource source = Source() with
        {
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.FactionKey] = [guild]
            }
        };

        AgentInjection whole = Render(source, WorkBudgetPlan.Unbounded);

        Assert.Contains(new string('关', WorkLedgerThresholds.FieldCeiling), whole.Design, StringComparison.Ordinal);

        AgentInjection hybrid = Render(source with { DescriptiveOnDemand = true }, WorkBudgetPlan.Unbounded);

        Assert.Contains(new string('关', WorkLedgerThresholds.FieldCeiling), hybrid.Design, StringComparison.Ordinal);

        AgentInjection lean = Render(
            source,
            new WorkBudgetPlan(WorkTokens.Estimate(whole.Baseline) + 120));

        Assert.DoesNotContain(new string('关', WorkLedgerThresholds.FieldCeiling), lean.Design, StringComparison.Ordinal);
        Assert.Equal(whole.Baseline, lean.Baseline);
    }

    [Fact]
    public void TheNewNoteFieldsCostAtMostOneCappedValueEachPerEntry()
    {
        WorkPackageRow guild = new() { Id = WorkIdentity.Compose(WorkDomains.FactionKey, 1), Name = "拾遗会" };

        guild.Fields["Goal"] = "把落页折算成价目表";

        WorkBudgetSource without = Source() with
        {
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.FactionKey] = [guild]
            }
        };

        WorkPackageRow noted = new() { Id = guild.Id, Name = guild.Name };

        foreach ((string key, string value) in guild.Fields)
        {
            noted.Fields[key] = value;
        }

        noted.Fields["RelationNotes"] = new string('关', WorkLedgerThresholds.FieldCeiling * 3);

        WorkBudgetSource with = without with
        {
            Elements = new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal)
            {
                [WorkDomains.FactionKey] = [noted]
            }
        };

        int bare = WorkTokens.Estimate(Render(without, WorkBudgetPlan.Unbounded).Design);
        int grown = WorkTokens.Estimate(Render(with, WorkBudgetPlan.Unbounded).Design);

        Assert.True(
            grown - bare <= WorkTokens.ForChars(WorkLedgerThresholds.FieldCeiling + 32),
            $"注入涨了 {grown - bare} token，超过了单格封顶");
    }

    [Fact]
    public void EachOfTheSevenThingsTheOldVersionRepeatedIsSaidExactlyOnce()
    {
        WorkSchemas schemas = new(new RecordingLogger<WorkSchemas>());
        WorkSchemaInjection labels = schemas.Labels;
        WorkSchemaInstructions lines = schemas.Lines;

        WorkPackageDesign design = Design(2);

        WorkPackageRow outline = new() { Id = "Outline-0001", Name = "全书大纲" };

        outline.Fields["Theme"] = "长生与人性的取舍";

        WorkPackageRow material = new() { Id = "Material-0001", Name = "本书素材" };

        material.Fields["Genre"] = "东方仙侠";

        design.Outline.Add(outline);
        design.Materials.Add(material);

        WorkPackageRow volume = new() { Id = "Volume-0001", Name = "第一卷" };

        volume.Fields["StageGoal"] = "站住脚跟";

        WorkBudgetSource source = Source() with
        {
            Design = design,
            Volume = volume,
            Memory = "前情：第六章林昭突破筑基",
            Plan = Plan(),
            Blueprints = [Blueprint()],
            Warnings = ["LevelRegressed：林昭 筑基 炼气"]
        };

        AgentInjection injection = Render(source, WorkBudgetPlan.Unbounded);

        string whole = string.Join(
            '\n',
            schemas.Instructions(WorkDomains.ManuscriptKey),
            schemas.OutputContract(WorkDomains.ManuscriptKey),
            injection.Baseline,
            injection.Memory,
            injection.Design,
            injection.Task);

        (string Label, string? Body)[] seven =
        [
            ("CHANGES 协议", Gated(lines.Protocol)),
            ("填标识或填名字", lines.Naming),
            ("只输出正文", lines.Text),
            ("创作规格", Headed(labels.Spec)),
            ("必须出场", Headed(labels.TaskCast)),
            ("名称与标识对照表", labels.Names),
            ("章节与标题", Headed(labels.TaskChapter))
        ];

        foreach ((string label, string? body) in seven)
        {
            Assert.False(string.IsNullOrEmpty(body), label + " 这一段在文案表里是空的");

            int said = Counted(whole, body!);

            Assert.True(said == 1, label + " 在一次请求里出现了 " + said + " 次");
        }
    }

    private static string? Gated(string? template)
    {
        return template is { Length: > 0 } ? WorkSchemaPrompts.Gated(template) : template;
    }

    private static string? Headed(string? label)
    {
        return label is { Length: > 0 } ? label + "：" : label;
    }

    private static int Counted(string whole, string part)
    {
        int found = 0;

        for (int at = whole.IndexOf(part, StringComparison.Ordinal);
            at >= 0;
            at = whole.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            found++;
        }

        return found;
    }

    private static Dictionary<string, string> Plan()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MainGoal"] = "夺回剑匣"
        };
    }

    private static WorkPackageRow Blueprint()
    {
        WorkPackageRow row = new() { Id = "Blueprint-0007", Name = "第七章蓝图" };

        row.Fields["PacingCurve"] = "缓 急 缓";
        row.Fields["Resolution"] = "匣中空无一物";

        return row;
    }

    private static WorkBudgetPlan Under(AgentInjection injection)
    {
        return new WorkBudgetPlan(
            WorkTokens.Estimate(injection.Baseline, injection.Design, injection.Task) - 1);
    }

    private static int Listed(string body)
    {
        return body.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal));
    }

    private static string Line(string body, string entryId)
    {
        return body
            .Split('\n')
            .First(line => line.Contains(entryId + "）", StringComparison.Ordinal));
    }

    private static WorkPackageRow Person(int number)
    {
        WorkPackageRow row = new()
        {
            Id = WorkIdentity.Compose(WorkDomains.CharacterKey, number),
            Name = "路人" + WorkAllocation.Count(number),
            Kind = "Minor"
        };

        row.Fields["Identity"] = new string('身', 40);
        row.Fields["HairColor"] = "黑";
        row.Fields["Want"] = new string('想', 40);
        row.Fields["FlawBelief"] = new string('缺', 40);
        row.Fields["Personality"] = new string('性', 40);
        row.Fields["Appearance"] = new string('貌', 40);

        return row;
    }

    private static WorkPackageRow Ground()
    {
        WorkPackageRow row = new()
        {
            Id = WorkIdentity.Compose(WorkDomains.PlaceKey, 1),
            Name = "青石巷"
        };

        row.Fields["Description"] = new string('石', 40);

        return row;
    }

    private static AgentInjection Render(WorkBudgetSource source, WorkBudgetPlan plan)
    {
        return new WorkBudget(new WorkSchemas(new RecordingLogger<WorkSchemas>())).Render(source, plan);
    }

    private static WorkSchemaInjection Labels()
    {
        return new WorkSchemas(new RecordingLogger<WorkSchemas>()).Labels;
    }

    private static WorkBudgetSource Source()
    {
        WorkLedgerEntry entry = new() { Chapter = "Chapter-0006" };

        entry.Fields["Character"] = WorkPlaceholders.Word("Character-0001");
        entry.Fields["Level"] = WorkPlaceholders.Word("筑基中期");

        return new WorkBudgetSource
        {
            Chapter = "Chapter-0007",
            Title = "第七章",
            Words = 3200,
            Cast = ["Character-0001"],
            Names = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Character-0001"] = "林昭"
            },
            Ledger = new Dictionary<string, WorkLedgerState>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = new WorkLedgerState { History = [entry] }
            }
        };
    }

    private static WorkPackageDesign Design(int rows)
    {
        WorkPackageDesign design = new();

        foreach (int number in Enumerable.Range(1, rows))
        {
            WorkPackageRow row = new()
            {
                Id = WorkIdentity.Compose(WorkDomains.CharacterKey, number),
                Name = "路人" + WorkAllocation.Count(number)
            };

            foreach (int field in Enumerable.Range(1, 10))
            {
                row.Fields["格" + WorkAllocation.Count(field)] = new string('字', 60);
            }

            design.Characters.Add(row);
        }

        return design;
    }
}
