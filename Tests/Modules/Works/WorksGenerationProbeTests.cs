using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksGenerationProbeTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportTheRecallAloneOnASevenChapterBook()
    {
        ProbeReport report = new("记忆检索单测");

        using WorksFixture fixture = new();

        (string workId, WorkRecallQuery query) = await BookAsync(fixture);
        WorkRecallResult recalled = WorkRecallResult.Empty;

        for (int sample = 0; sample < 50; sample++)
        {
            recalled = await fixture.Retrieval.ReapAsync(workId, query, Token);
        }

        for (int sample = 0; sample < 300; sample++)
        {
            recalled = await report.MeasureAsync("C9 记忆检索一次", () => fixture.Retrieval.ReapAsync(workId, query, Token));
        }

        report.Output("C9 召回", Normalized(string.Join("\n", recalled.Recall), workId));
        report.Output("C9 首次出场", Normalized(string.Join("\n", recalled.Sightings), workId));
        report.Write(output);
    }

    [Fact(Explicit = true)]
    public async Task ReportTheDomainCallsBehindTheCharacterBatchAndTheChapterChain()
    {
        ProbeReport report = new("作品生成链");

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            await CharactersAsync(report);
            await ChainAsync(report);
            await CastAsync(report);
            await ManuscriptAsync(report);
        }

        report.Write(output);
    }

    private static async Task CharactersAsync(ProbeReport report)
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string scale = fixture.Layout.ScaleFile(work.Id);

        fixture.Store.Reads.Clear();

        object? first = await report.MeasureAsync("S3 第一批 8 个角色", () => WorksAgentToolsTests.ProbeInvoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            Characters(["沈砚", "林昭", "顾惜朝", "苏晚", "陆沉", "温言", "秦岳", "白芷"]),
            (WorkArguments.Query, "铺一批角色"),
            ("Identity", "御剑宗门人")));

        report.Count("S3 第一批读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));
        report.Count("S3 第一批读盘次数", fixture.Store.Reads.Count);
        fixture.Store.Reads.Clear();

        object? second = await report.MeasureAsync("S3 第二批 8 个角色（含近名）", () => WorksAgentToolsTests.ProbeInvoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            Characters(["林昭然", "沈砚秋", "叶孤", "楚狂", "萧然", "唐棠", "韩松", "柳青"]),
            (WorkArguments.Query, "再铺一批角色"),
            ("Identity", "御剑宗门人")));

        report.Count("S3 第二批读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));
        report.Count("S3 第二批读盘次数", fixture.Store.Reads.Count);

        report.Output("S3 第一批结果", Describe(first, work.Id));
        report.Output("S3 第二批结果", Describe(second, work.Id));
        report.Output("S3 角色索引", Rows(fixture, work.Id, WorkDomains.CharacterKey));
    }

    private static async Task ChainAsync(ProbeReport report)
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkAllocationPlan plan = await fixture.SeedAsync(work.Id, 20, Token);
        string scale = fixture.Layout.ScaleFile(work.Id);

        fixture.Store.Reads.Clear();

        object? outline = await report.MeasureAsync("S4 大纲一次", () => WorksAgentToolsTests.ProbeInvoke(
            fixture,
            work.Id,
            WorkDomains.OutlineKey,
            """{ "title": "全书大纲", "Theme": "以剑证道", "Overview": "逐卷推进" }""",
            (WorkArguments.Query, "写全书大纲"),
            ("Protagonist", "Character-0001"),
            ("Antagonist", "Character-0002")));

        report.Count("S4 大纲读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));
        report.Count("S4 大纲读盘次数", fixture.Store.Reads.Count);
        fixture.Store.Reads.Clear();

        object? volumes = await report.MeasureAsync("S4 分卷一批", () => WorksAgentToolsTests.ProbeInvoke(
            fixture,
            work.Id,
            WorkDomains.VolumeKey,
            WorksAgentToolsTests.ProbeBatch(plan.TotalVolumes, index => $$"""
                { "index": {{index}}, "title": "第{{index}}卷", "Theme": "卷主题{{index}}", "EndingState": "卷末状态{{index}}" }
                """),
            (WorkArguments.Query, "把全书划分到各卷"),
            (WorkArguments.Count, plan.TotalVolumes)));

        report.Count("S4 分卷读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));

        string first = fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey)[0].Id;

        fixture.Store.Reads.Clear();

        object? chapters = await report.MeasureAsync("S4 章纲一批", () => WorksAgentToolsTests.ProbeInvoke(
            fixture,
            work.Id,
            WorkDomains.ChapterKey,
            WorksAgentToolsTests.ProbeBatch(WorkAgentDomains.Many, index => $$"""
                { "index": {{index}}, "title": "第{{index}}章", "MainGoal": "目标{{index}}" }
                """),
            (WorkArguments.Query, "写头几章"),
            (WorkArguments.Scope, first),
            (WorkArguments.Count, WorkAgentDomains.Many)));

        report.Count("S4 章纲读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));
        report.Count("S4 章纲读盘次数", fixture.Store.Reads.Count);
        fixture.Store.Reads.Clear();

        object? blueprints = await report.MeasureAsync("S4 蓝图一批", () => WorksAgentToolsTests.ProbeInvoke(
            fixture,
            work.Id,
            WorkDomains.BlueprintKey,
            WorksAgentToolsTests.ProbeBatch(WorkAgentDomains.Many, index => $$"""
                { "index": {{index}}, "title": "第{{index}}章蓝图", "OneLineStructure": "结构{{index}}" }
                """),
            (WorkArguments.Query, "拆这几章的场景"),
            (WorkArguments.Scope, first),
            (WorkArguments.Count, WorkAgentDomains.Many)));

        report.Count("S4 蓝图读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));

        report.Output("S4 大纲结果", Describe(outline, work.Id));
        report.Output("S4 分卷结果", Describe(volumes, work.Id));
        report.Output("S4 章纲结果", Describe(chapters, work.Id));
        report.Output("S4 蓝图结果", Describe(blueprints, work.Id));
        report.Output("S4 章节索引", Rows(fixture, work.Id, WorkDomains.ChapterKey));
    }

    private static async Task CastAsync(ProbeReport report)
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        List<string> people = [];
        List<string> plots = [];

        for (int index = 0; index < 40; index++)
        {
            people.Add(fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, $"人物{index:D2}")!.Id);
        }

        for (int index = 0; index < 40; index++)
        {
            plots.Add(fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, $"剧情{index:D2}")!.Id);
        }

        for (int index = 0; index < plots.Count; index++)
        {
            string[] cast = index < 8
                ? [people[index * 4], people[(index * 4) + 1], people[(index * 4) + 2], people[(index * 4) + 3]]
                : [people[index % people.Count]];

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.PlotKey,
                plots[index],
                new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["Characters"] = JsonValues.Of(cast) },
                token: Token);
        }

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;

        for (int index = 0; index < 8; index++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!;

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkChapterFields.OwningPlotField] = JsonValues.Of(plots[index])
                },
                token: Token);
        }

        WorkCastReview review = new(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            fixture.Storage,
            fixture.Entries,
            new WorkReferences(fixture.Storage, fixture.EntityVectors, fixture.Entries));

        AgentDomainCall call = new(work.Id, WorkDomains.ChapterKey)
        {
            ScopeId = volume.Id,
            Generated = Produced(people)
        };

        IReadOnlyList<AgentIssue> issues = [];

        for (int sample = 0; sample < 10; sample++)
        {
            fixture.Store.Reads.Clear();

            issues = report.Measure("C2 章节审核一次（8 章 × 12 个引用）", () => review.Run(call));

            report.Count("C2 章节审核读盘次数", fixture.Store.Reads.Count);
        }

        report.Output(
            "C2 越界引用",
            string.Join("\n", issues.Select(issue => issue.RuleKey + "|" + string.Join("|", issue.Arguments))));
    }

    private static async Task<(string WorkId, WorkRecallQuery Query)> BookAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
        WorkIndexEntry character = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, null, null, Token))!;
        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlotKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(work.Id, WorkDomains.CharacterKey, character.Id, new Dictionary<string, JsonElement>(StringComparer.Ordinal), "林昭", null, Token);
        await fixture.Entries.WriteAsync(work.Id, WorkDomains.PlotKey, plot.Id, new Dictionary<string, JsonElement>(StringComparer.Ordinal), "旧年的约定", null, Token);

        List<string> chapters = [];

        for (int index = 0; index < 8; index++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!;

            chapters.Add(chapter.Id);

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index + 1),
                    ["Characters"] = JsonValues.Of([character.Id])
                },
                $"第{index + 1}章",
                null,
                Token);

            if (index < 7)
            {
                string prose = Prose(index, "林昭");

                Assert.True(fixture.Manuscript.TryWrite(work.Id, chapter.Id, prose));
                Assert.True(await fixture.Vectors.IndexAsync(work.Id, volume.Id, chapter.Id, prose, Token));
            }
        }

        for (int index = 0; index < 6; index++)
        {
            WorkLedgerEntry entry = new() { Chapter = chapters[index] };

            entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word(character.Id);

            fixture.Ledger.Commit(work.Id, volume.Id, new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [entry]
            });
        }

        WorkLedgerEntry foreshadow = new() { Chapter = chapters[1] };

        foreshadow.Fields["Foreshadow"] = WorkPlaceholders.Word(plot.Id);
        foreshadow.Fields[WorkLedger.ActionField] = WorkPlaceholders.Word(WorkLedger.Setup);

        fixture.Ledger.Commit(work.Id, volume.Id, new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
        {
            [WorkLedger.ForeshadowingsKey] = [foreshadow]
        });

        await fixture.PackAsync(work.Id, Token);

        return (work.Id, new WorkRecallQuery
        {
            Chapter = chapters[7],
            Characters = [character.Id],
            Foreshadowings = [plot.Id],
            Plan = "林昭回到山门，想起旧年的约定"
        });
    }

    private static async Task ManuscriptAsync(ProbeReport report)
    {
        using WorksFixture fixture = new();

        (string workId, WorkRecallQuery query) = await BookAsync(fixture);
        string scale = fixture.Layout.ScaleFile(workId);

        fixture.Store.Reads.Clear();

        AgentPreparation prepared = await report.MeasureAsync("S4 正文准备一次（注入、召回、门禁）", async () => await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(workId, WorkDomains.ManuscriptKey) { ScopeId = query.Chapter },
            Token));

        report.Count("S4 正文准备读 Scale.json 次数", fixture.Store.Reads.Count(path => path == scale));
        report.Count("S4 正文准备读盘次数", fixture.Store.Reads.Count);

        WorkRecallResult recalled = WorkRecallResult.Empty;

        for (int sample = 0; sample < 20; sample++)
        {
            recalled = await report.MeasureAsync("C9 记忆检索一次", () => fixture.Retrieval.ReapAsync(workId, query, Token));
        }

        report.Output("S4 正文准备注入", Normalized(string.Join(
            "\n§\n",
            prepared.Injection.Baseline,
            prepared.Injection.Memory,
            prepared.Injection.Design,
            prepared.Injection.Task,
            string.Join("|", prepared.Call.Issues.Select(issue => issue.RuleKey))), workId));
        report.Output("C9 召回", Normalized(string.Join("\n", recalled.Recall), workId));
        report.Output("C9 首次出场", Normalized(string.Join("\n", recalled.Sightings), workId));
    }

    private static string Characters(IReadOnlyList<string> titles)
    {
        return WorksAgentToolsTests.ProbeBatch(titles.Count, index =>
            "{\"index\":" + index + ",\"title\":\"" + titles[index - 1] + "\",\"categoryKey\":\"Major\",\"Gender\":\""
            + (index % 2 == 0 ? "女" : "男") + "\"}");
    }

    private static JsonElement Produced(IReadOnlyList<string> people)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(WorkArguments.Entries);

            for (int chapter = 0; chapter < 8; chapter++)
            {
                writer.WriteStartObject();
                writer.WriteString(WorkArguments.Title, $"第{chapter + 1}章");
                writer.WriteStartArray("Characters");

                for (int slot = 0; slot < 12; slot++)
                {
                    int picked = slot < 10 ? ((chapter * 3) + slot) % 32 : 32 + ((chapter + slot) % 8);

                    writer.WriteStringValue(people[picked]);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return JsonValues.Parse(buffer);
    }

    private static string Describe(object? result, string workId)
    {
        string text = result switch
        {
            AgentDomainOutcome outcome => string.Join(
                "\n",
                [
                    $"{outcome.DomainKey}|{outcome.Asked}|{outcome.Produced}|{outcome.Ceiling}|{outcome.Fault}",
                    .. outcome.Entries.Select(entry => $"{entry.DomainKey}|{entry.EntryId}|{entry.Title}|{entry.Category}")
                ]),
            null => "null",
            _ => result.GetType().Name + "|" + result
        };

        return Normalized(text, workId);
    }

    private static string Rows(WorksFixture fixture, string workId, string domainKey)
    {
        return Normalized(
            string.Join(
                "\n",
                fixture.Storage.Entries(workId, domainKey)
                    .Select(row => $"{row.Id}|{row.Title}|{row.CategoryKey}|{row.ParentId}")),
            workId);
    }

    private static string Normalized(string text, string workId)
    {
        return text.Replace(workId, "W", StringComparison.Ordinal);
    }

    private static string Prose(int chapter, string name)
    {
        string[] scenes =
        [
            "山门前的雪停了，石阶上只剩几行脚印，风从松林里穿过去，带着冷意。",
            "客栈的灯芯爆了一下，桌上的茶已经凉透，窗外传来更鼓，一声比一声远。",
            "码头的风裹着咸味，船工们喊着号子把箱子搬上跳板，木板吱呀作响。",
            "旧书阁里尘灰很厚，翻开的那一页写着三十年前的事，字迹已经发黄。"
        ];

        StringBuilder text = new();

        for (int paragraph = 0; text.Length < 2000; paragraph++)
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append(scenes[(chapter + paragraph) % scenes.Length]);

            if (paragraph % 3 == 0)
            {
                text.Append(name).Append("在第").Append(chapter + 1).Append("章里想起旧年的约定，没有说话。");
            }
        }

        return text.ToString();
    }
}
