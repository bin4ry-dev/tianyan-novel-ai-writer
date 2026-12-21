using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSealDebtsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AFreshBookAsksForItsFirstPlotsWithoutAnyAlignmentCallsBeforeThem()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        await Land(fixture, domains, work.Id, WorkDomains.MaterialKey, "{\"title\":\"素材\"}");
        await Land(fixture, domains, work.Id, WorkDomains.WorldKey, "{\"title\":\"规则纪事\",\"categoryKey\":\"Framework\"}");
        await Land(fixture, domains, work.Id, WorkDomains.CharacterKey, Batch(("陆沉", "Protagonist"), ("温宁", "Major"), ("廖九", "Major")));
        await Land(fixture, domains, work.Id, WorkDomains.FactionKey, Batch(("守夜人", "Military"), ("冥途会", "Underground")));
        await Land(fixture, domains, work.Id, WorkDomains.PlaceKey, Batch(("长青殡仪馆", null), ("第三人民医院废墟", null)));

        WorkSealReport report = fixture.Seal.Before(work.Id, WorkDomains.PlotKey);

        Assert.Empty(report.Lagging);

        IAgentDomain plot = domains.Find(WorkDomains.PlotKey)!;
        AgentPreparation prepared = await plot.PrepareAsync(Asked(work.Id, WorkDomains.PlotKey, 2), Token);

        Assert.All(prepared.Debts, debt => Assert.NotEqual(WorkSealKind.Aligning.ToString(), Kind(debt)));
        Assert.DoesNotContain(prepared.Debts, debt => debt.Call.Arguments.TryGetProperty(WorkArguments.Lagging, out _));
        Assert.All(prepared.Debts, debt => Assert.True(debt.Call.Revises));
    }

    [Fact]
    public async Task AnUpstreamEditedAfterTheDomainWasBuiltStillTriggersAnAlignmentOfThatDomain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        string world = Assert.Single(Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.WorldKey,
            "{\"title\":\"规则纪事\",\"categoryKey\":\"Framework\"}"))).EntryId;

        await Land(fixture, domains, work.Id, WorkDomains.CharacterKey, Batch(("陆沉", "Protagonist")));

        Assert.Empty(fixture.Watermarks.Lagging(work.Id, WorkDomains.CharacterKey));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.WorldKey,
            world,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["OneLineSummary"] = JsonSerializer.SerializeToElement("复苏的第五年，规则开始互相吞并")
            },
            token: Token);

        WorkLagging lagging = Assert.Single(
            fixture.Watermarks.Lagging(work.Id, WorkDomains.CharacterKey),
            row => row.UpstreamKey == WorkDomains.WorldKey);

        Assert.Equal([world], lagging.EntryIds);
    }

    [Fact]
    public async Task AnAlignmentEditsTheEntriesItNamesAndNeverAddsANewOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        string world = Assert.Single(Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.WorldKey,
            "{\"title\":\"规则纪事\",\"categoryKey\":\"Framework\"}"))).EntryId;

        IReadOnlyList<AgentEntryRef> cast = Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.CharacterKey,
            Batch(("陆沉", "Protagonist"), ("温宁", "Major"))));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.WorldKey,
            world,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["OneLineSummary"] = JsonSerializer.SerializeToElement("复苏的第五年，规则开始互相吞并")
            },
            token: Token);

        IAgentDomain plot = domains.Find(WorkDomains.PlotKey)!;
        AgentPreparation prepared = await plot.PrepareAsync(Asked(work.Id, WorkDomains.PlotKey, 2), Token);

        AgentPreparation aligning = Assert.Single(
            prepared.Debts,
            debt => debt.Call.DomainKey == WorkDomains.CharacterKey
                && debt.Call.Arguments.TryGetProperty(WorkArguments.Lagging, out _));

        Assert.True(aligning.Call.Revises);
        Assert.False(aligning.Call.Arguments.TryGetProperty(WorkArguments.Query, out _));
        Assert.False(aligning.Call.Arguments.TryGetProperty("EventType", out _));
        Assert.Equal(
            cast.Select(entry => entry.EntryId).Order(StringComparer.Ordinal),
            Editable(aligning.Call.Arguments).Order(StringComparer.Ordinal));
        Assert.Equal(
            cast.Select(entry => entry.EntryId).Order(StringComparer.Ordinal),
            Targets(aligning.Call.Schema).Order(StringComparer.Ordinal));

        string revised = Complete(
            WorkDomains.CharacterKey,
            "{\"entries\":["
                + "{\"entryId\":\"" + cast[0].EntryId + "\",\"title\":\"陆沉\",\"categoryKey\":\"Protagonist\",\"Personality\":\"冷静，开始怀疑规则本身\"},"
                + "{\"entryId\":\"Character-9999\",\"title\":\"凭空多出来的人\",\"categoryKey\":\"Major\"}"
                + "]}");

        IAgentDomain character = domains.Find(WorkDomains.CharacterKey)!;
        AgentDomainCall written = await character.WriteAsync(
            aligning.Call with { Generated = JsonDocument.Parse(revised).RootElement.Clone() },
            Token);

        AgentEntryRef edited = Assert.Single(written.Entries);

        Assert.Equal(cast[0].EntryId, edited.EntryId);
        Assert.Equal(2, fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Count);
        Assert.Empty(fixture.Watermarks.Lagging(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task ACharacterEditedByAnAlignmentIsNotFlaggedAsADuplicateOfItself()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        IReadOnlyList<AgentEntryRef> cast = Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.CharacterKey,
            Batch(("陆沉", "Protagonist"), ("温宁", "Major"))));

        IAgentDomain character = domains.Find(WorkDomains.CharacterKey)!;

        AgentDomainCall own = new(work.Id, WorkDomains.CharacterKey)
        {
            Revises = true,
            Generated = Parsed("{\"entries\":[{\"entryId\":\"" + cast[0].EntryId + "\",\"title\":\"陆沉\"}]}")
        };

        Assert.DoesNotContain(
            (await character.ReviewAsync(own, Token)).Issues,
            issue => issue.RuleKey == WorkLedgerRules.SiblingDuplicate);

        AgentDomainCall stolen = own with
        {
            Generated = Parsed("{\"entries\":[{\"entryId\":\"" + cast[0].EntryId + "\",\"title\":\"温宁\"}]}")
        };

        Assert.Contains(
            (await character.ReviewAsync(stolen, Token)).Issues,
            issue => issue.RuleKey == WorkLedgerRules.SiblingDuplicate);
    }

    [Fact]
    public async Task AnAlignmentThatNamesNoExistingEntryIsSentBackForTheIdInsteadOfLanding()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        await Land(fixture, domains, work.Id, WorkDomains.CharacterKey, Batch(("陆沉", "Protagonist")));

        IAgentDomain character = domains.Find(WorkDomains.CharacterKey)!;

        AgentDomainCall unnamed = new(work.Id, WorkDomains.CharacterKey)
        {
            Revises = true,
            Generated = Parsed(Complete(
                WorkDomains.CharacterKey,
                "{\"entries\":[{\"title\":\"陆沉\",\"categoryKey\":\"Protagonist\"}]}"))
        };

        AgentReview review = await character.ReviewAsync(unnamed, Token);

        Assert.False(review.Passed);
        Assert.Contains(review.Issues, issue => issue.RuleKey == WorkLedgerRules.FieldsMissing);
    }

    [Fact]
    public async Task ARelationFillAsksOnlyForTheBlankCellAndForTheEntriesThatHoldIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        IReadOnlyList<AgentEntryRef> cast = Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.CharacterKey,
            Batch(("陆沉", "Protagonist"), ("温宁", "Major"), ("廖九", "Major"))));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            cast[0].EntryId,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Relations"] = JsonSerializer.SerializeToElement(new[]
                {
                    new Dictionary<string, object>
                    {
                        ["Target"] = cast[1].EntryId,
                        ["Type"] = "搭档",
                        ["Emotion"] = "信任",
                        ["Note"] = "一起追查灵异帖"
                    }
                })
            },
            token: Token);

        IAgentDomain plot = domains.Find(WorkDomains.PlotKey)!;
        AgentPreparation prepared = await plot.PrepareAsync(Asked(work.Id, WorkDomains.PlotKey, 2), Token);

        AgentPreparation filling = Assert.Single(
            prepared.Debts,
            debt => WorkSealing.Patching(debt.Call.Arguments));

        Assert.True(filling.Call.Revises);
        Assert.Equal([cast[1].EntryId], Editable(filling.Call.Arguments));
        Assert.Equal([cast[1].EntryId], Targets(filling.Call.Schema));
        Assert.Equal(
            new HashSet<string>(["entryId", "Relations"], StringComparer.Ordinal),
            new HashSet<string>(Required(filling.Call.Schema), StringComparer.Ordinal));
    }

    [Fact]
    public async Task FillingABlankRelationNeverMarksTheDownstreamForReview()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        IReadOnlyList<AgentEntryRef> cast = Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.CharacterKey,
            Batch(("陆沉", "Protagonist"), ("温宁", "Major"))));

        await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.FactionKey,
            "{\"entries\":[{\"index\":1,\"title\":\"守夜人\",\"categoryKey\":\"Military\",\"Leader\":\"" + cast[1].EntryId + "\"}]}");

        IAgentDomain character = domains.Find(WorkDomains.CharacterKey)!;

        using JsonDocument blanks = JsonDocument.Parse(
            "{\"blanks\":[{\"entryId\":\"" + cast[1].EntryId + "\",\"title\":\"温宁\",\"fieldKey\":\"Relations\",\"targetId\":\""
            + cast[0].EntryId + "\",\"targetTitle\":\"陆沉\"}],\"patch\":true}");

        AgentDomainCall filled = new(work.Id, WorkDomains.CharacterKey)
        {
            Revises = true,
            Arguments = blanks.RootElement.Clone(),
            Generated = Parsed(
                "{\"entries\":[{\"entryId\":\"" + cast[1].EntryId + "\",\"Relations\":[{\"Target\":\"" + cast[0].EntryId
                + "\",\"Type\":\"搭档\",\"Emotion\":\"依赖\",\"Note\":\"他替她挡下了第一次规则\"}]}]}")
        };

        await character.WriteAsync(filled, Token);

        Assert.Empty(fixture.Revisions.Pending(work.Id));
    }

    [Fact]
    public async Task ACoverageFillBeforeTheOutlineOnlyEditsAnExistingPlotAndNeverAddsOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        IReadOnlyList<AgentEntryRef> cast = Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.CharacterKey,
            Batch(("陆沉", "Protagonist"), ("温宁", "Major"))));

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlotKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Characters"] = JsonSerializer.SerializeToElement(new[] { cast[0].EntryId })
            },
            token: Token);

        Assert.Contains(fixture.Seal.Uncovered(work.Id), row => row.EntryId == cast[1].EntryId);

        WorkSealDebts debts = new(
            WorkDomains.Find(WorkDomains.OutlineKey)!,
            fixture.Storage,
            fixture.Seal,
            fixture.Schemas,
            () => domains,
            NullLogger.Instance);

        IReadOnlyList<AgentPreparation> owed = await debts.PrepareAsync(
            new AgentPreparation(new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Parsed("{\"query\":\"排大纲\"}")
            }),
            Token);

        AgentPreparation covering = Assert.Single(
            owed,
            debt => debt.Call.Arguments.TryGetProperty(WorkArguments.Uncovered, out _));

        Assert.Equal(WorkDomains.PlotKey, covering.Call.DomainKey);
        Assert.True(covering.Call.Revises);
        Assert.False(covering.Call.Arguments.TryGetProperty(WorkArguments.Query, out _));
        Assert.Equal([plot.Id], Editable(covering.Call.Arguments));
        Assert.Equal([plot.Id], Targets(covering.Call.Schema));

        string revised = Complete(
            WorkDomains.PlotKey,
            "{\"entries\":["
                + "{\"entryId\":\"" + plot.Id + "\",\"title\":\"夜巡\",\"Characters\":[\""
                + cast[0].EntryId + "\",\"" + cast[1].EntryId + "\"]},"
                + "{\"entryId\":\"Plot-9999\",\"title\":\"凭空多出来的剧情\"}"
                + "]}");

        AgentDomainCall written = await domains.Find(WorkDomains.PlotKey)!.WriteAsync(
            covering.Call with { Generated = Parsed(revised) },
            Token);

        Assert.Equal(plot.Id, Assert.Single(written.Entries).EntryId);
        Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.PlotKey));
        Assert.DoesNotContain(fixture.Seal.Uncovered(work.Id), row => row.EntryId == cast[1].EntryId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CharactersTheOutlineBuildsFromThePlotsWantedListDoNotSendFactionsOrPlacesIntoAnAlignment(bool edited)
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        AgentDomains domains = Domains(fixture);

        IReadOnlyList<AgentEntryRef> cast = Written(await Land(
            fixture,
            domains,
            work.Id,
            WorkDomains.CharacterKey,
            Batch(("陆沉", "Protagonist"))));

        Assert.Single(Written(await Land(fixture, domains, work.Id, WorkDomains.FactionKey, Batch(("守夜人", "Military")))));
        Assert.Single(Written(await Land(fixture, domains, work.Id, WorkDomains.PlaceKey, Batch(("长青殡仪馆", "Building")))));

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlotKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Characters"] = JsonSerializer.SerializeToElement(new[] { cast[0].EntryId }),
                [WorkPlotFields.Wanted] = JsonSerializer.SerializeToElement(new[]
                {
                    new Dictionary<string, string>
                    {
                        [WorkPlotFields.WantedName] = "老周",
                        [WorkPlotFields.WantedStanding] = "殡仪馆的夜班守灵人",
                        [WorkPlotFields.WantedNote] = "第一起怪事的目击者"
                    }
                })
            },
            token: Token);

        fixture.Seal.Settle(work.Id);

        if (edited)
        {
            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.CharacterKey,
                cast[0].EntryId,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    ["Personality"] = JsonSerializer.SerializeToElement("开始怀疑规则本身")
                },
                token: Token);
        }

        await domains.Find(WorkDomains.OutlineKey)!.PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Parsed("{\"query\":\"排大纲\",\"totalChapters\":40}")
            },
            Token);

        string stub = Assert.Single(
            fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey),
            entry => entry.Title == "老周").Id;

        foreach (string domainKey in new[] { WorkDomains.FactionKey, WorkDomains.PlaceKey })
        {
            IReadOnlyList<WorkLagging> lagging = fixture.Watermarks.Lagging(work.Id, domainKey);

            if (edited)
            {
                Assert.Equal(
                    [cast[0].EntryId, stub],
                    Assert.Single(lagging, row => row.UpstreamKey == WorkDomains.CharacterKey).EntryIds);
            }
            else
            {
                Assert.Empty(lagging);
            }
        }
    }

    private static async Task<object?> Land(
        WorksFixture fixture,
        AgentDomains domains,
        string workId,
        string domainKey,
        string generated)
    {
        string completed = Complete(domainKey, generated);

        DomainFunction function = new(
            domains.Find(domainKey)!,
            workId,
            new RecordingDomainHost(Runner(completed)),
            new DomainSink(),
            domains,
            new WorkDirectives(fixture.Schemas),
            NullLogger<AgentTools>.Instance);

        AIFunctionArguments packed = new()
        {
            [WorkArguments.Query] = "铺这一域"
        };

        foreach (WorkFieldRow row in WorkFields.Filled(domainKey, WorkFieldFill.Input))
        {
            if (WorkFields.Demanded(row))
            {
                packed[row.Key] = "示例";
            }
        }

        if (WorkSchemas.Counted(domainKey))
        {
            packed[WorkArguments.Count] = Produced(completed);
        }

        return await function.InvokeAsync(packed, Token);
    }

    private static AgentDomainCall Asked(string workId, string domainKey, int count)
    {
        using JsonDocument document = JsonDocument.Parse(
            "{\"query\":\"铺两个剧情事件\",\"EventType\":\"MainPlot\",\"count\":" + count + "}");

        return new AgentDomainCall(workId, domainKey)
        {
            Arguments = document.RootElement.Clone(),
            Batch = count
        };
    }

    private static string Kind(AgentPreparation debt)
    {
        return debt.Call.Arguments.TryGetProperty(WorkArguments.Lagging, out _)
            ? WorkSealKind.Aligning.ToString()
            : debt.Call.Arguments.TryGetProperty(WorkArguments.Uncovered, out _)
                ? WorkSealKind.Covering.ToString()
                : WorkSealKind.Filling.ToString();
    }

    private static IReadOnlyList<string> Editable(JsonElement arguments)
    {
        return
        [
            .. arguments.GetProperty(WorkArguments.Editable)
                .EnumerateArray()
                .Select(row => row.GetProperty(WorkArguments.Entry).GetString() ?? string.Empty)
        ];
    }

    private static IReadOnlyList<string> Targets(JsonElement schema)
    {
        return
        [
            .. schema.GetProperty("properties")
                .GetProperty(WorkArguments.Entries)
                .GetProperty("items")
                .GetProperty("properties")
                .GetProperty(WorkArguments.Entry)
                .GetProperty("enum")
                .EnumerateArray()
                .Select(value => value.GetString() ?? string.Empty)
        ];
    }

    private static IReadOnlyList<string> Required(JsonElement schema)
    {
        return
        [
            .. schema.GetProperty("properties")
                .GetProperty(WorkArguments.Entries)
                .GetProperty("items")
                .GetProperty("required")
                .EnumerateArray()
                .Select(value => value.GetString() ?? string.Empty)
        ];
    }

    private static IReadOnlyList<AgentEntryRef> Written(object? result)
    {
        Assert.False(result is string, "域工具没有落盘，退回了：" + result);

        return Assert.IsType<AgentDomainOutcome>(result).Entries;
    }

    private static string Batch(params (string Title, string? Category)[] rows)
    {
        return "{\"entries\":["
            + string.Join(
                ",",
                rows.Select((row, index) => "{\"index\":" + (index + 1) + ",\"title\":\"" + row.Title + "\""
                    + (row.Category is null ? string.Empty : ",\"categoryKey\":\"" + row.Category + "\"")
                    + "}"))
            + "]}";
    }

    private static JsonElement Parsed(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    private static int Produced(string generated)
    {
        using JsonDocument document = JsonDocument.Parse(generated);

        return document.RootElement.TryGetProperty(WorkArguments.Entries, out JsonElement listed)
            && listed.ValueKind == JsonValueKind.Array
                ? Math.Max(1, listed.GetArrayLength())
                : 1;
    }

    private static string Complete(string domainKey, string generated)
    {
        IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(domainKey, WorkFieldFill.Generated)];

        if (written.Count == 0 || JsonNode.Parse(generated) is not JsonObject root)
        {
            return generated;
        }

        if (root["entries"] is JsonArray entries)
        {
            foreach (JsonNode? entry in entries)
            {
                if (entry is JsonObject row)
                {
                    Fill(row, written);
                }
            }
        }
        else
        {
            Fill(root, written);
        }

        return root.ToJsonString();
    }

    private static void Fill(JsonObject entry, IReadOnlyList<WorkFieldRow> written)
    {
        foreach (WorkFieldRow row in written)
        {
            if (entry.ContainsKey(row.Key))
            {
                continue;
            }

            entry[row.Key] = row.Kind switch
            {
                WorkFieldKind.Number => JsonValue.Create(1),
                WorkFieldKind.Table => row.NonEmpty ? new JsonArray(Sample(row.Children)) : new JsonArray(),
                WorkFieldKind.Reference => row.Multiple ? new JsonArray() : JsonValue.Create(string.Empty),
                WorkFieldKind.Choice => JsonValue.Create(row.Choices.Count > 0 ? row.Choices[0].Key : "示例"),
                _ => JsonValue.Create("示例")
            };
        }
    }

    private static JsonObject Sample(IReadOnlyList<WorkFieldRow> children)
    {
        JsonObject row = [];

        foreach (WorkFieldRow child in children)
        {
            row[child.Key] = child.Kind switch
            {
                WorkFieldKind.Number => JsonValue.Create(1),
                WorkFieldKind.Reference => child.Multiple
                    ? new JsonArray(JsonValue.Create("示例"))
                    : JsonValue.Create("示例"),
                WorkFieldKind.Choice => JsonValue.Create(child.Choices.Count > 0 ? child.Choices[0].Key : "示例"),
                _ => JsonValue.Create("示例")
            };
        }

        return row;
    }

    private static AgentDomains Domains(WorksFixture fixture)
    {
        AgentDomains? built = null;

        built = new AgentDomains(
            WorkAgentDomains.Keys.Select(key => (IAgentDomain)fixture.Domain(key, () => built!)),
            new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>());

        return built;
    }

    private static DomainRunner Runner(string generated)
    {
        return (_, _, _, _) =>
        {
            using JsonDocument document = JsonDocument.Parse(generated);

            return ValueTask.FromResult<AgentDomainRun?>(new AgentDomainRun(document.RootElement.Clone(), 0, 0, 0));
        };
    }
}
