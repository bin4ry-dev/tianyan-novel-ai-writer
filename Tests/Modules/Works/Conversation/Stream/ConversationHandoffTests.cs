using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Text;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationHandoffTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FinishingTheLastBlueprintsOfTheAllocationTableAsksWhetherToPack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        fixture.Confirm.Answer = false;

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);

        await handoff.OfferAsync(mark, Host([]), Token);

        ConfirmRequest asked = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(WorksPackageText.SectionPackageReady, asked.Title);
        Assert.Equal(WorksPackageText.MessagePackageReady, asked.Message);
        Assert.Equal(WorksPackageText.MenuPackageNow, asked.ConfirmText);
        Assert.Equal(WorksPackageText.MenuPackageLater, asked.CancelLabel);
        Assert.True(asked.ShowsCancelButton);
    }

    [Fact]
    public async Task PackingFromTheHandoffLeavesAPackageBehindAndSaysSoWithOneButton()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        List<string> reported = [];
        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);

        await handoff.OfferAsync(mark, Host(reported), Token);

        Assert.True(fixture.Packages.Packed(book.WorkId));
        Assert.Equal(WorkPackageState.Latest, fixture.Packages.Overall(book.WorkId));
        Assert.Equal(WorksPackageText.StatusPackageDone(WorkAllocation.Count(10)), reported[^1]);

        ConfirmRequest told = fixture.Confirm.Asked[1];

        Assert.Equal(WorksPackageText.SectionPackage, told.Title);
        Assert.Equal(WorksPackageText.MessagePackageFinished(WorkAllocation.Count(10)), told.Message);
        Assert.Equal(FormText.Confirm, told.ConfirmText);
        Assert.False(told.ShowsCancelButton);
    }

    [Fact]
    public async Task KeepingDesignTouchesNothingAtAll()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        fixture.Confirm.Answer = false;

        List<string> reported = [];
        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);

        await handoff.OfferAsync(mark, Host(reported), Token);

        Assert.Single(fixture.Confirm.Asked);
        Assert.False(fixture.Packages.Packed(book.WorkId));
        Assert.Empty(reported);
        Assert.DoesNotContain(PackagingPages.TabId, fixture.Documents.Tabs.Select(tab => tab.Id));
    }

    [Fact]
    public async Task ARoundThatLeavesBlueprintsShortAsksNothing()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 8);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[8]);

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task ChaptersShortOfTheAllocationTableAreNotDoneEvenWhenEveryOneCarriesABlueprint()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 8, blueprints: 7, planned: 10);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[7]);

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task ABookThatWasAlreadyCompleteBeforeTheRoundIsNotAskedAgain()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 10);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[0]);

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task ABookPackedWhileTheRoundRanIsLeftAlone()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);
        await fixture.PackAsync(book.WorkId, Token);

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task WithoutAnAllocationTableThereIsNoTargetToCallDoneSoNothingIsAsked()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9, planned: 0);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task TwoBlueprintsOnOneChapterLeaveAnotherChapterUncoveredSoTheCountAloneIsNotEnough()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[0]);

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task ChaptersAddedBeyondTheAllocationTableStillNeedTheirOwnBlueprints()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 10);

        fixture.Confirm.Answer = false;

        string eleventh = await ChapterAsync(fixture, book, 11);
        string twelfth = await ChapterAsync(fixture, book, 12);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark first = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, eleventh);

        await handoff.OfferAsync(first, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);

        ConversationHandoffMark second = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, twelfth);

        await handoff.OfferAsync(second, Host([]), Token);

        Assert.Equal(WorksPackageText.SectionPackageReady, Assert.Single(fixture.Confirm.Asked).Title);
    }

    [Fact]
    public async Task SwitchingToAnotherBookBeforeTheQuestionAsksNothing()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);

        fixture.Scope.Activate("Work-0099", "另一本");

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Empty(fixture.Confirm.Asked);
        Assert.False(fixture.Packages.Packed(book.WorkId));
    }

    [Fact]
    public async Task ARoundTheConversationNoLongerOwnsAsksNothing()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ConversationHandoff handoff = fixture.Handoff();
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);

        await handoff.OfferAsync(mark, new ConversationHandoffHost(_ => { }, () => false), Token);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public Task AFailedPackSaysWhatBlocksItAndPinsThatReportOnThePackagingPage()
    {
        return UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

            PackagingViewModel page = fixture.ViewModelPackaging();
            List<string> reported = [];
            ConversationHandoff handoff = Handoff(fixture, fixture.Confirm, new PackagingPages(fixture.Documents, page));
            ConversationHandoffMark mark = handoff.Mark(book.WorkId);

            await BlueprintAsync(fixture, book, book.ChapterIds[9]);
            string stranded = await BlueprintAsync(fixture, book, "Chapter-9999");

            await handoff.OfferAsync(mark, Host(reported), Token);

            IReadOnlyList<AgentIssue> issues = fixture.Packager.Check(book.WorkId);
            int errors = issues.Count(issue => issue.Severity == AgentIssueSeverity.Error);
            string blocked = WorksPackageText.StatusPackageBlocked(WorkAllocation.Count(errors));

            Assert.False(fixture.Packages.Packed(book.WorkId));
            Assert.Equal(blocked, reported[^1]);

            ConfirmRequest told = fixture.Confirm.Asked[1];

            Assert.Equal(WorksPackageText.SectionPackage, told.Title);
            Assert.Equal(WorksPackageText.MessagePackageBlocked(Listed(issues)), told.Message);
            Assert.Equal(WorksPackageText.MenuPackageOpen, told.ConfirmText);
            Assert.Equal(WorksPackageText.MenuPackageIgnore, told.CancelLabel);
            Assert.Contains(
                WorkLedgerRules.Message(WorkLedgerRules.Issue(WorkLedgerRules.PackageBlueprintWithoutChapter, stranded)),
                told.Message,
                StringComparison.Ordinal);

            Assert.Equal(PackagingPages.TabId, fixture.Documents.ActiveTab?.Id);
            Assert.Equal(blocked, page.Status);
        });
    }

    [Fact]
    public async Task ARepackThatFailsSaysTheEarlierPackageIsStillThereButOutOfDate()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 9, blueprints: 9, planned: 10);

        Assert.True((await fixture.Packager.PackAsync(book.WorkId, null, Token)).Packed);

        ScriptedConfirm confirm = new([true, false]);
        ConversationHandoff handoff = Handoff(fixture, confirm);
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        book.ChapterIds.Add(await ChapterAsync(fixture, book, 10));
        await BlueprintAsync(fixture, book, book.ChapterIds[9]);
        await BlueprintAsync(fixture, book, "Chapter-9999");

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Equal(
            WorksPackageText.MessagePackageBlockedKept(Listed(fixture.Packager.Check(book.WorkId))),
            confirm.Asked[1].Message);
        Assert.True(fixture.Packages.Packed(book.WorkId));
    }

    [Fact]
    public async Task LeavingAFailedPackAloneOpensNothing()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ScriptedConfirm confirm = new([true, false]);
        ConversationHandoff handoff = Handoff(fixture, confirm);
        ConversationHandoffMark mark = handoff.Mark(book.WorkId);

        await BlueprintAsync(fixture, book, book.ChapterIds[9]);
        await BlueprintAsync(fixture, book, "Chapter-9999");

        await handoff.OfferAsync(mark, Host([]), Token);

        Assert.Equal(2, confirm.Asked.Count);
        Assert.Equal(WorksPackageText.MessagePackageBlocked(Listed(fixture.Packager.Check(book.WorkId))), confirm.Asked[1].Message);
        Assert.DoesNotContain(PackagingPages.TabId, fixture.Documents.Tabs.Select(tab => tab.Id));
        Assert.False(fixture.Packages.Packed(book.WorkId));
    }

    [Fact]
    public Task AnOpenPackagingPageShowsTheFreshPackRightAway()
    {
        return UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

            PackagingViewModel page = fixture.ViewModelPackaging();
            PackagingPages pages = new(fixture.Documents, page);

            pages.Open();

            ConversationHandoff handoff = Handoff(fixture, fixture.Confirm, pages);
            ConversationHandoffMark mark = handoff.Mark(book.WorkId);

            await BlueprintAsync(fixture, book, book.ChapterIds[9]);

            await handoff.OfferAsync(mark, Host([]), Token);

            if (page.LoadCommand.ExecutionTask is { } loading)
            {
                await loading;
            }

            Assert.Equal(WorksPackageText.StatusPackageDone(WorkAllocation.Count(10)), page.Status);
            Assert.StartsWith(WorksPackageText.StatusPackageLatest, page.State, StringComparison.Ordinal);
            Assert.Equal(
                WorksPackageText.SummaryCheckPassed,
                page.Checks.Single(check => check.Key == "Staging").Summary);
        });
    }

    [Fact]
    public async Task AStepModeRoundThatFinishesTheLastBlueprintAsksToPack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        fixture.Confirm.Answer = false;

        ConversationViewModel viewModel = Create(fixture, fixture.Handoff(), out RecordingRunner runner);

        runner.During = () => BlueprintAsync(fixture, book, book.ChapterIds[9]);
        runner.Script.Add(Card());
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "把第一卷剩下的蓝图生成完";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.SectionPackageReady, Assert.Single(fixture.Confirm.Asked).Title);
        Assert.False(viewModel.IsRunning);
    }

    [Fact]
    public async Task APlanModeRoundThatFinishesTheLastBlueprintAsksTheSameWay()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        fixture.Confirm.Answer = false;

        ConversationViewModel viewModel = Create(fixture, fixture.Handoff(), out RecordingRunner runner);

        runner.During = () => BlueprintAsync(fixture, book, book.ChapterIds[9]);
        runner.Script.Add(new GenerationUpdate.Plan(
            [new AgentPlanLine(WorkDomains.BlueprintKey, "蓝图 1/1", AgentPlanLineState.Done)]));
        runner.Script.Add(Card());
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "把第一卷剩下的蓝图生成完";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.SectionPackageReady, Assert.Single(fixture.Confirm.Asked).Title);
    }

    [Fact]
    public async Task ARoundThatReturnsAnotherDomainCardAsksNothing()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ConversationViewModel viewModel = Create(fixture, fixture.Handoff(), out RecordingRunner runner);

        runner.During = () => BlueprintAsync(fixture, book, book.ChapterIds[9]);
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.ChapterKey,
            [new AgentEntryRef(WorkDomains.ChapterKey, book.ChapterIds[9], "第十章")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "补一章纲要";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task KeepingDesignLeavesTheNextRoundQuietEvenWhenItRevisesABlueprint()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        fixture.Confirm.Answer = false;

        ConversationViewModel viewModel = Create(fixture, fixture.Handoff(), out RecordingRunner runner);

        runner.During = () => BlueprintAsync(fixture, book, book.ChapterIds[9]);
        runner.Script.Add(Card());
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "把第一卷剩下的蓝图生成完";

        await viewModel.SendCommand.ExecuteAsync(null);

        runner.During = () => ReviseAsync(fixture, book);

        viewModel.Draft = "第一章的蓝图开头再紧一点";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(2, runner.Requests.Count);
        Assert.Single(fixture.Confirm.Asked);
        Assert.False(fixture.Packages.Packed(book.WorkId));
    }

    [Fact]
    public async Task AStoppedRoundNeverAsks()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        ConversationViewModel viewModel = Create(fixture, fixture.Handoff(), out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Messages.CollectionChanged += (_, changed) =>
        {
            if (changed.NewItems?.OfType<ChatBubble>().Any(bubble => bubble.Kind == ChatBubbleKind.Domain) == true)
            {
                viewModel.StopCommand.Execute(null);
            }
        };

        runner.During = () => BlueprintAsync(fixture, book, book.ChapterIds[9]);
        runner.Script.Add(Card());
        runner.Blocks = true;

        viewModel.Draft = "把第一卷剩下的蓝图生成完";

        await viewModel.SendCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.Empty(fixture.Confirm.Asked);
        Assert.False(viewModel.IsRunning);
        Assert.False(fixture.Packages.Packed(book.WorkId));
    }

    [Fact]
    public async Task TheConversationStaysBusyWhilePackingAndStopCancelsThePack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, chapters: 10, blueprints: 9);

        WatchingConfirm confirm = new();
        ConversationViewModel viewModel = Create(fixture, Handoff(fixture, confirm), out RecordingRunner runner);

        confirm.Watch = () => viewModel.IsRunning;

        string first = WorksPackageText.SummaryPackageProgress(WorkAllocation.Count(1), WorkAllocation.Count(10));

        viewModel.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(ConversationViewModel.Status) && viewModel.Status == first)
            {
                viewModel.StopCommand.Execute(null);
            }
        };

        runner.During = () => BlueprintAsync(fixture, book, book.ChapterIds[9]);
        runner.Script.Add(Card());
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "把第一卷剩下的蓝图生成完";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal([true], confirm.Seen);
        Assert.Equal(WorksPackageText.StatusPackageCancelled, viewModel.Status);
        Assert.False(fixture.Packages.Packed(book.WorkId));
        Assert.False(viewModel.IsRunning);
    }

    private static GenerationUpdate.Domain Card()
    {
        return new GenerationUpdate.Domain(
            WorkDomains.BlueprintKey,
            [new AgentEntryRef(WorkDomains.BlueprintKey, "Blueprint-0010", "第十章蓝图")]);
    }

    private static ConversationHandoffHost Host(List<string> reported)
    {
        return new ConversationHandoffHost(reported.Add, () => true);
    }

    private static ConversationHandoff Handoff(WorksFixture fixture, IConfirm confirm, PackagingPages? pages = null)
    {
        return new ConversationHandoff(
            fixture.Scope,
            fixture.Storage,
            fixture.Entries,
            fixture.Packager,
            fixture.Packages,
            pages ?? new PackagingPages(fixture.Documents, fixture.ViewModelPackaging()),
            confirm);
    }

    private static string Listed(IReadOnlyList<AgentIssue> issues)
    {
        return string.Join(
            Environment.NewLine,
            issues
                .Where(issue => issue.Severity == AgentIssueSeverity.Error)
                .Take(PackagingViewModel.ToldErrors)
                .Select(WorkLedgerRules.Message));
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        ConversationHandoff handoff,
        out RecordingRunner runner)
    {
        runner = new RecordingRunner();

        return new ConversationViewModel(
            fixture.Scope,
            fixture.Sessions,
            fixture.Library,
            fixture.Builder,
            fixture.Removals,
            fixture.Deletion,
            runner,
            new RecordingModelChoices(),
            new ConversationCards(fixture.Navigator),
            handoff,
            new RecordingInput(),
            new RecordingConfirm(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            new RecordingClipboard(),
            new RecordingDocumentPicker(),
            fixture.Gates,
            fixture.Prompts,
            new global::TY.Framework.Common.Helpers.Tokens.TokenCounter(),
            fixture.Planning,
            fixture.Clock,
            NullLogger<ConversationViewModel>.Instance);
    }

    private sealed record Book(string WorkId, string VolumeId, List<string> ChapterIds);

    private static async Task<Book> SeedAsync(
        WorksFixture fixture,
        int chapters,
        int blueprints,
        int? planned = null)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        Book book = new(work.Id, volume.Id, []);

        for (int number = 1; number <= chapters; number++)
        {
            book.ChapterIds.Add(await ChapterAsync(fixture, book, number));
        }

        for (int index = 0; index < blueprints; index++)
        {
            await BlueprintAsync(fixture, book, book.ChapterIds[index]);
        }

        int total = planned ?? chapters;

        if (total > 0)
        {
            await AllocateAsync(fixture, work.Id, total);
        }

        return book;
    }

    private static async Task<string> ChapterAsync(WorksFixture fixture, Book book, int number)
    {
        WorkIndexEntry? chapter = (await fixture.Structure.CreateChaptersAsync(book.WorkId, book.VolumeId, [number], Token)).GetValueOrDefault(number);

        if (chapter is null)
        {
            string id = WorkIdentity.Compose(WorkDomains.ChapterKey, number);
            fixture.Storage.Mutate(book.WorkId, WorkDomains.ChapterKey, rows =>
            {
                rows.Add(new WorkIndexEntry { Id = id, Number = number, ParentId = book.VolumeId });

                return true;
            });

            return id;
        }

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(number)
            },
            null,
            null,
            Token);

        return chapter.Id;
    }

    private static async Task<string> BlueprintAsync(WorksFixture fixture, Book book, string chapterId)
    {
        WorkIndexEntry? blueprint = fixture.Positions.Create(book.WorkId, WorkDomains.BlueprintKey,
            book.VolumeId, 1, chapters: [chapterId]).FirstOrDefault();

        if (blueprint is null)
        {
            string id = fixture.Storage.Mutate(book.WorkId, WorkDomains.BlueprintKey, (rows, numbering) =>
            {
                string next = numbering.Next(WorkDomains.BlueprintKey);
                rows.Add(new WorkIndexEntry { Id = next, ParentId = book.VolumeId, ChapterId = chapterId });

                return next;
            });
            return id;
        }

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.BlueprintKey,
            blueprint.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(chapterId)
            },
            null,
            null,
            Token);

        return blueprint.Id;
    }

    private static async Task ReviseAsync(WorksFixture fixture, Book book)
    {
        WorkIndexEntry first = fixture.Storage.Entries(book.WorkId, WorkDomains.BlueprintKey)[0];

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.BlueprintKey,
            first.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(book.ChapterIds[0]),
                ["Opening"] = WorkPlaceholders.Word("开门见山")
            },
            null,
            null,
            Token);
    }

    private static async Task AllocateAsync(WorksFixture fixture, string workId, int chapters)
    {
        WorkAllocationPlan plan = new(1, chapters, [new WorkVolumePlan(1, 1, chapters, [], []) { Spare = chapters }]);
        fixture.SetScale(workId, plan);

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(WorkInjectionPlan.Describe(plan)))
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
    }

    private sealed class ScriptedConfirm : IConfirm
    {
        private readonly Queue<bool> _answers;

        public ScriptedConfirm(IEnumerable<bool> answers)
        {
            _answers = new Queue<bool>(answers);
        }

        public List<ConfirmRequest> Asked { get; } = [];

        public bool Ask(ConfirmRequest request)
        {
            Asked.Add(request);

            return _answers.Count > 0 && _answers.Dequeue();
        }
    }

    private sealed class WatchingConfirm : IConfirm
    {
        public Func<bool> Watch { get; set; } = () => false;

        public List<bool> Seen { get; } = [];

        public bool Ask(ConfirmRequest request)
        {
            Seen.Add(Watch());

            return true;
        }
    }
}
