using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksAgentDomainTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly WorkSchemas Schemas = new(NullLogger<WorkSchemas>.Instance);

    private static IReadOnlyList<string> Callable { get; } = WorkAgentDomains.Keys;

    [Fact]
    public void ThirteenDomainsGetRegisteredAndTheConversationIsNotOneOfThem()
    {
        Assert.Equal(13, WorkAgentDomains.Keys.Count);
        Assert.Contains(WorkDomains.ManuscriptKey, WorkAgentDomains.Keys);
        Assert.Contains(WorkDomains.PolishKey, WorkAgentDomains.Keys);
        Assert.DoesNotContain(WorkDomains.ConversationKey, WorkAgentDomains.Keys);

        Assert.Equal(
            [.. WorkDomains.All.Where(row => row.Key != WorkDomains.ConversationKey).Select(row => row.Key)],
            WorkAgentDomains.Keys);
    }

    [Fact]
    public void EveryDomainKeepsOneSessionForTheWholeWorkSoNothingLosesTheBigPicture()
    {
        using WorksFixture fixture = new();

        Assert.All(
            WorkAgentDomains.Keys,
            key => Assert.Equal(AgentScope.Work, fixture.Domain(key).Scope));
    }

    [Fact]
    public void OnlyThePolishDomainAsksForItsOwnModelLaneTheOtherTwelveShareTheStructuredOne()
    {
        using WorksFixture fixture = new();

        Assert.Equal(AgentLane.Polish, fixture.Domain(WorkDomains.PolishKey).Lane);

        Assert.All(
            WorkAgentDomains.Keys.Where(key => key != WorkDomains.PolishKey),
            key => Assert.Equal(AgentLane.Structured, fixture.Domain(key).Lane));
    }

    [Fact]
    public void EveryDomainIncludingThePolishOneIsCallableAndCarriesAnInputSchema()
    {
        using WorksFixture fixture = new();

        Assert.All(Callable, key => Assert.True(((IAgentDomain)fixture.Domain(key)).Callable));

        Assert.All(
            Callable,
            key => Assert.Equal(JsonValueKind.Object, Schemas.Input(key).ValueKind));
    }

    [Fact]
    public void TheSettingDomainsDemandNothingAndTheWritingOnesDemandWhatTheCodeComputesFrom()
    {
        string[] free =
        [
            WorkDomains.AnalysisKey,
            WorkDomains.MaterialKey,
            WorkDomains.WorldKey,
            WorkDomains.CharacterKey,
            WorkDomains.FactionKey,
            WorkDomains.PlaceKey,
            WorkDomains.PlotKey
        ];

        Assert.All(free, key => Assert.Empty(WorkAgentDomains.Demands(key)));

        Assert.Equal([WorkDomains.PlotKey], WorkAgentDomains.Demands(WorkDomains.OutlineKey));
        Assert.Equal([WorkDomains.OutlineKey], WorkAgentDomains.Demands(WorkDomains.VolumeKey));

        Assert.Equal(
            [WorkDomains.OutlineKey, WorkDomains.VolumeKey],
            WorkAgentDomains.Demands(WorkDomains.ChapterKey));

        Assert.Equal(
            [WorkDomains.OutlineKey, WorkDomains.VolumeKey, WorkDomains.ChapterKey],
            WorkAgentDomains.Demands(WorkDomains.BlueprintKey));

        foreach (string key in WorkAgentDomains.Keys)
        {
            Assert.All(
                WorkAgentDomains.Demands(key),
                demanded => Assert.Contains(demanded, WorkAgentDomains.Requires(key)));
        }
    }

    [Fact]
    public void TheTwoProseDomainsCarryTheirPrerequisitesOnThePackageGateInstead()
    {
        Assert.Empty(WorkAgentDomains.Demands(WorkDomains.ManuscriptKey));
        Assert.Empty(WorkAgentDomains.Demands(WorkDomains.PolishKey));

        Assert.NotEmpty(WorkAgentDomains.Requires(WorkDomains.ManuscriptKey));
        Assert.False(string.IsNullOrWhiteSpace(Schemas.Notices.PackageMissing));
    }

    [Fact]
    public void ThePrerequisiteLineReachesExactlyTheDomainsThatHaveOne()
    {
        foreach (string key in Callable)
        {
            string instructions = Schemas.Instructions(key);

            if (WorkAgentDomains.Demands(key).Count == 0)
            {
                Assert.DoesNotContain("硬前置", instructions, StringComparison.Ordinal);

                continue;
            }

            Assert.Contains("硬前置", instructions, StringComparison.Ordinal);

            foreach (string demanded in WorkAgentDomains.Demands(key))
            {
                Assert.Contains(Schemas.Describe(demanded), instructions, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void TheCountRuleAndTheMainDirectiveAgreeThatAVagueBatchGetsAQuestion()
    {
        CultureInfo original = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");

            string count = Schemas.Input(WorkDomains.CharacterKey)
                .GetProperty("properties")
                .GetProperty(WorkArguments.Count)
                .GetProperty("description")
                .GetString()!;

            Assert.Contains("全书规模已经确认时不填，系统按规模表补齐", count, StringComparison.Ordinal);
            Assert.Contains("先用一句话问他要几条", count, StringComparison.Ordinal);
            Assert.DoesNotContain("作者没说数字就写 1", count, StringComparison.Ordinal);

            string main = new WorkDirectives(Schemas).Main;

            Assert.DoesNotContain("count 那一格必填", main, StringComparison.Ordinal);
            Assert.Contains("全书规模已经确认时不填，系统按规模表补齐", main, StringComparison.Ordinal);
            Assert.Contains("先用一句话问他要几条", main, StringComparison.Ordinal);
            Assert.DoesNotContain("作者没说数字就写 1", main, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void TheHeavyDomainsComeOutOneAtATimeAndTheRestComeInBatches()
    {
        Assert.Equal(WorkAgentDomains.Single, WorkAgentDomains.Batch(WorkDomains.AnalysisKey));
        Assert.Equal(WorkAgentDomains.Single, WorkAgentDomains.Batch(WorkDomains.MaterialKey));
        Assert.Equal(WorkAgentDomains.Single, WorkAgentDomains.Batch(WorkDomains.OutlineKey));
        Assert.Equal(WorkAgentDomains.Single, WorkAgentDomains.Batch(WorkDomains.ManuscriptKey));

        string[] batched =
        [
            WorkDomains.WorldKey,
            WorkDomains.CharacterKey,
            WorkDomains.FactionKey,
            WorkDomains.PlaceKey,
            WorkDomains.PlotKey,
            WorkDomains.VolumeKey,
            WorkDomains.ChapterKey,
            WorkDomains.BlueprintKey
        ];

        Assert.All(batched, key => Assert.Equal(WorkAgentDomains.Many, WorkAgentDomains.Batch(key)));
        Assert.All(WorkAgentDomains.Keys, key => Assert.True(WorkAgentDomains.Batch(key) > 0));
    }

    [Fact]
    public void TheUpstreamGraphAccumulatesAndNeverLoops()
    {
        Assert.Empty(WorkAgentDomains.Requires(WorkDomains.AnalysisKey));
        Assert.Equal([WorkDomains.AnalysisKey], WorkAgentDomains.Requires(WorkDomains.MaterialKey));
        Assert.Equal([WorkDomains.MaterialKey], WorkAgentDomains.Requires(WorkDomains.WorldKey));

        Assert.Equal(
            [WorkDomains.MaterialKey, WorkDomains.WorldKey, WorkDomains.CharacterKey],
            WorkAgentDomains.Requires(WorkDomains.FactionKey));

        Assert.DoesNotContain(WorkDomains.AnalysisKey, WorkAgentDomains.Requires(WorkDomains.WorldKey));
        Assert.DoesNotContain(WorkDomains.AnalysisKey, WorkAgentDomains.Requires(WorkDomains.PlotKey));

        string[] pool =
        [
            WorkDomains.MaterialKey,
            WorkDomains.WorldKey,
            WorkDomains.CharacterKey,
            WorkDomains.FactionKey,
            WorkDomains.PlaceKey
        ];

        Assert.Equal([.. pool, WorkDomains.PlotKey], WorkAgentDomains.Requires(WorkDomains.OutlineKey));

        Assert.Equal(
            [.. pool, WorkDomains.PlotKey, WorkDomains.OutlineKey],
            WorkAgentDomains.Requires(WorkDomains.VolumeKey));

        foreach (string key in WorkAgentDomains.Keys)
        {
            Assert.All(
                WorkAgentDomains.Requires(key),
                required => Assert.Contains(required, WorkAgentDomains.Keys));

            Assert.DoesNotContain(key, WorkAgentDomains.Requires(key));
        }

        Assert.All(WorkAgentDomains.Keys, key => Assert.False(Loops(key, [])));
    }

    [Fact]
    public void EveryInputSchemaCarriesTheThreeFixedArgumentsAndTheAskedFields()
    {
        foreach (string key in Callable)
        {
            JsonElement schema = Schemas.Input(key);
            IReadOnlyList<string> properties = Names(schema, "properties");
            IReadOnlyList<string> required = Values(schema, "required");

            Assert.Contains(WorkArguments.Query, properties);
            Assert.Contains(WorkArguments.Query, required);
            Assert.NotEmpty(properties);

            string[] asked = [.. WorkFields.Filled(key, WorkFieldFill.Input).Select(row => row.Key)];

            string[] backfilled = [.. WorkFields.Backfilled(key).Select(row => row.Key)];

            string[] optional = [.. WorkFields.Optional(key).Select(row => row.Key),
                .. key == WorkDomains.PlotKey ? new[] { "EventType" } : Array.Empty<string>()];

            Assert.All(asked, field => Assert.Contains(field, properties));

            Assert.All(
                asked.Except([.. backfilled, .. optional], StringComparer.Ordinal),
                field => Assert.Contains(field, required));

            Assert.All(backfilled, field => Assert.DoesNotContain(field, required));

            Assert.All(optional, field => Assert.DoesNotContain(field, required));

            if (WorkSchemas.NeedsScope(key))
            {
                Assert.Contains(WorkArguments.Scope, required);
            }
            else
            {
                Assert.DoesNotContain(WorkArguments.Scope, properties);
            }
        }
    }

    [Fact]
    public void TheSixDomainsWithoutAnyAskedFieldStillTakeAQuery()
    {
        string[] bare =
        [
            WorkDomains.WorldKey,
            WorkDomains.PlaceKey,
            WorkDomains.VolumeKey,
            WorkDomains.ChapterKey,
            WorkDomains.BlueprintKey,
            WorkDomains.ManuscriptKey
        ];

        foreach (string key in bare)
        {
            Assert.Empty(WorkFields.Filled(key, WorkFieldFill.Input));
            Assert.NotEmpty(Names(Schemas.Input(key), "properties"));
            Assert.Contains(WorkArguments.Query, Names(Schemas.Input(key), "properties"));
        }
    }

    [Fact]
    public void EveryOutputSchemaMatchesTheGeneratedFieldsPlusTitleAndCategory()
    {
        foreach (string key in WorkAgentDomains.Keys.Where(key => !WorkDomains.WritesProse(key)))
        {
            JsonElement schema = Entry(Schemas.Output(key));
            IReadOnlyList<string> properties = Names(schema, "properties");

            string[] written = [.. WorkFields.Filled(key, WorkFieldFill.Generated).Select(row => row.Key)];

            string[] numbered = WorkAgentDomains.Batch(key) > WorkAgentDomains.Single
                ? [WorkArguments.Index]
                : [];

            Assert.Equal(
                [.. numbered, WorkArguments.Title, .. written, .. Extra(key)],
                properties);

            Assert.Equal(properties, Values(schema, "required"));
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        }
    }

    [Fact]
    public void ABatchedDomainWrapsItsEntriesInOneArrayAndNumbersEachOne()
    {
        JsonElement batched = Schemas.Output(WorkDomains.CharacterKey);

        Assert.Equal([WorkArguments.Entries], Names(batched, "properties"));
        Assert.Equal([WorkArguments.Entries], Values(batched, "required"));

        JsonElement listed = batched.GetProperty("properties").GetProperty(WorkArguments.Entries);

        Assert.Equal("array", listed.GetProperty("type").GetString());
        Assert.Equal("integer", Entry(batched).GetProperty("properties")
            .GetProperty(WorkArguments.Index).GetProperty("type").GetString());

        JsonElement single = Schemas.Output(WorkDomains.OutlineKey);

        Assert.DoesNotContain(WorkArguments.Entries, Names(single, "properties"));
        Assert.DoesNotContain(WorkArguments.Index, Names(single, "properties"));
    }

    [Fact]
    public void TheSystemFilledFieldsShowUpInNeitherSchema()
    {
        foreach (string key in Callable)
        {
            foreach (WorkFieldRow row in WorkFields.Filled(key, WorkFieldFill.System))
            {
                Assert.DoesNotContain(row.Key, Names(Schemas.Input(key), "properties"));

                if (Schemas.Output(key).ValueKind == JsonValueKind.Object)
                {
                    Assert.DoesNotContain(row.Key, Names(Entry(Schemas.Output(key)), "properties"));
                }
            }
        }
    }

    [Fact]
    public void TheManuscriptNowCarriesProseAndItsChangesAndItsScopeIsAChapter()
    {
        JsonElement output = Schemas.Output(WorkDomains.ManuscriptKey);

        Assert.Equal(JsonValueKind.Object, output.ValueKind);
        Assert.Equal(
            [WorkChanges.TextField, WorkChanges.ChangesField],
            Names(output, "properties"));
        Assert.Equal(
            [WorkChanges.TextField, WorkChanges.ChangesField],
            Values(output, "required"));

        JsonElement changes = output.GetProperty("properties").GetProperty(WorkChanges.ChangesField);

        Assert.Equal(WorkLedger.Keys, Names(changes, "properties"));
        Assert.Equal(WorkLedger.Keys, Values(changes, "required"));

        JsonElement input = Schemas.Input(WorkDomains.ManuscriptKey);

        Assert.Equal(
            [WorkArguments.Query, WorkArguments.Scope],
            Values(input, "required"));

        Assert.Contains(
            "章节标识",
            input.GetProperty("properties").GetProperty(WorkArguments.Scope)
                .GetProperty("description").GetString()!,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheFieldTypesTurnIntoTheJsonShapesTheModelExpects()
    {
        JsonElement character = Entry(Schemas.Output(WorkDomains.CharacterKey)).GetProperty("properties");

        Assert.Equal("string", character.GetProperty("Gender").GetProperty("type").GetString());

        JsonElement relations = character.GetProperty("Relations");

        Assert.Equal("array", relations.GetProperty("type").GetString());
        Assert.Equal("object", relations.GetProperty("items").GetProperty("type").GetString());
        Assert.Equal(
            ["Target", "Type", "Emotion", "Note"],
            Names(relations.GetProperty("items"), "properties"));

        JsonElement faction = Entry(Schemas.Output(WorkDomains.FactionKey)).GetProperty("properties");

        Assert.Equal("string", faction.GetProperty("Leader").GetProperty("type").GetString());
        Assert.Equal("array", faction.GetProperty("CoreMembers").GetProperty("type").GetString());

        JsonElement outline = Entry(Schemas.Output(WorkDomains.OutlineKey)).GetProperty("properties");

        Assert.DoesNotContain(
            "TotalVolumeCount",
            Names(Entry(Schemas.Output(WorkDomains.OutlineKey)), "properties"));

        Assert.Equal("string", outline.GetProperty("Theme").GetProperty("type").GetString());

        JsonElement plot = Schemas.Input(WorkDomains.PlotKey).GetProperty("properties");

        Assert.Equal(
            [
                WorkPlotFields.VolumeMain,
                WorkPlotFields.MainPlot,
                WorkPlotFields.SidePlot,
                WorkPlotFields.Transition,
                WorkPlotFields.ForeshadowSetup,
                WorkPlotFields.ForeshadowReveal
            ],
            plot.GetProperty("EventType").GetProperty("enum").EnumerateArray().Select(value => value.GetString()));

        JsonElement blueprint = Entry(Schemas.Output(WorkDomains.BlueprintKey)).GetProperty("properties");

        Assert.Equal("string", blueprint.GetProperty("Pov").GetProperty("type").GetString());
        Assert.Equal("string", blueprint.GetProperty("Opening").GetProperty("type").GetString());
        Assert.False(blueprint.TryGetProperty("Scenes", out _));
        Assert.False(blueprint.TryGetProperty("Chapter", out _));
    }

    [Fact]
    public void EveryDeclaredFieldHasAModelFacingDescriptionSoNothingReachesTheModelAsABareKey()
    {
        List<string> bare = [];

        foreach (string key in WorkAgentDomains.Keys.Where(key => !WorkDomains.WritesProse(key)))
        {
            JsonElement properties = Entry(Schemas.Output(key)).GetProperty("properties");

            foreach (WorkFieldRow row in WorkFields.Filled(key, WorkFieldFill.Generated))
            {
                Described(properties.GetProperty(row.Key), key + "." + row.Key, bare);

                if (row.Kind != WorkFieldKind.Table)
                {
                    continue;
                }

                JsonElement children = properties.GetProperty(row.Key).GetProperty("items").GetProperty("properties");

                foreach (WorkFieldRow child in row.Children)
                {
                    if (child.Fill == WorkFieldFill.System)
                    {
                        continue;
                    }

                    Described(children.GetProperty(child.Key), key + "." + row.Key + "." + child.Key, bare);
                }
            }
        }

        Assert.Empty(bare);
    }

    [Fact]
    public void TheModelFacingTextDoesNotFollowTheInterfaceLanguage()
    {
        CultureInfo original = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");

            WorkSchemas chinese = new(NullLogger<WorkSchemas>.Instance);
            string first = chinese.Output(WorkDomains.CharacterKey).GetRawText();
            string firstInstructions = chinese.Instructions(WorkDomains.CharacterKey);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            WorkSchemas english = new(NullLogger<WorkSchemas>.Instance);

            Assert.Equal(first, english.Output(WorkDomains.CharacterKey).GetRawText());
            Assert.Equal(firstInstructions, english.Instructions(WorkDomains.CharacterKey));

            Assert.Equal(
                "身份",
                english.Input(WorkDomains.CharacterKey)
                    .GetProperty("properties")
                    .GetProperty("Identity")
                    .GetProperty("description")
                    .GetString());
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void TheMainAgentIsToldToTakeBothChineseAndEnglishInEitherLanguage()
    {
        CultureInfo original = CultureInfo.CurrentUICulture;

        try
        {
            WorkDirectives directives = new(new WorkSchemas(NullLogger<WorkSchemas>.Instance));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");

            string chinese = directives.Main;

            Assert.Contains("中文", chinese, StringComparison.Ordinal);
            Assert.Contains("英文", chinese, StringComparison.Ordinal);
            Assert.Contains("中文域显示名", chinese, StringComparison.Ordinal);
            Assert.Contains("不得在自然语言回复中夹带", chinese, StringComparison.Ordinal);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            string english = directives.Main;

            Assert.Contains("Chinese", english, StringComparison.Ordinal);
            Assert.Contains("English", english, StringComparison.Ordinal);
            Assert.Contains("localized Chinese display name", english, StringComparison.Ordinal);
            Assert.Contains("localized English display name", english, StringComparison.Ordinal);
            Assert.Contains("Never mix a domain's names", english, StringComparison.Ordinal);

            Assert.NotEqual(chinese, english);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void TheMainDirectiveSplitsTheOrderIntoTheSameTwoTiersTheCodeEnforces()
    {
        CultureInfo original = CultureInfo.CurrentUICulture;

        try
        {
            WorkDirectives directives = new(Schemas);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");

            string chinese = directives.Main;

            Assert.Contains("没有现成上游也照样能生成", chinese, StringComparison.Ordinal);
            Assert.Contains("有硬前置", chinese, StringComparison.Ordinal);
            Assert.Contains("退回一句写明缺哪几个域的提醒", chinese, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "作者没有现成上游时先引导补齐",
                chinese,
                StringComparison.Ordinal);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            string english = directives.Main;

            Assert.Contains("two tiers", english, StringComparison.Ordinal);
            Assert.Contains("hard prerequisites", english, StringComparison.Ordinal);
            Assert.Contains("naming exactly which domains are missing", english, StringComparison.Ordinal);
            Assert.Contains("fill the count field by these rules", english, StringComparison.Ordinal);
            Assert.Contains("leave the field out when the whole-book scale is already confirmed", english, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void TheResumeNudgeComesOutOfTheTextTableInBothLanguages()
    {
        CultureInfo original = CultureInfo.CurrentUICulture;

        try
        {
            WorkDirectives directives = new(new WorkSchemas(NullLogger<WorkSchemas>.Instance));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");

            string chinese = directives.Resume;

            Assert.NotEmpty(chinese);
            Assert.Contains("工具", chinese, StringComparison.Ordinal);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            string english = directives.Resume;

            Assert.NotEmpty(english);
            Assert.Contains("tools", english, StringComparison.Ordinal);

            Assert.NotEqual(chinese, english);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void TheBaseInstructionsNameTheDomainAndItsFieldsWithoutAnyHandWriting()
    {
        string instructions = Schemas.Instructions(WorkDomains.CharacterKey);

        Assert.Contains("角色条目", instructions, StringComparison.Ordinal);
        Assert.Contains("Personality（性格特征）", instructions, StringComparison.Ordinal);
        Assert.Contains("ListEntries", instructions, StringComparison.Ordinal);
        Assert.Contains("ReadEntry", instructions, StringComparison.Ordinal);

        Assert.Contains("ReadEntry", Schemas.Instructions(WorkDomains.CharacterKey), StringComparison.Ordinal);
        Assert.Contains("entryId", Schemas.Instructions(WorkDomains.CharacterKey), StringComparison.Ordinal);
    }

    [Fact]
    public void TheProseContractDescribesOneObjectAndNeverAsksForBareProse()
    {
        string contract = Schemas.OutputContract(WorkDomains.ManuscriptKey);

        Assert.Contains("完整闭合的 JSON 对象", contract, StringComparison.Ordinal);
        Assert.Contains(WorkChanges.TextField, contract, StringComparison.Ordinal);
        Assert.Contains(WorkChanges.ChangesField, contract, StringComparison.Ordinal);
        Assert.DoesNotContain("直接返回正文本身", contract, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", contract, StringComparison.Ordinal);

        Assert.Contains(
            WorkLedgerThresholds.WordCountFloorPercent.ToString(CultureInfo.InvariantCulture) + "%",
            contract,
            StringComparison.Ordinal);

        Assert.Contains(
            WorkLedgerThresholds.WordCountCeilingPercent.ToString(CultureInfo.InvariantCulture) + "%",
            contract,
            StringComparison.Ordinal);

        Assert.DoesNotContain("两成", contract, StringComparison.Ordinal);

        string polished = Schemas.OutputContract(WorkDomains.PolishKey);

        Assert.DoesNotContain("完整闭合的 JSON 对象", polished, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkChanges.ChangesField, polished, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", polished, StringComparison.Ordinal);

        Assert.Contains(
            WorkLedgerThresholds.PolishFloorPercent.ToString(CultureInfo.InvariantCulture) + "%",
            polished,
            StringComparison.Ordinal);

        Assert.Contains(
            WorkLedgerThresholds.PolishCeilingPercent.ToString(CultureInfo.InvariantCulture) + "%",
            polished,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheEditingRuleReachesEveryStructuredDomainAndNoProseDomain()
    {
        foreach (string key in WorkAgentDomains.Keys)
        {
            string instructions = Schemas.Instructions(key);

            if (WorkDomains.WritesProse(key))
            {
                Assert.DoesNotContain("entryId", instructions, StringComparison.Ordinal);

                continue;
            }

            Assert.Contains(Schemas.Lines.Editing!, instructions, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryReferenceFieldTellsTheModelItTakesIdentifiersAndNothingElse()
    {
        List<string> silent = [];

        foreach (string key in WorkAgentDomains.Keys.Where(key => !WorkDomains.WritesProse(key)))
        {
            JsonElement properties = Entry(Schemas.Output(key)).GetProperty("properties");

            foreach (WorkFieldRow row in WorkFields.Filled(key, WorkFieldFill.Generated))
            {
                if (row.Kind == WorkFieldKind.Reference)
                {
                    Identified(properties.GetProperty(row.Key), key + "." + row.Key, silent);
                }

                if (row.Kind != WorkFieldKind.Table)
                {
                    continue;
                }

                JsonElement children = properties.GetProperty(row.Key).GetProperty("items").GetProperty("properties");

                foreach (WorkFieldRow child in row.Children.Where(child => child.Kind == WorkFieldKind.Reference))
                {
                    Identified(children.GetProperty(child.Key), key + "." + row.Key + "." + child.Key, silent);
                }
            }
        }

        Assert.Empty(silent);
    }

    private static void Identified(JsonElement property, string path, List<string> silent)
    {
        if (!property.TryGetProperty("description", out JsonElement description)
            || description.GetString() is not { Length: > 0 } text
            || !text.Contains("只填", StringComparison.Ordinal))
        {
            silent.Add(path);
        }
    }

    [Fact]
    public void EveryDomainCarryingAReferenceGetsTheIdentifierOnlyRule()
    {
        foreach (string key in WorkAgentDomains.Keys.Where(key => !WorkDomains.WritesProse(key)))
        {
            if (WorkSchemas.Referencing(key))
            {
                Assert.Contains(Schemas.Lines.References!, Schemas.Instructions(key), StringComparison.Ordinal);

                continue;
            }

            Assert.DoesNotContain(Schemas.Lines.References!, Schemas.Instructions(key), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheStructuredContractForcesEveryFieldInOnePassInsteadOfLeavingItToRetries()
    {
        string contract = Schemas.OutputContract(WorkDomains.AnalysisKey);

        Assert.DoesNotContain("{0}", contract, StringComparison.Ordinal);
        Assert.Contains("每一个都要出现", contract, StringComparison.Ordinal);
        Assert.Contains("不要留空", contract, StringComparison.Ordinal);
        Assert.Contains("一个都不能少", Schemas.Instructions(WorkDomains.AnalysisKey), StringComparison.Ordinal);
    }

    private static IEnumerable<string> Extra(string domainKey)
    {
        return WorkDomains.Find(domainKey)?.CategorySource == WorkCategorySource.Fixed
            ? [WorkArguments.Category]
            : [];
    }

    private static JsonElement Entry(JsonElement schema)
    {
        return schema.ValueKind == JsonValueKind.Object
            && schema.TryGetProperty("properties", out JsonElement properties)
            && properties.TryGetProperty(WorkArguments.Entries, out JsonElement listed)
            && listed.TryGetProperty("items", out JsonElement item)
                ? item
                : schema;
    }

    private static void Described(JsonElement property, string path, List<string> bare)
    {
        if (!property.TryGetProperty("description", out JsonElement description)
            || string.IsNullOrWhiteSpace(description.GetString()))
        {
            bare.Add(path);
        }
    }

    private static bool Loops(string key, HashSet<string> walking)
    {
        if (!walking.Add(key))
        {
            return true;
        }

        foreach (string required in WorkAgentDomains.Requires(key))
        {
            if (Loops(required, walking))
            {
                return true;
            }
        }

        walking.Remove(key);

        return false;
    }

    private static IReadOnlyList<string> Names(JsonElement schema, string section)
    {
        return
        [
            .. schema.GetProperty(section).EnumerateObject().Select(property => property.Name)
        ];
    }

    private static IReadOnlyList<string> Values(JsonElement schema, string section)
    {
        return
        [
            .. schema.GetProperty(section).EnumerateArray().Select(value => value.GetString() ?? string.Empty)
        ];
    }
}
