using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksPlanStepsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACountedStepIsCutIntoBatchesNoLargerThanTheDomainCeiling()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.CharacterKey);
        AgentPlanStep step = Step(WorkDomains.CharacterKey, ("query", "主角团"), ("count", 20));
        int ceiling = WorkAgentDomains.Batch(WorkDomains.CharacterKey);

        Assert.True(ceiling < 20);

        AgentPlanUnit first = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;
        AgentPlanUnit second = (await domain.NextAsync(work.Id, step, Tally(ceiling, 1), Token))!;

        Assert.Equal(20, first.Asked);
        Assert.Equal(ceiling, Count(first));
        Assert.Equal(Math.Min(20 - ceiling, ceiling), Count(second));
        Assert.Equal("主角团", Text(first, "query"));
        Assert.Null(await domain.NextAsync(work.Id, step, Tally(20, 3), Token));
    }

    [Fact]
    public async Task ACountedStepWithoutACountRunsOnceAndLeavesTheCountToTheAuthor()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.CharacterKey);

        AgentPlanUnit asked = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.CharacterKey, ("query", "主角团")),
            Tally(0, 0),
            Token))!;

        AgentPlanUnit proceeding = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.CharacterKey, ("query", "主角团"), ("proceed", true)),
            Tally(0, 0),
            Token))!;

        Assert.True(asked.Runs);
        Assert.Equal(0, asked.Asked);
        Assert.Null(Count(asked));
        Assert.Equal(WorkAgentDomains.Batch(WorkDomains.CharacterKey), proceeding.Asked);
        Assert.Null(await domain.NextAsync(
            work.Id,
            Step(WorkDomains.CharacterKey, ("query", "主角团")),
            Tally(0, 1),
            Token));
    }

    [Fact]
    public async Task AResumedStepStopsOnceTheScaleTableIsMetEvenIfItsOldTargetWasLarger()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 800, true);
        fixture.Planning.Ask(work.Id);

        int wanted = fixture.Scale.Wanted(work.Id, WorkDomains.CharacterKey);

        Assert.True(wanted > 2);

        await fixture.Structure.CreateManyAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            [.. Enumerable.Repeat<string?>(null, wanted)],
            Token);

        WorkDomainAgent domain = fixture.Domain(WorkDomains.CharacterKey);
        AgentPlanStep step = Step(WorkDomains.CharacterKey, ("query", "主角团"));

        Assert.Null(await domain.NextAsync(
            work.Id,
            step,
            new AgentPlanTally(2, 0, []) { Asked = wanted },
            Token));
    }

    [Fact]
    public async Task AChapterStepFillsTheFirstVolumeBeforeMovingOnAndStopsWhenTheSlotsRunOut()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 3, 2);

        string first = await VolumeAsync(fixture, work.Id);
        string second = await VolumeAsync(fixture, work.Id);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.ChapterKey);
        AgentPlanStep step = Step(WorkDomains.ChapterKey, ("query", "把章节纲要排满"), ("count", 6));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.Equal(first, opening.ScopeId);
        Assert.Equal(first, Text(opening, WorkArguments.Scope));
        Assert.Equal(3, Count(opening));
        Assert.Equal(6, opening.Asked);

        await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, first, 3);

        AgentPlanUnit moving = (await domain.NextAsync(work.Id, step, Tally(3, 1), Token))!;

        Assert.Equal(second, moving.ScopeId);
        Assert.Equal(2, Count(moving));

        await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, second, 2);

        AgentPlanUnit closing = (await domain.NextAsync(work.Id, step, Tally(5, 2), Token))!;

        Assert.False(closing.Runs);
        Assert.Equal(WorkGate.Say(fixture.Schemas.Notices.SlotsFull, 5), closing.Remark);
        Assert.Empty(closing.Notice);
    }

    [Fact]
    public async Task ABlueprintStepOnlyCoversChaptersThatDoNotHaveOneYet()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 3, 2);

        string first = await VolumeAsync(fixture, work.Id);

        await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, first, 2);

        WorkDomainAgent domain = fixture.Domain(WorkDomains.BlueprintKey);
        AgentPlanStep step = Step(WorkDomains.BlueprintKey, ("query", "补蓝图"), ("proceed", true));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.Equal(first, opening.ScopeId);
        Assert.Equal(2, Count(opening));
        Assert.Equal(2, opening.Asked);

        await BlueprintsAsync(fixture, work.Id, first, chapters);

        Assert.Null(await domain.NextAsync(work.Id, step, Tally(2, 1), Token));
    }

    [Fact]
    public async Task TwoBlueprintsOnOneChapterDoNotCountAsCoveringTheChapterThatHasNone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 3);

        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 2);

        await BlueprintsAsync(fixture, work.Id, volume, [chapters[0], chapters[1]]);
        fixture.Storage.Mutate(work.Id, WorkDomains.BlueprintKey, rows =>
        {
            rows[1].ChapterId = chapters[0];

            return true;
        });

        WorkDomainAgent domain = fixture.Domain(WorkDomains.BlueprintKey);
        AgentPlanStep step = Step(WorkDomains.BlueprintKey, ("query", "补蓝图"), ("proceed", true));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.True(opening.Runs);
        Assert.Equal(volume, opening.ScopeId);
        Assert.Equal(1, Count(opening));
    }

    [Fact]
    public async Task AChapterStepStillSeesTheHoleThatADuplicateNumberLeftBehind()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 4);

        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 4);
        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, rows =>
        {
            rows[3].Id = "Chapter-0005";
            rows[3].Number = 2;

            return true;
        });

        Assert.Equal(4, fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Count);

        WorkDomainAgent domain = fixture.Domain(WorkDomains.ChapterKey);
        AgentPlanStep step = Step(WorkDomains.ChapterKey, ("query", "补章节"), ("proceed", true));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.True(opening.Runs);
        Assert.Equal(1, Count(opening));
    }

    [Fact]
    public async Task AManuscriptRangeIsReadAsChapterNumbersAndNamesTheHoleInTheMiddle()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 4);

        await fixture.Removals.RemoveAsync(work.Id, WorkDomains.ChapterKey, chapters[1], Token);

        foreach (string chapterId in new[] { chapters[0], chapters[2] })
        {
            Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapterId, "已写的正文", Token));
        }

        WorkDomainAgent domain = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentPlanUnit fourth = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.ManuscriptKey, ("query", "写第三到第四章"), ("from", 3), ("to", 4)),
            Tally(0, 0),
            Token))!;

        Assert.Equal(chapters[3], fourth.ScopeId);
        Assert.Equal(1, fourth.Passed);

        AgentPlanUnit hole = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.ManuscriptKey, ("query", "写第一到第三章"), ("from", 1), ("to", 3)),
            Tally(0, 0),
            Token))!;

        Assert.False(hole.Runs);
        Assert.Equal(WorkGate.Say(fixture.Schemas.Notices.ChapterMissing, "2"), hole.Remark);
    }

    [Fact]
    public async Task AManuscriptRangeSkipsWrittenChaptersAndClosesWhereTheOutlineEnds()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 3);

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[0], "第一章正文", Token));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.ManuscriptKey);
        AgentPlanStep step = Step(WorkDomains.ManuscriptKey, ("query", "接着写"), ("from", 1), ("to", 5));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.Equal(chapters[1], opening.ScopeId);
        Assert.Equal(5, opening.Asked);
        Assert.Equal(1, opening.Passed);
        Assert.Null(Text(opening, WorkArguments.From));
        Assert.Null(Text(opening, WorkArguments.To));

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[1], "第二章正文", Token));

        AgentPlanUnit moving = (await domain.NextAsync(work.Id, step, Tally(1, 1), Token))!;

        Assert.Equal(chapters[2], moving.ScopeId);

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[2], "第三章正文", Token));

        AgentPlanUnit closing = (await domain.NextAsync(work.Id, step, Tally(2, 2), Token))!;

        Assert.False(closing.Runs);
        Assert.Equal(WorkGate.Say(fixture.Schemas.Notices.OutlineEnded, 3), closing.Remark);
    }

    [Fact]
    public async Task AManuscriptStepThatNamesNoChaptersStopsAndAsksTheAuthor()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentPlanUnit halted = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.ManuscriptKey, ("query", "接着写")),
            Tally(0, 0),
            Token))!;

        Assert.False(halted.Runs);
        Assert.Equal(WorkGate.Say(fixture.Schemas.Notices.RangeMissing), halted.Notice);
    }

    [Fact]
    public async Task AManuscriptCountStartsFromTheFirstChapterNotWrittenYet()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 3);

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[0], "第一章正文", Token));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.ManuscriptKey);
        AgentPlanStep step = Step(WorkDomains.ManuscriptKey, ("query", "再写两章"), ("count", 2));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.Equal(chapters[1], opening.ScopeId);
        Assert.Equal(2, opening.Asked);
        Assert.Null(Count(opening));

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[1], "第二章正文", Token));

        Assert.Equal(chapters[2], (await domain.NextAsync(work.Id, step, Tally(1, 1), Token))!.ScopeId);
        Assert.Null(await domain.NextAsync(work.Id, step, Tally(2, 2), Token));
    }

    [Fact]
    public async Task APolishRangeWalksOnlyTheChaptersThatAlreadyHaveProse()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 4);

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[0], "第一章正文", Token));
        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapters[2], "第三章正文", Token));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.PolishKey);
        AgentPlanStep step = Step(WorkDomains.PolishKey, ("query", "润一遍"), ("from", 1), ("to", 4));

        AgentPlanUnit opening = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.Equal(chapters[0], opening.ScopeId);
        Assert.Equal(chapters[0], Text(opening, WorkArguments.Scope));
        Assert.Equal(2, opening.Asked);
        Assert.Null(Text(opening, WorkArguments.From));
        Assert.Null(Text(opening, WorkArguments.To));

        AgentPlanUnit second = (await domain.NextAsync(work.Id, step, Tally(1, 1), Token))!;

        Assert.Equal(chapters[2], second.ScopeId);
        Assert.Equal(2, second.Asked);

        Assert.Null(await domain.NextAsync(work.Id, step, Tally(2, 2), Token));
    }

    [Fact]
    public async Task APolishStepThatNamesOneChapterRunsThatOneAndStops()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 2);

        WorkDomainAgent domain = fixture.Domain(WorkDomains.PolishKey);

        AgentPlanStep step = Step(
            WorkDomains.PolishKey,
            ("query", "润这一章"),
            (WorkArguments.Scope, chapters[1]));

        AgentPlanUnit only = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.Equal(chapters[1], only.ScopeId);
        Assert.Equal(1, only.Asked);
        Assert.Null(await domain.NextAsync(work.Id, step, Tally(1, 1), Token));
    }

    [Fact]
    public async Task APolishStepThatNamesNoChaptersStopsAndAsksTheAuthor()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.PolishKey);

        AgentPlanUnit halted = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.PolishKey, ("query", "润一遍")),
            Tally(0, 0),
            Token))!;

        Assert.False(halted.Runs);
        Assert.Equal(WorkGate.Say(fixture.Schemas.Notices.PolishRangeMissing), halted.Notice);
        Assert.NotEmpty(halted.Notice);
    }

    [Fact]
    public async Task APolishCountTakesTheFirstChaptersThatHaveProse()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        IReadOnlyList<string> chapters = await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 3);

        foreach (string chapterId in chapters)
        {
            Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, chapterId, "一段正文", Token));
        }

        WorkDomainAgent domain = fixture.Domain(WorkDomains.PolishKey);
        AgentPlanStep step = Step(WorkDomains.PolishKey, ("query", "润两章"), ("count", 2));

        Assert.Equal(chapters[0], (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!.ScopeId);
        Assert.Equal(chapters[1], (await domain.NextAsync(work.Id, step, Tally(1, 1), Token))!.ScopeId);
        Assert.Null(await domain.NextAsync(work.Id, step, Tally(2, 2), Token));
    }

    [Fact]
    public async Task AChapterStepBeforeAnyVolumeExistsStopsWithTheMissingUpstream()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.ChapterKey);

        AgentPlanUnit halted = (await domain.NextAsync(
            work.Id,
            Step(WorkDomains.ChapterKey, ("query", "排章节"), ("count", 3)),
            Tally(0, 0),
            Token))!;

        Assert.False(halted.Runs);
        Assert.Equal(fixture.Injection.Unmet(WorkDomains.ChapterKey, work.Id), halted.Notice);
        Assert.NotEmpty(halted.Notice);
    }

    [Fact]
    public async Task AVolumeStepNeverAsksForMoreVolumesThanTheAllocationHolds()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 3, 2);
        await VolumeAsync(fixture, work.Id);

        WorkDomainAgent domain = fixture.Domain(WorkDomains.VolumeKey);
        AgentPlanStep step = Step(WorkDomains.VolumeKey, ("query", "再分几卷"), ("count", 3));

        AgentPlanUnit unit = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;

        Assert.True(unit.Runs);
        Assert.Equal(1, Count(unit));
        Assert.Equal(3, unit.Asked);
        Assert.Equal(WorkGate.Say(fixture.Schemas.Notices.VolumesFull, 2, 1, 1), unit.Remark);
        await VolumeAsync(fixture, work.Id);
        Assert.False((await domain.NextAsync(work.Id, step, Tally(1, 1), Token))!.Runs);
    }

    [Fact]
    public async Task VolumeChapterAndBlueprintCountsAreTrimmedToWhatTheConfirmedScaleStillHolds()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 3, 2);

        WorkDomainAgent volume = fixture.Domain(WorkDomains.VolumeKey);
        WorkDomainAgent chapter = fixture.Domain(WorkDomains.ChapterKey);
        WorkDomainAgent blueprint = fixture.Domain(WorkDomains.BlueprintKey);

        Assert.Equal(2, Counted(volume.Fit(work.Id, Step(WorkDomains.VolumeKey, ("query", "分卷"), ("count", 99)))));
        Assert.Equal(5, Counted(chapter.Fit(work.Id, Step(WorkDomains.ChapterKey, ("query", "排章"), ("count", 999)))));
        AgentPlanStep chapterStep = chapter.Fit(work.Id, Step(WorkDomains.ChapterKey, ("query", "排章"), ("count", 50)));
        Assert.Equal(5, Counted(blueprint.Fit(work.Id, Step(WorkDomains.BlueprintKey, ("query", "蓝图"), ("count", 30)), [chapterStep], 0)));
        Assert.Equal(0, Counted(blueprint.Fit(work.Id, Step(WorkDomains.BlueprintKey, ("query", "蓝图"), ("count", 999)))));
        Assert.Equal(5, Counted(chapter.Fit(work.Id, Step(WorkDomains.ChapterKey, ("query", "排章")))));
        Assert.Equal(5, Counted(chapter.Fit(work.Id, Step(WorkDomains.ChapterKey, ("query", "排章"), ("count", 3)))));

        string first = await VolumeAsync(fixture, work.Id);

        Assert.Equal(3, Counted(chapter.Fit(
            work.Id,
            Step(WorkDomains.ChapterKey, ("query", "排章"), (WorkArguments.Scope, first), ("count", 999)))));

        await VolumeAsync(fixture, work.Id);

        AgentPlanStep full = volume.Fit(work.Id, Step(WorkDomains.VolumeKey, ("query", "分卷"), ("count", 99)));

        Assert.Equal(0, Counted(full));
        Assert.Null(await volume.NextAsync(work.Id, full, Tally(0, 0), Token));
    }

    [Fact]
    public async Task TenVolumesRunInTwoBatchesAndResumeKeepsTheFullTarget()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        await OutlineAsync(fixture, work.Id, [.. Enumerable.Repeat(10, 10)]);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.VolumeKey);
        AgentPlanStep step = domain.Fit(work.Id, Step(WorkDomains.VolumeKey, ("query", "全书分卷"), ("count", 999)));
        AgentPlanUnit first = (await domain.NextAsync(work.Id, step, Tally(0, 0), Token))!;
        Assert.Equal(8, Count(first));

        for (int i = 0; i < 8; i++)
        {
            await VolumeAsync(fixture, work.Id);
        }

        AgentPlanStep resumed = domain.Fit(work.Id, step, [], 8);
        Assert.Equal(10, Counted(resumed));
        AgentPlanUnit second = (await domain.NextAsync(work.Id, resumed, Tally(8, 1), Token))!;
        Assert.Equal(2, Count(second));
        await VolumeAsync(fixture, work.Id);
        await VolumeAsync(fixture, work.Id);
        Assert.Null(await domain.NextAsync(work.Id, resumed, Tally(10, 2), Token));
    }

    [Fact]
    public async Task AResumedChapterTargetCountsAlreadyCompletedChaptersExactlyOnce()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        await OutlineAsync(fixture, work.Id, 100);
        string volume = await VolumeAsync(fixture, work.Id);
        await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 20);
        WorkDomainAgent chapter = fixture.Domain(WorkDomains.ChapterKey);
        AgentPlanStep old = Step(WorkDomains.ChapterKey, ("query", "全书"), ("count", 999));
        AgentPlanStep resumed = chapter.Fit(work.Id, old, [], 20);
        Assert.Equal(100, Counted(resumed));
        AgentPlanUnit next = (await chapter.NextAsync(work.Id, resumed, Tally(20, 1), Token))!;
        Assert.Equal(100, next.Asked);
        Assert.Equal(8, Count(next));
        await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 80);
        Assert.Null(await chapter.NextAsync(work.Id, resumed, Tally(100, 11), Token));
        WorkDomainAgent blueprint = fixture.Domain(WorkDomains.BlueprintKey);
        Assert.Equal(100, Counted(blueprint.Fit(work.Id, Step(WorkDomains.BlueprintKey, ("query", "补蓝图")))));
    }

    [Fact]
    public async Task BlueprintOnlyPlansCoverExistingChaptersRatherThanUnbuiltSlots()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        await OutlineAsync(fixture, work.Id, 100);
        string volume = await VolumeAsync(fixture, work.Id);
        await ChildrenAsync(fixture, work.Id, WorkDomains.ChapterKey, volume, 50);
        Assert.Equal(50, Counted(fixture.Domain(WorkDomains.BlueprintKey).Fit(work.Id,
            Step(WorkDomains.BlueprintKey, ("query", "补全")))));
    }

    [Fact]
    public async Task ASettingDomainCountIsLeftExactlyAsTheAuthorGaveIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await OutlineAsync(fixture, work.Id, 3, 2);

        AgentPlanStep step = Step(WorkDomains.CharacterKey, ("query", "主角团"), ("count", 40));

        Assert.Same(step, fixture.Domain(WorkDomains.CharacterKey).Fit(work.Id, step));
    }

    private static int? Counted(AgentPlanStep step)
    {
        return step.Arguments.TryGetProperty(WorkArguments.Count, out JsonElement value) ? value.GetInt32() : null;
    }

    public static AgentPlanStep Step(string domainKey, params (string Name, object Value)[] arguments)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach ((string name, object value) in arguments)
            {
                switch (value)
                {
                    case int number:
                        writer.WriteNumber(name, number);

                        break;

                    case bool flag:
                        writer.WriteBoolean(name, flag);

                        break;

                    default:
                        writer.WriteString(name, value.ToString());

                        break;
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return new AgentPlanStep(domainKey, document.RootElement.Clone());
    }

    private static AgentPlanTally Tally(int done, int rounds)
    {
        return new AgentPlanTally(done, rounds, []);
    }

    private static int? Count(AgentPlanUnit unit)
    {
        return unit.Arguments.TryGetProperty(WorkArguments.Count, out JsonElement value)
            ? value.GetInt32()
            : null;
    }

    private static string? Text(AgentPlanUnit unit, string name)
    {
        return unit.Arguments.TryGetProperty(name, out JsonElement value) ? value.ToString() : null;
    }

    private static async Task OutlineAsync(WorksFixture fixture, string workId, params int[] chapters)
    {
        List<WorkVolumePlan> volumes = [];
        int start = 1;

        for (int index = 0; index < chapters.Length; index++)
        {
            volumes.Add(new WorkVolumePlan(index + 1, start, start + chapters[index] - 1, [], []));
            start += chapters[index];
        }

        WorkAllocationPlan plan = new(chapters.Length, start - 1, volumes);
        fixture.SetScale(workId, plan);
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(WorkInjection.Describe(plan)))
        {
            fields[key] = value;
        }

        WorkIndexEntry outline = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.OutlineKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(workId, WorkDomains.OutlineKey, outline.Id, fields, null, null, Token);

        Assert.True(fixture.Injection.Allocation(workId).IsUsable);
    }

    private static async Task<string> VolumeAsync(WorksFixture fixture, string workId)
    {
        return (await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, null, null, Token))!.Id;
    }

    private static async Task BlueprintsAsync(
        WorksFixture fixture,
        string workId,
        string volumeId,
        IReadOnlyList<string> chapterIds)
    {
        foreach (string chapterId in chapterIds)
        {
            WorkIndexEntry blueprint = (await fixture.Structure.CreateAsync(
                workId,
                WorkDomains.BlueprintKey,
                volumeId,
                null,
                Token))!;

            await fixture.Entries.WriteAsync(
                workId,
                WorkDomains.BlueprintKey,
                blueprint.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(chapterId)
                },
                token: Token);
        }
    }

    private static async Task<IReadOnlyList<string>> ChildrenAsync(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string volumeId,
        int count)
    {
        List<string> ids = [];

        for (int index = 0; index < count; index++)
        {
            ids.Add((await fixture.Structure.CreateAsync(workId, domainKey, volumeId, null, Token))!.Id);
        }

        return ids;
    }
}
