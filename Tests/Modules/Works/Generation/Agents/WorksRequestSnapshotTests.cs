using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRequestSnapshotTests
{
    private const string Genre = "Lingyi";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheBudgetEstimateNeverUndershootsWhatTheModelActuallyReceives()
    {
        using WorksFixture works = new();

        string craft = BuiltIn(Genre);

        works.Prompts.Body = craft;

        WorkItem work = await Loaded(works);
        IReadOnlyList<string> chapters = Chapters(works, work.Id);

        WorkDomainAgent writer = works.Domain(WorkDomains.ManuscriptKey);

        await Booked(works, writer, work.Id, chapters[0], Mountain);
        await Booked(works, writer, work.Id, chapters[1], Inn);

        AgentPreparation prepared = await Prepared(works, work.Id, chapters[2]);

        Assert.Equal(string.Empty, Notice(prepared.Call));
        Assert.NotEqual(AgentInjection.None, prepared.Injection);

        WorkDomainAgent domain = works.Domain(WorkDomains.ManuscriptKey);

        using AgentsFixture agents = new(new WorkDirectives(works.Schemas), domain);

        await Seed(agents, craft);

        agents.Scripted.Says(Produced("剑光过后，山门只剩雪。"));

        await agents.Group.RunDomainAsync(domain, prepared.Call, prepared.Injection, Token);

        string sent = agents.Scripted.Prompts[0];

        int envelope = works.Envelope.Tokens(WorkDomains.ManuscriptKey, prepared.Call.Arguments);
        int history = works.Recall.History(WorkLedgerThresholds.ChapterEstimate);

        int injected = WorkTokens.Estimate(
            prepared.Injection.Baseline,
            prepared.Injection.Memory,
            prepared.Injection.Design,
            prepared.Injection.Task);

        Assert.True(
            WorkTokens.Estimate(sent) <= envelope + injected,
            $"实际入模 {WorkTokens.Estimate(sent)} token，估算只给了 {envelope + injected}");

        Assert.True(
            WorkTokens.Estimate(sent) > injected,
            $"实际入模 {WorkTokens.Estimate(sent)} token 没有超过注入的 {injected}，这一条断言没有咬住信封");

        Assert.True(
            envelope + injected + history + WorkBudgetPlan.SafetyTokens
                <= works.Budgets.Domains.InputTokens,
            "信封加注入加历史加安全余量已经越过模型的输入预算");
    }

    [Fact]
    public async Task TheRosterReachesTheModelOncePerChapterAndNeverPilesUpInTheHistory()
    {
        using WorksFixture works = new();

        WorkItem work = await Loaded(works);
        IReadOnlyList<string> chapters = Chapters(works, work.Id);

        WorkDomainAgent domain = works.Domain(WorkDomains.ManuscriptKey);

        using AgentsFixture agents = new(new WorkDirectives(works.Schemas), domain);

        const string Marker = "<references>\n{";

        AgentPreparation first = await Prepared(works, work.Id, chapters[0]);

        Assert.Equal(string.Empty, Notice(first.Call));

        agents.Scripted.Says(Produced(Mountain));

        await agents.Group.RunDomainAsync(domain, first.Call, first.Injection, Token);

        AgentDomainCall answered = first.Call with { Generated = Written(Mountain) };

        Assert.True((await domain.ReviewAsync(answered, Token)).Passed);

        await domain.WriteAsync(answered, Token);

        AgentPreparation second = await Prepared(works, work.Id, chapters[1]);

        Assert.Equal(string.Empty, Notice(second.Call));

        agents.Scripted.Says(Produced(Inn));

        await agents.Group.RunDomainAsync(domain, second.Call, second.Injection, Token);

        Assert.Equal(2, agents.Scripted.Prompts.Count);
        Assert.Equal(1, Counted(agents.Scripted.Prompts[0], Marker));
        Assert.Equal(1, Counted(agents.Scripted.Prompts[1], Marker));

        string saved = Decoded(agents.Sessions.Raw(work.Id, domain.Key, null)!);

        Assert.DoesNotContain("<references>", saved, StringComparison.Ordinal);
        Assert.True(Counted(saved, "<request>") >= 2, "两章的请求都应在历史里，否则「历史里没有花名册」这条是空过");
    }

    private static string Decoded(string raw)
    {
        using JsonDocument document = JsonDocument.Parse(raw);

        System.Text.StringBuilder text = new();

        Gather(document.RootElement, text);

        return text.ToString();
    }

    private static void Gather(JsonElement node, System.Text.StringBuilder text)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in node.EnumerateObject())
                {
                    Gather(property.Value, text);
                }

                break;

            case JsonValueKind.Array:
                foreach (JsonElement item in node.EnumerateArray())
                {
                    Gather(item, text);
                }

                break;

            case JsonValueKind.String:
                text.AppendLine(node.GetString());

                break;
        }
    }

    [Fact]
    public void TheEnvelopeCountsTheRoleTheContractTheRequestAndTheClosingLine()
    {
        using WorksFixture works = new();

        string craft = BuiltIn(Genre);

        works.Prompts.Body = craft;

        WorkDirectives directives = new(works.Schemas);

        JsonElement arguments = Arguments(
            (WorkArguments.Query, "写这一章"),
            (WorkArguments.Scope, "Chapter-0007"));

        int envelope = works.Envelope.Tokens(WorkDomains.ManuscriptKey, arguments);

        int instructions = WorkTokens.Estimate(AgentComposer.Instruct(
            works.Schemas.Instructions(WorkDomains.ManuscriptKey),
            craft,
            works.Schemas.OutputContract(WorkDomains.ManuscriptKey)));

        int asked = WorkTokens.Estimate(AgentComposer.Request(
            WorkRequests.Compose(arguments),
            directives.Closing));

        Assert.True(envelope >= instructions + asked, "信封没有盖住角色、合同、请求与收尾");

        works.Prompts.Body = string.Empty;

        Assert.True(
            works.Envelope.Tokens(WorkDomains.ManuscriptKey, arguments) < envelope,
            "换掉题材提示词之后信封没有跟着变");
    }

    [Fact]
    public void TheEnvelopeLeavesRoomForTheRewriteRoundNotJustTheFirstRound()
    {
        using WorksFixture works = new();

        JsonElement arguments = Arguments((WorkArguments.Query, "写这一章"));

        int envelope = works.Envelope.Tokens(WorkDomains.ManuscriptKey, arguments);

        AgentReview failed = new(
            false,
            [
                .. Enumerable.Range(0, WorkLedgerThresholds.RewriteIssues).Select(index =>
                    new AgentIssue(WorkLedgerRules.WordCountOff, AgentIssueSeverity.Error)
                    {
                        Arguments = [new string('因', 60), new string('果', 60)]
                    })
            ]);

        int revision = WorkTokens.Estimate(
            AgentComposer.Revision(works.Rewrite.Ask(failed, false)));

        int instructions = WorkTokens.Estimate(AgentComposer.Instruct(
            works.Schemas.Instructions(WorkDomains.ManuscriptKey),
            works.Prompts.Body,
            works.Schemas.OutputContract(WorkDomains.ManuscriptKey)));

        Assert.True(
            envelope >= instructions + revision,
            $"重写轮要 {instructions + revision} token，信封只给了 {envelope}");
    }

    [Fact]
    public async Task TheProseSampleOfAnEarlierChapterNeverLandsInTheSavedHistory()
    {
        using WorksFixture works = new();

        WorkItem work = await Loaded(works);
        IReadOnlyList<string> chapters = Chapters(works, work.Id);

        WorkDomainAgent domain = works.Domain(WorkDomains.ManuscriptKey);

        await Booked(works, domain, work.Id, chapters[0], Mountain);
        await Booked(works, domain, work.Id, chapters[1], Inn);

        AgentPreparation prepared = await Prepared(works, work.Id, chapters[2]);

        Assert.Equal(string.Empty, Notice(prepared.Call));
        Assert.Contains(Mark, prepared.Injection.Memory, StringComparison.Ordinal);

        await Alone(domain, prepared, Mark, Produced(Street));
    }

    private const string Mark = "剑光过后";

    private const string Mountain =
        "剑光过后，山门只剩雪。林昭抬手去接，掌心落下一片，凉得发烫。他沿着石阶往上走，廊柱上的朱漆剥了一半，"
        + "露出底下的木纹。供桌倒在偏殿门口，香灰铺了薄薄一层，有人踩过，又被新雪盖住大半。";

    private const string Inn =
        "客栈的灯芯爆了一下，桌上的茶已经凉透。掌柜趴在柜台后面打盹，算盘压着一本翻开的账簿。"
        + "门外更鼓响过两轮，雨丝斜斜地打进来，在门槛上洇出一道深色的边。林昭把斗笠挂上墙钉，拣了靠里的位子坐下。";

    private const string Street =
        "长街尽头的油灯次第亮起，挑担的小贩收了最后一笼蒸饼。墙根下的野猫叼着什么跑过，影子在青砖上一闪。"
        + "两个巡夜的差役提着灯笼走近，脚步声在湿巷里拖得很长，又慢慢远了。";

    [Fact]
    public async Task TheAnalysisSampleRidesTheOneShotTaskAndNeverReachesTheSavedHistory()
    {
        using WorksFixture works = new();

        WorkItem work = await works.Library.CreateAsync(Token);

        const string Sample = "SAMPLEMARK 第一章的原文抄在这里，一整段都在。";

        Assert.True(works.Source.TryStore(
            work.Id,
            new WorkSourceBook("恐怖复苏", "佛前献花", "灵异", Sample.Length, 1, "全本"),
            [new WorkSourceChapter(1, "第一章", Sample)]));

        WorkDomainAgent domain = works.Domain(WorkDomains.AnalysisKey);

        AgentPreparation prepared = await works.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.AnalysisKey)!,
            new AgentDomainCall(work.Id, WorkDomains.AnalysisKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, "拆这本书"),
                    (WorkArguments.Count, 1)),
                Batch = WorkAgentDomains.Batch(WorkDomains.AnalysisKey)
            },
            Token);

        Assert.Equal(string.Empty, Notice(prepared.Call));
        Assert.Contains(Sample, prepared.Injection.Task, StringComparison.Ordinal);

        await Alone(domain, prepared, Sample, "{\"entries\":[]}");
    }

    [Fact]
    public async Task TheReDeclaredProseRidesTheOneShotTaskAndNeverReachesTheSavedHistory()
    {
        using WorksFixture works = new();

        WorkItem work = await Loaded(works);
        string chapter = Chapters(works, work.Id)[0];

        const string Standing = "STANDINGMARK 已经写过的正文，这一轮只重新申报变更。";

        Assert.True(await works.Manuscript.TryWriteAsync(work.Id, chapter, Standing, Token));

        works.Manuscript.Mark(work.Id, chapter, WorkLedgerStanding.Stale);

        WorkDomainAgent domain = works.Domain(WorkDomains.ManuscriptKey);
        AgentPreparation prepared = await Prepared(works, work.Id, chapter);

        Assert.Equal(string.Empty, Notice(prepared.Call));
        Assert.Contains(Standing, prepared.Injection.Task, StringComparison.Ordinal);
        Assert.Contains("<source>", prepared.Injection.Task, StringComparison.Ordinal);

        await Alone(domain, prepared, Standing, Produced(Standing));
    }

    private static async Task Alone(
        WorkDomainAgent domain,
        AgentPreparation prepared,
        string block,
        string answer)
    {
        const string Revised = "REVISIONMARK 再改一版";

        using AgentsFixture agents = new(domain);

        agents.Scripted.Says(answer).Turn().Says(answer);

        await agents.Group.RunDomainAsync(domain, prepared.Call, prepared.Injection, Token);

        Assert.Equal(1, Counted(agents.Scripted.Prompts[0], block));

        string saved = agents.Sessions.Raw(prepared.Call.WorkId, domain.Key, null)!;

        Assert.DoesNotContain(block, saved, StringComparison.Ordinal);
        Assert.Contains(
            WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Query)!,
            saved,
            StringComparison.Ordinal);

        await agents.Group.RunDomainAsync(
            domain,
            prepared.Call with { Arguments = AgentRetries.Pack(Revised) },
            prepared.Injection,
            Token);

        Assert.Equal(1, Counted(agents.Scripted.Prompts[1], block));

        string again = agents.Sessions.Raw(prepared.Call.WorkId, domain.Key, null)!;

        Assert.DoesNotContain(block, again, StringComparison.Ordinal);
        Assert.Contains(Revised, again, StringComparison.Ordinal);
    }

    private static async Task Booked(
        WorksFixture works,
        WorkDomainAgent domain,
        string workId,
        string chapterId,
        string prose)
    {
        AgentPreparation opened = await Prepared(works, workId, chapterId);

        Assert.Equal(string.Empty, Notice(opened.Call));

        AgentDomainCall answered = opened.Call with { Generated = Written(prose) };

        AgentReview reviewed = await domain.ReviewAsync(answered, Token);

        Assert.True(reviewed.Passed, string.Join(" / ", reviewed.Issues.Select(issue => issue.RuleKey)));

        await domain.WriteAsync(answered, Token);

        Assert.Equal(WorkLedgerStanding.Booked, works.Manuscript.Standing(workId, chapterId));
    }

    private static async Task<AgentPreparation> Prepared(
        WorksFixture works,
        string workId,
        string chapterId)
    {
        return await works.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(workId, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapterId,
                Arguments = Arguments(
                    (WorkArguments.Query, "写这一章"),
                    (WorkArguments.Scope, chapterId)),
            },
            Token);
    }

    private static async Task<WorkItem> Loaded(WorksFixture works)
    {
        WorkItem work = await works.Library.CreateAsync(Token);

        await works.AllocateAsync(work.Id, 20, Token);

        WorkIndexEntry volume = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry character = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await works.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Identity"] = WorkPlaceholders.Word(new string('身', 60)),
                ["Personality"] = WorkPlaceholders.Word(new string('性', 60))
            },
            "林昭",
            null,
            Token);

        for (int number = 1; number <= 3; number++)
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
                    ["Characters"] = WorkPlaceholders.Words([character.Id]),
                    ["MainGoal"] = WorkPlaceholders.Word(new string('标', 60))
                },
                null,
                null,
                Token);
        }

        await works.PackAsync(work.Id, Token);

        return work;
    }

    private static IReadOnlyList<string> Chapters(WorksFixture works, string workId)
    {
        return [.. works.Storage.Entries(workId, WorkDomains.ChapterKey).Select(entry => entry.Id)];
    }

    private static async Task Seed(AgentsFixture agents, string craft)
    {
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

    private static readonly PromptBuiltIns Library = new(NullLogger<PromptBuiltIns>.Instance);

    private static string BuiltIn(string key)
    {
        string body = Library.Body(key);

        Assert.NotEmpty(body);

        return body;
    }

    private static string Notice(AgentDomainCall call)
    {
        return WorkInjection.Named(call.Arguments, WorkArguments.Notice) ?? string.Empty;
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
