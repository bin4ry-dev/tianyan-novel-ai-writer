using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed record WorkStage(
    string WorkId,
    string MaterialId,
    string CharacterId,
    string FactionId,
    string PlaceId,
    string PlotId,
    string OutlineId,
    string VolumeId,
    IReadOnlyList<string> ChapterIds,
    string BlueprintId);

public class WorksDomainSnapshotTests
{
    private const string Genre = "Lingyi";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IReadOnlyList<string> Callable { get; } =
        [.. WorkAgentDomains.Keys.Where(key => key != WorkDomains.PolishKey)];

    [Fact]
    public async Task EveryCallableDomainsFirstRoundComesOutAsOneWholeEnvelopeInTheFixedOrder()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);
        List<string> offenders = [];

        foreach (string key in Callable)
        {
            WorkStage source = key == WorkDomains.PlotKey ? await PlotStageAsync(works) : stage;
            Shot shot = await ShotAsync(works, source, key, Kind.First);

            Ordered(shot, key, offenders);
            Schemad(works, shot, key, offenders);
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task EveryBatchedDomainCarriesTheCountItWasAskedForIntoTheRequest()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);

        string[] counted = [.. Callable.Where(WorkSchemas.Counted)];

        Assert.Equal(5, counted.Length);

        List<string> offenders = [];

        foreach (string key in counted)
        {
            WorkStage source = key == WorkDomains.PlotKey ? await PlotStageAsync(works) : stage;
            Shot shot = await ShotAsync(works, source, key, Kind.Batch);

            Ordered(shot, key, offenders);
            Schemad(works, shot, key, offenders);

            if (shot.Call.Batch != Asked)
            {
                offenders.Add($"{key} 这一轮备出来的条数是 {shot.Call.Batch}，不是要的 {Asked}");
            }

            if (!shot.Sent.Contains(
                "\"" + WorkArguments.Count + "\":" + Asked.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal))
            {
                offenders.Add($"{key} 的请求里没有 count={Asked}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task EveryAllottedDomainFillsFromThePlanWhenToldToProceed()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);

        string[] allotted = [.. Callable.Where(WorkSchemas.Allotted)];

        Assert.Equal(
            [WorkDomains.VolumeKey, WorkDomains.ChapterKey, WorkDomains.BlueprintKey],
            allotted);

        List<string> offenders = [];

        foreach (string key in allotted)
        {
            Shot shot = await ShotAsync(works, stage, key, Kind.First);

            Ordered(shot, key, offenders);

            if (shot.Call.Batch <= 0)
            {
                offenders.Add($"{key} 从分配表里没算出条数");
            }

            if (!shot.Sent.Contains("<plan>", StringComparison.Ordinal))
            {
                offenders.Add($"{key} 的请求里缺 <plan>");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task EveryStructuredDomainsEditCallNamesTheEntryAndStillAsksForEveryField()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);

        string[] edited = [.. Callable.Where(key => !WorkDomains.WritesProse(key))];

        Assert.Equal(11, edited.Length);

        List<string> offenders = [];

        foreach (string key in edited)
        {
            Shot shot = await ShotAsync(works, stage, key, Kind.Edit);

            Ordered(shot, key, offenders);
            Schemad(works, shot, key, offenders);

            if (!shot.Sent.Contains(Entry(stage, key), StringComparison.Ordinal))
            {
                offenders.Add($"{key} 的编辑请求里没有点名 entryId");
            }

            if (shot.Call.Batch != 1)
            {
                offenders.Add($"{key} 带 entryId 时备出来的条数是 {shot.Call.Batch}，不是 1");
            }

            foreach (WorkFieldRow row in WorkFields.Filled(key, WorkFieldFill.Generated))
            {
                if (!shot.Sent.Contains(row.Key, StringComparison.Ordinal))
                {
                    offenders.Add($"{key} 的编辑这一轮没点到生成字段 {row.Key}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task TheProseRoundNamesTheTargetOnceAndRendersTheGateFromTheCodeConstants()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);
        Shot shot = await ShotAsync(works, stage, WorkDomains.ManuscriptKey, Kind.First);

        List<string> offenders = [];

        Ordered(shot, WorkDomains.ManuscriptKey, offenders);
        Schemad(works, shot, WorkDomains.ManuscriptKey, offenders);

        Assert.Empty(offenders);

        Assert.Equal(1, Counted(shot.Sent, PromptSpecs.TargetWordsMarker));
        Assert.Equal(0, Counted(shot.Sent, "目标字数："));

        Assert.Equal(
            PromptSpecs.TargetWords(BuiltIn(Genre)).ToString(CultureInfo.InvariantCulture),
            Numbered(shot.Sent, PromptSpecs.TargetWordsMarker));

        Assert.Contains(Percent(WorkLedgerThresholds.WordCountFloorPercent), shot.Sent, StringComparison.Ordinal);
        Assert.Contains(Percent(WorkLedgerThresholds.WordCountCeilingPercent), shot.Sent, StringComparison.Ordinal);

        Assert.DoesNotContain("两成", shot.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("0.85", shot.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("1.25", shot.Sent, StringComparison.Ordinal);

        Assert.Contains("<chapter_plan>", shot.Sent, StringComparison.Ordinal);
        Assert.Contains(WorkChanges.TextField, shot.Sent, StringComparison.Ordinal);
        Assert.Contains(WorkChanges.ChangesField, shot.Sent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePolishRoundArrivesAsItsOwnDomainCallAndCarriesTheProseOnceInTheTask()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);

        string prose = Filler(PromptSpecs.TargetWords(BuiltIn(Genre)));
        string chapterId = stage.ChapterIds[0];

        Assert.True(await works.Manuscript.TryWriteAsync(stage.WorkId, chapterId, prose, Token));

        WorkDomainAgent polish = works.Domain(WorkDomains.PolishKey);

        Assert.True(((IAgentDomain)polish).Callable);

        AgentPreparation handed = await polish.PrepareAsync(
            new AgentDomainCall(stage.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = chapterId,
                Arguments = Arguments(
                    (WorkArguments.Query, "润这一章"),
                    (WorkArguments.Scope, chapterId))
            },
            Token);

        Assert.Equal(WorkDomains.PolishKey, handed.Call.DomainKey);
        Assert.NotEqual(AgentInjection.None, handed.Injection);

        using AgentsFixture agents = new(new WorkDirectives(works.Schemas), polish);

        agents.Scripted.Says(JsonSerializer.Serialize(prose));

        await agents.Group.RunDomainAsync(polish, handed.Call, handed.Injection, Token);

        string sent = agents.Scripted.Prompts[0];

        Assert.Equal(1, Counted(sent, prose));

        Assert.Equal(1, Counted(sent, "<role>"));
        Assert.Equal(1, Counted(sent, "<output_contract>"));
        Assert.Contains("<task>", sent, StringComparison.Ordinal);
        Assert.Contains("<request>", sent, StringComparison.Ordinal);
        Assert.Contains(works.Schemas.Closing, sent, StringComparison.Ordinal);

        Assert.NotEmpty(works.Schemas.Instructions(WorkDomains.PolishKey));
        Assert.NotEmpty(works.Schemas.OutputContract(WorkDomains.PolishKey));
        Assert.Contains("资深网文精修编辑", sent, StringComparison.Ordinal);
        Assert.Contains("&lt;role&gt;", sent, StringComparison.Ordinal);
        Assert.Contains("只输出润色后的完整正文", sent, StringComparison.Ordinal);

        Assert.Null(Assert.IsType<ChatOptions>(Options(agents, 0)).ResponseFormat);

        Assert.DoesNotContain(
            prose,
            agents.Sessions.Raw(stage.WorkId, WorkDomains.PolishKey, null)!,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.PolishFloorPercent),
            sent,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.PolishCeilingPercent),
            sent,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheProseRewriteRoundSwapsTheRequestForARevisionAndKeepsTheRoleAndTheSchema()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);
        Shot shot = await ShotAsync(works, stage, WorkDomains.ManuscriptKey, Kind.Rewrite);

        List<string> offenders = [];

        Schemad(works, shot, WorkDomains.ManuscriptKey, offenders);

        Assert.Empty(offenders);

        Assert.Contains("<revision>", shot.Sent, StringComparison.Ordinal);
        Assert.Contains(WorkLedgerRules.WordCountOff, shot.Sent, StringComparison.Ordinal);
        Assert.Contains("<role>", shot.Sent, StringComparison.Ordinal);
        Assert.Contains("<output_contract>", shot.Sent, StringComparison.Ordinal);
        Assert.Contains("<chapter_plan>", shot.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("写这一章", shot.Sent, StringComparison.Ordinal);

        Assert.Contains(Percent(WorkLedgerThresholds.WordCountFloorPercent), shot.Sent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePolishRewriteRoundCarriesTheIssuesWithoutCarryingTheProseASecondTime()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);

        string chapterId = stage.ChapterIds[0];
        string prose = "林昭" + Filler(PromptSpecs.TargetWords(BuiltIn(Genre)) - 2);

        Assert.True(await works.Manuscript.TryWriteAsync(stage.WorkId, chapterId, prose, Token));

        WorkDomainAgent polish = works.Domain(WorkDomains.PolishKey);

        AgentDomainCall call = new(stage.WorkId, WorkDomains.PolishKey)
        {
            ScopeId = chapterId,
            Arguments = Arguments(
                (WorkArguments.Query, "润这一章"),
                (WorkArguments.Scope, chapterId))
        };

        AgentPreparation prepared = await polish.PrepareAsync(call, Token);

        call = prepared.Call;

        AgentReview failed = works.Review.Polished(
            stage.WorkId,
            chapterId,
            prose,
            prose.Replace("林昭", "那个人", StringComparison.Ordinal),
            ["林昭"]);

        Assert.False(failed.Passed);
        Assert.Contains(failed.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishDropped);

        string asked = await polish.RetryAsync(call, failed, Token);

        Assert.NotEmpty(asked);
        Assert.DoesNotContain(prose, asked, StringComparison.Ordinal);

        using AgentsFixture agents = new(new WorkDirectives(works.Schemas), polish);

        agents.Scripted.Says(JsonSerializer.Serialize(prose)).Turn().Says(JsonSerializer.Serialize(prose));

        await agents.Group.RunDomainAsync(polish, prepared.Call, prepared.Injection, Token);

        await agents.Group.RunDomainAsync(
            polish,
            prepared.Call with { Arguments = AgentRetries.Pack(asked) },
            prepared.Injection,
            Token);

        string second = agents.Scripted.Prompts[1];

        Assert.Contains("<revision>", second, StringComparison.Ordinal);
        Assert.Equal(1, Counted(second, prose));
        Assert.DoesNotContain(
            prose,
            agents.Sessions.Raw(stage.WorkId, WorkDomains.PolishKey, null)!,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheEnvelopeAndTheSchemaStillHoldOnAFreshCallAfterCompactionTrimsTheHistory()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);

        const string key = WorkDomains.CharacterKey;

        WorkDomainAgent domain = works.Domain(key);

        using AgentsFixture agents = new(new WorkDirectives(works.Schemas), domain);

        agents.Clients.Profile = agents.Clients.Profile with
        {
            Context = AgentContext.SmallestContext,
            MaxOutput = AgentContext.SmallestOutput
        };

        await Seed(agents);

        for (int slot = 0; slot < 80; slot++)
        {
            agents.Scripted.Says("{\"entries\":[]}").Turn();
        }

        int rounds = AgentContext.CompactionRounds + 4;

        for (int round = 0; round < rounds; round++)
        {
            AgentPreparation earlier = await works.Injection.PrepareAsync(
                WorkDomains.Find(key)!,
                new AgentDomainCall(stage.WorkId, key)
                {
                    Arguments = Arguments(
                        (WorkArguments.Query, "再铺一批角色" + string.Concat(Enumerable.Repeat("前情铺垫用来撑满上下文。", 160))),
                        (WorkArguments.Count, Asked)),
                    Batch = WorkAgentDomains.Batch(key)
                },
                Token);

            await agents.Group.RunDomainAsync(domain, earlier.Call, earlier.Injection, Token);
        }

        AgentPreparation last = await works.Injection.PrepareAsync(
            WorkDomains.Find(key)!,
            new AgentDomainCall(stage.WorkId, key)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, "LASTBODY 再来一批"),
                    (WorkArguments.Count, Asked)),
                Batch = WorkAgentDomains.Batch(key)
            },
            Token);

        await agents.Group.RunDomainAsync(domain, last.Call, last.Injection, Token);

        int at = -1;

        for (int position = 0; position < agents.Scripted.Prompts.Count; position++)
        {
            if (agents.Scripted.Prompts[position].Contains("LASTBODY", StringComparison.Ordinal))
            {
                at = position;
            }
        }

        Assert.True(at >= 0, "没抓到末轮的请求串");

        Shot shot = new(last.Call, agents.Scripted.Prompts[at], Options(agents, at));
        List<string> offenders = [];

        Ordered(shot, key, offenders);
        Schemad(works, shot, key, offenders);

        Assert.Empty(offenders);

        Assert.True(
            agents.Scripted.Sizes[at] < (2 * rounds) + 1,
            $"末轮入模 {agents.Scripted.Sizes[at]} 条消息，没见历史被压缩");
    }

    [Fact]
    public async Task NoDomainsSavedSessionEverKeepsTheOneShotContextItWasHandedThisRound()
    {
        using WorksFixture works = new();

        WorkStage stage = await StagedAsync(works);
        List<string> offenders = [];

        foreach (string key in Callable)
        {
            (Shot shot, AgentsFixture agents) = await StagedShotAsync(works, stage, key, Kind.First);

            using (agents)
            {
                string saved = agents.Sessions.Raw(stage.WorkId, key, null)
                    ?? string.Empty;

                if (saved.Length == 0)
                {
                    offenders.Add($"{key} 的会话状态是空的，「不含一次性注入」这条会在空状态上空过");

                    continue;
                }

                foreach ((string label, string block) in new[]
                {
                    ("背景", shot.Injection.Baseline),
                    ("前情", shot.Injection.Memory),
                    ("设定", shot.Injection.Design),
                    ("任务", shot.Injection.Task)
                })
                {
                    if (block.Length > 40 && saved.Contains(block, StringComparison.Ordinal))
                    {
                        offenders.Add($"{key} 的{label}整段落进了会话状态");
                    }
                }

                if (!saved.Contains(
                    WorkInjection.Named(shot.Call.Arguments, WorkArguments.Query)!,
                    StringComparison.Ordinal))
                {
                    offenders.Add($"{key} 的会话状态里没有请求正文");
                }
            }
        }

        Assert.Empty(offenders);
    }

    private const int Asked = 2;

    private const int AskedChapters = 24;

    private enum Kind
    {
        First,
        Batch,
        Edit,
        Rewrite
    }

    private sealed record Shot(AgentDomainCall Call, string Sent, ChatOptions? Options)
    {
        public AgentInjection Injection { get; init; } = AgentInjection.None;
    }

    private static void Ordered(Shot shot, string domainKey, List<string> offenders)
    {
        int role = shot.Sent.IndexOf("<role>", StringComparison.Ordinal);
        int contract = shot.Sent.IndexOf("<output_contract>", StringComparison.Ordinal);
        int request = shot.Sent.IndexOf("<" + AgentComposer.RequestTag + ">", StringComparison.Ordinal);
        int final = shot.Sent.IndexOf("<final_instructions>", StringComparison.Ordinal);

        if (role < 0)
        {
            offenders.Add($"{domainKey} 缺 <role>");
        }

        if (contract < 0)
        {
            offenders.Add($"{domainKey} 缺 <output_contract>");
        }

        if (request < 0)
        {
            offenders.Add($"{domainKey} 缺 <request>");
        }

        if (final < 0)
        {
            offenders.Add($"{domainKey} 缺 <final_instructions>");
        }

        if (role >= 0 && contract >= 0 && role > contract)
        {
            offenders.Add($"{domainKey} 的角色落在输出合同之后");
        }

        if (contract >= 0 && request >= 0 && contract > request)
        {
            offenders.Add($"{domainKey} 的输出合同落在请求之后");
        }

        if (request >= 0 && final >= 0 && request > final)
        {
            offenders.Add($"{domainKey} 的请求落在收尾指令之后");
        }

        if (shot.Sent.Contains("{0}", StringComparison.Ordinal))
        {
            offenders.Add($"{domainKey} 的入模串里有没填的 {{0}}");
        }

        if (WorkInjection.Named(shot.Call.Arguments, WorkArguments.Notice) is { Length: > 0 } notice)
        {
            offenders.Add($"{domainKey} 这一轮被闸退回了：{notice}");
        }
    }

    private static void Schemad(WorksFixture works, Shot shot, string domainKey, List<string> offenders)
    {
        if (WorkDomains.WritesProse(domainKey))
        {
            if (shot.Options?.ResponseFormat is not ChatResponseFormatJson shaped)
            {
                offenders.Add($"{domainKey} 这一轮没有按出参 schema 约束响应");

                return;
            }

            if (shaped.Schema?.GetRawText() != works.Schemas.Output(domainKey).GetRawText())
            {
                offenders.Add($"{domainKey} 入模的出参 schema 与 WorkSchemas 的那一份不是同一个");
            }

            if (!string.Equals(shaped.SchemaName, domainKey, StringComparison.Ordinal))
            {
                offenders.Add($"{domainKey} 的出参 schema 名字是 {shaped.SchemaName}");
            }

            return;
        }

        if (shot.Options?.ResponseFormat is not null)
        {
            offenders.Add($"{domainKey} 这一轮不该再强制 JSON 响应格式，交稿改走 {GenerationTools.Submit}");
        }

        if (shot.Options?.Tools?.FirstOrDefault(tool =>
            string.Equals(tool.Name, GenerationTools.Submit, StringComparison.Ordinal)) is not AIFunction submit)
        {
            offenders.Add($"{domainKey} 这一轮没有挂上交稿工具 {GenerationTools.Submit}");

            return;
        }

        if (submit.JsonSchema.GetRawText() != works.Schemas.Output(domainKey).GetRawText())
        {
            offenders.Add($"{domainKey} 交稿工具的 schema 与 WorkSchemas 的那一份不是同一个");
        }
    }

    private static ChatOptions? Options(AgentsFixture agents, int at)
    {
        return at < agents.Scripted.Options.Count ? agents.Scripted.Options[at] : null;
    }

    private static async Task<Shot> ShotAsync(
        WorksFixture works,
        WorkStage stage,
        string domainKey,
        Kind kind)
    {
        (Shot shot, AgentsFixture agents) = await StagedShotAsync(works, stage, domainKey, kind);

        agents.Dispose();

        return shot;
    }

    private static async Task<(Shot Shot, AgentsFixture Agents)> StagedShotAsync(
        WorksFixture works,
        WorkStage stage,
        string domainKey,
        Kind kind)
    {
        bool opened = domainKey == WorkDomains.BlueprintKey
            && kind != Kind.Edit
            && await works.Structure.CreateAsync(stage.WorkId, WorkDomains.ChapterKey, stage.VolumeId, null, Token) is not null;

        (Shot Shot, AgentsFixture Agents) staged = await PreparedShotAsync(works, stage, domainKey, kind);

        if (opened)
        {
            await works.PackAsync(stage.WorkId, Token);
        }

        return staged;
    }

    private static async Task<(Shot Shot, AgentsFixture Agents)> PreparedShotAsync(
        WorksFixture works,
        WorkStage stage,
        string domainKey,
        Kind kind)
    {
        WorkDomainAgent domain = works.Domain(domainKey);

        AgentPreparation prepared = await works.Injection.PrepareAsync(
            WorkDomains.Find(domainKey)!,
            new AgentDomainCall(stage.WorkId, domainKey)
            {
                ScopeId = Scope(stage, domainKey),
                Arguments = Asking(stage, domainKey, kind),
                Batch = WorkAgentDomains.Batch(domainKey)
            },
            Token);

        AgentsFixture agents = new(new WorkDirectives(works.Schemas), domain);

        await Seed(agents);

        agents.Scripted.Says(Answer(domainKey));

        AgentDomainCall sent = kind == Kind.Rewrite
            ? prepared.Call with { Arguments = AgentRetries.Pack(Revision(works)) }
            : prepared.Call;

        await agents.Group.RunDomainAsync(domain, sent, prepared.Injection, Token);

        Shot shot = new(prepared.Call, agents.Scripted.Prompts[0], Options(agents, 0))
        {
            Injection = prepared.Injection
        };

        return (shot, agents);
    }

    private static string Revision(WorksFixture works)
    {
        return works.Rewrite.Ask(
            new AgentReview(
                false,
                [
                    WorkLedgerRules.Issue(
                        WorkLedgerRules.WordCountOff,
                        WorkAllocation.Count(900),
                        WorkAllocation.Count(3000))
                ]),
            false);
    }

    private static string? Scope(WorkStage stage, string domainKey)
    {
        return domainKey switch
        {
            WorkDomains.ChapterKey or WorkDomains.BlueprintKey => stage.VolumeId,
            WorkDomains.ManuscriptKey or WorkDomains.PolishKey => stage.ChapterIds[0],
            _ => null
        };
    }

    private static string Entry(WorkStage stage, string domainKey)
    {
        return domainKey switch
        {
            WorkDomains.AnalysisKey => "Analysis-0001",
            WorkDomains.MaterialKey => stage.MaterialId,
            WorkDomains.WorldKey => "World-0001",
            WorkDomains.CharacterKey => stage.CharacterId,
            WorkDomains.FactionKey => stage.FactionId,
            WorkDomains.PlaceKey => stage.PlaceId,
            WorkDomains.PlotKey => stage.PlotId,
            WorkDomains.OutlineKey => stage.OutlineId,
            WorkDomains.VolumeKey => stage.VolumeId,
            WorkDomains.ChapterKey => stage.ChapterIds[0],
            _ => stage.BlueprintId
        };
    }

    private static JsonElement Asking(WorkStage stage, string domainKey, Kind kind)
    {
        List<(string Key, object Value)> pairs =
        [
            (WorkArguments.Query, Spoken(domainKey, kind))
        ];

        if (Scope(stage, domainKey) is { Length: > 0 } scopeId)
        {
            pairs.Add((WorkArguments.Scope, scopeId));
        }

        if (kind == Kind.Edit)
        {
            pairs.Add((WorkArguments.Entry, Entry(stage, domainKey)));
        }
        else if (WorkSchemas.Counted(domainKey))
        {
            pairs.Add((WorkArguments.Count, kind == Kind.Batch ? Asked : 1));
        }
        else if (WorkSchemas.Allotted(domainKey))
        {
            pairs.Add((WorkArguments.Proceed, true));
        }
        else if (WorkSchemas.Allocating(domainKey))
        {
            pairs.Add((WorkArguments.TotalChapters, AskedChapters));
        }

        foreach (WorkFieldRow row in WorkFields.Filled(domainKey, WorkFieldFill.Input))
        {
            if (row.Backfilled)
            {
                continue;
            }

            pairs.Add((row.Key, Given(stage, domainKey, row)));
        }

        return Arguments([.. pairs]);
    }

    private static object Given(WorkStage stage, string domainKey, WorkFieldRow row)
    {
        if (row.Kind == WorkFieldKind.Choice)
        {
            return row.Choices.Count > 0 ? row.Choices[0].Key : "未定";
        }

        if (row.Kind == WorkFieldKind.Reference)
        {
            return row.ReferenceDomainKey switch
            {
                WorkDomains.AnalysisKey => stage.MaterialId,
                WorkDomains.CharacterKey => stage.CharacterId,
                WorkDomains.FactionKey => stage.FactionId,
                WorkDomains.PlaceKey => stage.PlaceId,
                _ => stage.PlotId
            };
        }

        return row.Kind == WorkFieldKind.Number ? 1 : domainKey + "." + row.Key + " 作者给的那一句";
    }

    private static string Spoken(string domainKey, Kind kind)
    {
        return kind switch
        {
            Kind.Batch => domainKey + " 铺一批",
            Kind.Edit => domainKey + " 这一条改一改",
            Kind.Rewrite => domainKey + " 写这一章",
            _ => domainKey + " 起个头"
        };
    }

    private static string Answer(string domainKey)
    {
        if (domainKey == WorkDomains.ManuscriptKey)
        {
            return Produced(Filler(3000));
        }

        return WorkAgentDomains.Batch(domainKey) > WorkAgentDomains.Single
            ? "{\"" + WorkArguments.Entries + "\":[]}"
            : "{}";
    }

    private static async Task Seed(AgentsFixture agents)
    {
        string craft = BuiltIn(Genre);

        PromptRecord record = await agents.Prompts.CreateAsync(
            "题材手法层",
            WorkDomains.ManuscriptKey,
            craft);

        await agents.PromptOptions.SaveAsync(new PromptsOptions
        {
            States =
            [
                .. agents.PromptOptions.Current.States,
                new PromptState { Key = record.Key, IsEnabled = true }
            ]
        });

        Assert.Equal(craft.Trim(), agents.Catalog.ForDomain(WorkDomains.ManuscriptKey));
    }

    private static async Task<WorkStage> PlotStageAsync(WorksFixture works)
    {
        WorkItem work = await works.Library.CreateAsync(Token);
        works.Planner.Answer = new global::TY.Framework.UI.Dialogs.PlannerAnswer(Genre, 220, true);
        Assert.True(works.Planning.Ask(work.Id).Confirmed);
        Assert.True(WorkScaleStore.CurrentPlots(works.Scale.Read(work.Id)));
        string character = await EntryAsync(works, work.Id, WorkDomains.CharacterKey, "林昭");
        string faction = await EntryAsync(works, work.Id, WorkDomains.FactionKey, "御剑宗");
        string place = await EntryAsync(works, work.Id, WorkDomains.PlaceKey, "寒山");

        return new WorkStage(work.Id, string.Empty, character, faction, place,
            string.Empty, string.Empty, string.Empty, [], string.Empty);
    }

    private static async Task<WorkStage> StagedAsync(WorksFixture works)
    {
        WorkItem work = await works.Library.CreateAsync(Token);

        works.Prompts.Body = BuiltIn(Genre);
        works.Prompts.Words = PromptSpecs.TargetWords(works.Prompts.Body);

        Assert.True(works.Source.TryStore(
            work.Id,
            new WorkSourceBook("恐怖复苏", "佛前献花", "灵异", 4000, 1, "全本"),
            [new WorkSourceChapter(1, "第一章", "原文抄在这里，一整段都在。")]));

        string materialId = await EntryAsync(works, work.Id, WorkDomains.MaterialKey, "拆书素材");
        string worldId = await EntryAsync(works, work.Id, WorkDomains.WorldKey, "规则一条");
        string characterId = await EntryAsync(works, work.Id, WorkDomains.CharacterKey, "林昭");
        string factionId = await EntryAsync(works, work.Id, WorkDomains.FactionKey, "御剑宗");
        string placeId = await EntryAsync(works, work.Id, WorkDomains.PlaceKey, "寒山");

        await works.AllocateAsync(
            work.Id,
            20,
            Token,
            new WorkAllocationOptions { AskedChapters = 220, AskedVolumes = 2 });

        string plotId = works.Storage.Entries(work.Id, WorkDomains.PlotKey)[0].Id;
        string outlineId = works.Storage.Entries(work.Id, WorkDomains.OutlineKey)[0].Id;

        WorkIndexEntry volume = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        List<string> chapters = [];

        for (int number = 1; number <= 2; number++)
        {
            WorkIndexEntry chapter = (await works.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            await works.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(number),
                    ["Characters"] = WorkPlaceholders.Words([characterId]),
                    ["MainGoal"] = WorkPlaceholders.Word(new string('标', 60))
                },
                null,
                null,
                Token);

            chapters.Add(chapter.Id);
        }

        WorkIndexEntry blueprint = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.BlueprintKey,
            volume.Id,
            null,
            Token))!;

        await works.Entries.WriteAsync(
            work.Id,
            WorkDomains.BlueprintKey,
            blueprint.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(chapters[1])
            },
            null,
            null,
            Token);

        await works.PackAsync(work.Id, Token);

        _ = worldId;

        return new WorkStage(
            work.Id,
            materialId,
            characterId,
            factionId,
            placeId,
            plotId,
            outlineId,
            volume.Id,
            chapters,
            blueprint.Id);
    }

    private static async Task<string> EntryAsync(
        WorksFixture works,
        string workId,
        string domainKey,
        string title)
    {
        WorkIndexEntry entry = (await works.Structure.CreateAsync(workId, domainKey, null, null, Token))!;

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach (WorkFieldRow row in WorkFields.Filled(domainKey, WorkFieldFill.Generated))
        {
            if (row.Kind is WorkFieldKind.Text or WorkFieldKind.Choice)
            {
                fields[row.Key] = WorkPlaceholders.Word(
                    row.Kind == WorkFieldKind.Choice && row.Choices.Count > 0
                        ? row.Choices[0].Key
                        : new string('述', 60));
            }
        }

        await works.Entries.WriteAsync(workId, domainKey, entry.Id, fields, title, null, Token);

        return entry.Id;
    }

    private static readonly PromptBuiltIns Library = new(NullLogger<PromptBuiltIns>.Instance);

    private static string BuiltIn(string key)
    {
        string body = Library.Body(key);

        Assert.NotEmpty(body);

        return body;
    }

    private static string Filler(int words)
    {
        char[] written = new char[words];

        for (int index = 0; index < words; index++)
        {
            written[index] = (char)('一' + index);
        }

        return new string(written);
    }

    private static string Produced(string prose)
    {
        return "{\"" + WorkChanges.TextField + "\":" + JsonSerializer.Serialize(prose)
            + ",\"" + WorkChanges.ChangesField + "\":{" + Empty() + "}}";
    }

    private static JsonElement Written(string prose)
    {
        using JsonDocument document = JsonDocument.Parse(Produced(prose));

        return document.RootElement.Clone();
    }

    private static string Empty()
    {
        return string.Join(
            ",",
            WorkLedger.All.Select(partition =>
                "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));
    }

    private static string Percent(int value, string prefix = "")
    {
        return prefix + value.ToString(CultureInfo.InvariantCulture) + "%";
    }

    private static string Numbered(string body, string marker)
    {
        int index = body.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int start = index;

        while (index < body.Length && char.IsAsciiDigit(body[index]))
        {
            index++;
        }

        return body[start..index];
    }

    private static int Counted(string body, string mark)
    {
        int found = 0;
        int at = body.IndexOf(mark, StringComparison.Ordinal);

        while (at >= 0)
        {
            found++;
            at = body.IndexOf(mark, at + mark.Length, StringComparison.Ordinal);
        }

        return found;
    }

    private static JsonElement Arguments(params (string Key, object Value)[] pairs)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach ((string key, object value) in pairs)
            {
                writer.WritePropertyName(key);

                if (value is int number)
                {
                    writer.WriteNumberValue(number);
                }
                else if (value is bool flag)
                {
                    writer.WriteBooleanValue(flag);
                }
                else
                {
                    writer.WriteStringValue(value.ToString());
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
