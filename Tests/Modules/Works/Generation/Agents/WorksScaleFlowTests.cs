using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksScaleFlowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutAScaleTableABatchDomainStillRefusesForWantOfACount()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        AgentPreparation prepared = await fixture.Domain(WorkDomains.CharacterKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments(("query", "铺一批角色"))
            },
            Token);

        Assert.NotEqual(string.Empty, Notice(prepared.Call));
    }

    [Fact]
    public async Task WithAScaleTableTheSameCallNoLongerRefuses()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Settle(fixture, work.Id, "Xuanhuan", 800);

        AgentPreparation prepared = await fixture.Domain(WorkDomains.CharacterKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments(("query", "铺一批角色"))
            },
            Token);

        Assert.Equal(string.Empty, Notice(prepared.Call));
    }

    [Fact]
    public async Task TheOutlineNoLongerAsksForTheTotalOnceTheScaleTableHasIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        AgentPreparation before = await fixture.Domain(WorkDomains.OutlineKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Arguments(("query", "写大纲"))
            },
            Token);

        Assert.NotEqual(string.Empty, Notice(before.Call));

        Settle(fixture, work.Id, "Xuanhuan", 400);
        await FillPlots(fixture, work.Id);

        AgentPreparation after = await fixture.Domain(WorkDomains.OutlineKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Arguments(("query", "写大纲"))
            },
            Token);

        Assert.Equal(string.Empty, Notice(after.Call));
    }

    [Fact]
    public async Task TheMaterialResultCarriesTheScalePromptUntilTheAuthorAnswersIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(Prompted(await WriteMaterialAsync(fixture, work.Id, "第一次")));

        Settle(fixture, work.Id, "Dushi", 500);

        Assert.False(
            Prompted(await WriteMaterialAsync(fixture, work.Id, "第二次")),
            "定了规模表之后不该再提示");
    }

    [Fact]
    public async Task RefusingOnceStopsTheScalePromptFromComingBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(Prompted(await WriteMaterialAsync(fixture, work.Id, "第一次")));

        fixture.Planner.Cancels = true;
        fixture.Planning.Ask(work.Id);

        Assert.False(
            Prompted(await WriteMaterialAsync(fixture, work.Id, "第二次")),
            "作者拒绝过之后不该再提示");
    }

    [Fact]
    public async Task TheFirstPlotCallRemindsOnceAndNeverBlocks()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Settle(fixture, work.Id, "Xuanhuan", 800);

        AgentPreparation first = await fixture.Domain(WorkDomains.PlotKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.PlotKey)
            {
                Arguments = Arguments(("query", "写一批剧情"), ("count", "3"))
            },
            Token);

        Assert.Equal(string.Empty, Notice(first.Call));
        Assert.Single(fixture.Notifier.Shown);
        Assert.Equal(NotificationLevel.Information, fixture.Notifier.Shown[0].Level);
        Assert.True(fixture.Scale.Reminded(work.Id));

        await fixture.Domain(WorkDomains.PlotKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.PlotKey)
            {
                Arguments = Arguments(("query", "再写一批"), ("count", "3"))
            },
            Token);

        Assert.Single(fixture.Notifier.Shown);
    }

    [Fact]
    public async Task OncePlotsExistTheReminderNeverAppears()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Settle(fixture, work.Id, "Xuanhuan", 800);

        await fixture.SeedAsync(work.Id, 4, Token);

        await fixture.Domain(WorkDomains.PlotKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.PlotKey)
            {
                Arguments = Arguments(("query", "接着写"), ("count", "2"))
            },
            Token);

        Assert.Empty(fixture.Notifier.Shown);
    }

    [Fact]
    public async Task TheAllocationFrameComesFromTheGroupInsteadOfTheWiredInDefaults()
    {
        WorkAllocationOptions fast = WorkAllocation.Framed("FastPaced");
        WorkAllocationOptions slow = WorkAllocation.Framed("SlowBurn");
        WorkAllocationOptions unknown = WorkAllocation.Framed("根本没有这个组");

        Assert.Equal(5, fast.Weights[WorkPlotFields.MainPlot]);
        Assert.Equal(4, slow.Weights[WorkPlotFields.MainPlot]);
        Assert.Equal(2, slow.Weights[WorkPlotFields.Transition]);

        Assert.True(fast.StageShares["Climax"] > slow.StageShares["Climax"]);
        Assert.Equal(4, unknown.Weights[WorkPlotFields.MainPlot]);

        await Task.CompletedTask;
    }

    [Fact]
    public async Task TheScaleToolNeedsNoApprovalCardBecauseTheDialogIsTheConsent()
    {
        using WorksFixture fixture = new();

        WorkScaleTool tool = new(
            fixture.Planning,
            new global::TY.Tests.Framework.Common.RecordingLogger<WorkScaleTool>());

        Assert.False(tool.IsReadOnly);
        Assert.False(tool.AsksApproval);
        Assert.Equal("PlanScale", tool.Name);

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 600, true);

        object? said = await tool.InvokeAsync(
            new AgentToolCall(
                work.Id,
                Arguments(
                    (WorkAnalysisFields.GenreField, "Dushi"),
                    (WorkArguments.TotalChapters, "600"))),
            Token);

        AgentToolReply reply = Assert.IsType<AgentToolReply>(said);

        Assert.Equal(GenerationModes.Plan, reply.ModeKey);
        Assert.EndsWith(WorksPlanText.DirectiveScalePlanned, reply.Text, StringComparison.Ordinal);
        Assert.Equal(600, fixture.Scale.Chapters(work.Id));

        PlannerRequest asked = Assert.Single(fixture.Planner.Asked);

        Assert.Equal("Dushi", asked.ChoiceKey);
        Assert.Equal(600, asked.Value);
    }

    [Fact]
    public async Task ChoosingOneByOneInTheDialogTellsTheModelToSwitchToSingleStepMode()
    {
        using WorksFixture fixture = new();

        WorkScaleTool tool = new(
            fixture.Planning,
            new global::TY.Tests.Framework.Common.RecordingLogger<WorkScaleTool>());

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 50, false);

        AgentToolReply reply = Assert.IsType<AgentToolReply>(await tool.InvokeAsync(
            new AgentToolCall(work.Id, Arguments((WorkArguments.TotalChapters, "50"))),
            Token));

        Assert.Equal(GenerationModes.Step, reply.ModeKey);
        Assert.EndsWith(WorksPlanText.DirectiveScaleStepped, reply.Text, StringComparison.Ordinal);
        Assert.Equal(50, fixture.Scale.Chapters(work.Id));
    }

    [Fact]
    public async Task EveryOtherWritingToolStillAsksForApproval()
    {
        using WorksFixture fixture = new();

        WorkScaleTool scale = new(
            fixture.Planning,
            new global::TY.Tests.Framework.Common.RecordingLogger<WorkScaleTool>());

        Assert.False(scale.AsksApproval);

        WorkRemoveTool remove = new(
            fixture.Storage,
            fixture.Removals,
            fixture.Revisions,
            fixture.Scope,
            new global::TY.Tests.Framework.Common.RecordingLogger<WorkRemoveTool>());

        Assert.True(remove.AsksApproval, "删条目仍要审批");

        await Task.CompletedTask;
    }

    [Fact]
    public async Task TheConfirmedHundredChapterBudgetDrivesGenerationAllocationAndColdRead()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        Settle(fixture, work.Id, "Kongbu", 100);
        WorkScaleRecord record = fixture.Scale.Read(work.Id)!;
        Assert.True(WorkScaleStore.CurrentPlots(record));
        await FillPlots(fixture, work.Id);
        IReadOnlyList<WorkPlotEvent> events = fixture.Scale.PlotEvents(work.Id);
        Assert.Equal(21, events.Count);
        Assert.True(WorkScaleStore.FitsPlots(record, events, true));
        Assert.Empty(fixture.Scale.RemainingPlots(work.Id));

        AgentPreparation full = await fixture.Domain(WorkDomains.PlotKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.PlotKey) { Arguments = Arguments(("query", "继续")), Batch = 8 },
            Token);
        Assert.Equal(WorksPlanText.StatusPlotsFull, Notice(full.Call));
        AgentPreparation outline = await fixture.Domain(WorkDomains.OutlineKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey) { Arguments = Arguments(("query", "写大纲")) },
            Token);
        Assert.Empty(Notice(outline.Call));
        Assert.NotNull(WorkInjection.Structure(outline.Call.Arguments));
        AgentDomainCall saved = await fixture.Domain(WorkDomains.OutlineKey).WriteAsync(outline.Call with
        {
            Generated = JsonSerializer.SerializeToElement(new { title = "全书大纲", OneLineSummary = "完成调查并揭晓真相" })
        }, Token);
        Assert.Single(saved.Entries);
        fixture.Storage.Forget();
        Assert.True(fixture.Scale.PlotAllocationMatches(work.Id));
        WorkAllocationPlan allocated = fixture.Scale.Allocation(work.Id);
        Assert.Equal(100, allocated.TotalChapters);
        Assert.Equal(new[] { 15, 45, 25, 15 }, WorkAllocation.Stages.Select(stage =>
        {
            HashSet<string> ids = new(events.Where(plot => plot.Stage == stage).Select(plot => plot.Id));
            return allocated.Volumes.SelectMany(row => row.Quotas).Where(quota => ids.Contains(quota.PlotId)).Sum(quota => quota.Chapters);
        }));
        WorkVolumePlan volume = Assert.Single(allocated.Volumes);
        WorkAllocationPlan wrong = allocated with
        {
            Volumes =
            [
                volume with
                {
                    Quotas = [.. volume.Quotas.Select(quota => quota.PlotId == events.First(plot => plot.Stage == "Beginning").Id
                        ? quota with { Chapters = quota.Chapters + 1 }
                        : quota.PlotId == events.First(plot => plot.Stage == "Rising" && plot.EventType != WorkPlotFields.VolumeMain).Id ? quota with { Chapters = quota.Chapters - 1 } : quota)]
                }
            ]
        };
        Assert.False(fixture.Scale.TryAssign(work.Id, wrong));
        Assert.True(fixture.Scale.PlotAllocationMatches(work.Id));
        WorkIndexEntry builtVolume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        AgentPreparation chapter = await fixture.Domain(WorkDomains.ChapterKey).PrepareAsync(new AgentDomainCall(work.Id, WorkDomains.ChapterKey)
        {
            ScopeId = builtVolume.Id,
            Batch = 8,
            Arguments = Arguments(("query", "排章节"), ("count", "8"))
        }, Token);
        Assert.Empty(Notice(chapter.Call));
        Assert.Equal(8, WorkInjection.Slots(chapter.Call.Arguments).Count);
        Assert.All(WorkInjection.Slots(chapter.Call.Arguments), slot => Assert.Equal(WorkFrame.Plot(volume, slot.ChapterNumber), slot.PlotId));

        WorkPlotEvent changed = events.First(plot => plot.Stage == "Beginning");
        fixture.Storage.Mutate(work.Id, WorkDomains.PlotKey, rows =>
        {
            rows.First(row => row.Id == changed.Id).CategoryKey = "Ending";

            return true;
        });
        Assert.False(fixture.Scale.PlotAllocationMatches(work.Id));
        Assert.Contains(fixture.Packager.Check(work.Id), issue => issue.RuleKey == WorkLedgerRules.PlotBudgetConflict);
        AgentPreparation refusedChapter = await fixture.Domain(WorkDomains.ChapterKey).PrepareAsync(chapter.Call, Token);
        Assert.Equal(WorksPlanText.NoticePlotBudgetConflict, Notice(refusedChapter.Call));
    }

    [Fact]
    public async Task ZeroQuotaAndStaleConcurrentBatchesCannotCreatePlots()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        Settle(fixture, work.Id, "Kongbu", 100);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.PlotKey);
        AgentPreparation zero = await domain.PrepareAsync(new AgentDomainCall(work.Id, WorkDomains.PlotKey)
        {
            Arguments = Arguments(("query", "写过渡"), ("EventType", WorkPlotFields.Transition)),
            Batch = 8
        }, Token);
        Assert.Equal(WorksPlanText.StatusPlotsFull, Notice(zero.Call));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.PlotKey));

        AgentDomainCall ask = new(work.Id, WorkDomains.PlotKey)
        {
            Arguments = Arguments(("query", "埋线索"), ("EventType", WorkPlotFields.ForeshadowSetup)),
            Batch = 8
        };
        AgentPreparation first = await domain.PrepareAsync(ask, Token);
        AgentPreparation second = await domain.PrepareAsync(ask, Token);
        AgentDomainCall written = await domain.WriteAsync(first.Call with { Generated = PlotOutput(first.Call, 0) }, Token);
        Assert.Equal(3, written.Entries.Count);
        AgentDomainCall duplicate = await domain.WriteAsync(second.Call with { Generated = PlotOutput(second.Call, 30) }, Token);
        Assert.Empty(duplicate.Entries);
        Assert.Contains(duplicate.Issues, issue => issue.RuleKey == WorkLedgerRules.PlotBudgetConflict);
        Assert.Equal(3, fixture.Storage.Entries(work.Id, WorkDomains.PlotKey).Count);

        AgentPreparation late = await domain.PrepareAsync(new AgentDomainCall(work.Id, WorkDomains.PlotKey)
        {
            Arguments = Arguments(("query", "推进"), ("EventType", WorkPlotFields.MainPlot)),
            Batch = 2
        }, Token);
        Settle(fixture, work.Id, "Kongbu", 100);
        AgentDomainCall stale = await domain.WriteAsync(late.Call with { Generated = PlotOutput(late.Call, 50) }, Token);
        Assert.Empty(stale.Entries);
        Assert.Equal(3, fixture.Storage.Entries(work.Id, WorkDomains.PlotKey).Count);
    }

    [Fact]
    public async Task IncompletePlotBudgetStopsOutlineAndOldScaleRequiresConfirmation()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        Settle(fixture, work.Id, "Kongbu", 100);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.PlotKey);
        AgentPreparation one = await domain.PrepareAsync(new AgentDomainCall(work.Id, WorkDomains.PlotKey)
        {
            Arguments = Arguments(("query", "第一条"), ("count", "1")),
            Batch = 8
        }, Token);
        await domain.WriteAsync(one.Call with { Generated = PlotOutput(one.Call, 0) }, Token);
        AgentPreparation outline = await fixture.Domain(WorkDomains.OutlineKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey) { Arguments = Arguments(("query", "写大纲")) },
            Token);
        Assert.Equal(WorksPlanText.NoticePlotBudgetConflict, Notice(outline.Call));
        WorkScaleRecord old = fixture.Scale.Read(work.Id)!;
        old.PlotsVersion = 2;
        fixture.Store.Write(fixture.Layout.ScaleFile(work.Id), old, WorksFixtureJson.Default.WorkScaleRecord);
        AgentPreparation refused = await domain.PrepareAsync(one.Call, Token);
        Assert.Equal(WorksPlanText.NoticePlotBudgetConflict, Notice(refused.Call));
    }

    private static async Task FillPlots(WorksFixture fixture, string workId)
    {
        WorkDomainAgent domain = fixture.Domain(WorkDomains.PlotKey);
        AgentPlanStep step = new(WorkDomains.PlotKey, Arguments(("query", "按规模补齐剧情"), ("Storyline", "主线")));
        int done = 0;
        int rounds = 0;
        int target = 0;

        while (await domain.NextAsync(workId, step, new AgentPlanTally(done, rounds, []) { Asked = target }, Token) is { } next)
        {
            Assert.True(next.Runs, next.Notice);
            Assert.True(rounds < 200);
            target = next.Asked;
            AgentPreparation prepared = await domain.PrepareAsync(new AgentDomainCall(workId, WorkDomains.PlotKey)
            {
                Arguments = next.Arguments,
                Batch = domain.Batch
            }, Token);
            Assert.Empty(Notice(prepared.Call));
            AgentDomainCall written = await domain.WriteAsync(prepared.Call with { Generated = PlotOutput(prepared.Call, done) }, Token);
            Assert.NotEmpty(written.Entries);
            done += written.Entries.Count;
            rounds++;
        }

        Assert.Equal(target, done);
    }

    private static JsonElement PlotOutput(AgentDomainCall call, int before)
    {
        return JsonSerializer.SerializeToElement(new
        {
            entries = WorkInjection.Slots(call.Arguments).Select(slot => new
            {
                index = slot.Index,
                title = $"事件{before + slot.Index}",
                categoryKey = "Ending",
                EventType = WorkPlotFields.Transition,
                Storyline = "主线",
                OneLineSummary = "调查发生变化并得到新的结论",
                Steps = new[] { new { Title = "发现" }, new { Title = "调查" }, new { Title = "结果" } }
            }).ToArray()
        });
    }

    private static void Settle(WorksFixture fixture, string workId, string genreKey, int chapters)
    {
        fixture.Planner.Answer = new PlannerAnswer(genreKey, chapters, true);

        WorkPlanningResult settled = fixture.Planning.Ask(workId);

        Assert.True(settled.Confirmed);
    }

    private static async Task<AgentDomainCall> WriteMaterialAsync(
        WorksFixture fixture,
        string workId,
        string title)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.MaterialKey,
            null,
            null,
            Token))!;

        return await fixture.Domain(WorkDomains.MaterialKey).WriteAsync(
            new AgentDomainCall(workId, WorkDomains.MaterialKey)
            {
                Generated = Produced(entry.Id, title)
            },
            Token);
    }

    private static bool Prompted(AgentDomainCall written)
    {
        return written.Issues.Any(issue => issue.RuleKey == WorkLedgerRules.ScaleUnplanned);
    }

    private static JsonElement Produced(string entryId, string title)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("produced");
            writer.WriteStartObject();
            writer.WriteString("entryId", entryId);
            writer.WriteString("title", title);
            writer.WriteString("Summary", "素材要点");
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return global::TY.Framework.Common.Helpers.Json.JsonValues.Parse(buffer);
    }

    private static JsonElement Arguments(params (string Name, string Value)[] pairs)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach ((string name, string value) in pairs)
            {
                if (name == WorkArguments.Count && int.TryParse(value, out int number))
                {
                    writer.WriteNumber(name, number);
                }
                else
                {
                    writer.WriteString(name, value);
                }
            }

            writer.WriteEndObject();
        }

        return global::TY.Framework.Common.Helpers.Json.JsonValues.Parse(buffer);
    }

    private static string Notice(AgentDomainCall call)
    {
        return WorkInjection.Named(call.Arguments, WorkArguments.Notice) ?? string.Empty;
    }
}
