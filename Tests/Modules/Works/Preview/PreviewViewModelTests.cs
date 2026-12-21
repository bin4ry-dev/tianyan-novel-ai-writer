using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Preview;

public class PreviewViewModelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutAPackageThePreviewSaysSoAndOffersNothingToPick()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.StatusPackageNever, viewModel.State);
        Assert.Empty(viewModel.Volumes);
        Assert.Empty(viewModel.Chapters);
        Assert.Empty(viewModel.Parts);
    }

    [Fact]
    public async Task PickingAChapterShowsTheSevenPartsTheProseAgentActuallyReceives()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.StatusPackageLatest, viewModel.State);
        Assert.Equal(book.VolumeId, Assert.Single(viewModel.Volumes).Id);
        Assert.Equal(book.ChapterId, Assert.Single(viewModel.Chapters).Id);

        Assert.Equal(
            [
                WorksPackageText.SectionPreviewSystem,
                WorksPackageText.SectionPreviewConstraints,
                WorksPackageText.SectionPreviewPlan,
                WorksPackageText.SectionPreviewSkeleton,
                WorksPackageText.SectionPreviewReferences,
                WorksPackageText.SectionPreviewBackground,
                WorksPackageText.SectionPreviewMemory,
                WorksPackageText.SectionPreviewTask
            ],
            viewModel.Parts.Select(part => part.Title));

        Assert.Equal(WorksPackageText.TierPreviewFull, viewModel.Tier);
        Assert.Equal(WorksPackageText.StatusPreviewReady, viewModel.Stand);
        Assert.NotEqual(string.Empty, viewModel.Chain);
    }

    [Fact]
    public async Task TheBackgroundPartCarriesTheWholeVolumeNotJustThisChaptersSlice()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry stranger = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            stranger.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["HairColor"] = WorkPlaceholders.Word("灰")
            },
            "无关的人",
            null,
            Token);

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        PreviewPart background = viewModel.Parts.Single(
            part => part.Title == WorksPackageText.SectionPreviewBackground);

        Assert.Contains("无关的人", background.Body, StringComparison.Ordinal);
        Assert.Contains("凡人不可飞行", background.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRawViewWrapsEachPartInTheTagTheModelSees()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        PreviewPart plain = viewModel.Parts.Single(
            part => part.Title == WorksPackageText.SectionPreviewTask);

        Assert.DoesNotContain("<task>", plain.Body, StringComparison.Ordinal);

        viewModel.IsRaw = true;

        PreviewPart raw = viewModel.Parts.Single(
            part => part.Title == WorksPackageText.SectionPreviewTask);

        Assert.StartsWith("<task>", raw.Body, StringComparison.Ordinal);
        Assert.EndsWith("</task>", raw.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadingFillsTheBoundListsFromTheInterfaceThread()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await UIThread.RunAsync(async () =>
        {
            IReadOnlyList<ICollectionView> bound = UIThread.Watch(
                viewModel.Volumes,
                viewModel.Chapters,
                viewModel.Parts);

            await viewModel.LoadCommand.ExecuteAsync(null);

            Assert.Equal(3, bound.Count);
        });

        Assert.Equal(book.VolumeId, Assert.Single(viewModel.Volumes).Id);
        Assert.Equal(book.ChapterId, Assert.Single(viewModel.Chapters).Id);
        Assert.NotEmpty(viewModel.Parts);
    }

    [Fact]
    public async Task ComingBackToAChapterAlreadyComposedNeverComposesItAgain()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            second.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(2),
                ["Characters"] = List([book.CharacterId])
            },
            "第二章",
            null,
            Token);

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Chapters.Count);

        viewModel.SelectedChapter = viewModel.Chapters[1];

        await viewModel.ComposeCommand.ExecuteAsync(second.Id);

        Assert.NotEmpty(viewModel.Parts);

        fixture.Store.Reads.Clear();

        viewModel.SelectedChapter = viewModel.Chapters[0];

        await viewModel.ComposeCommand.ExecuteAsync(book.ChapterId);

        Assert.Empty(fixture.Store.Reads);
    }

    [Fact]
    public async Task ADroppedPartIsMarkedSoAndStillShowsWhatWouldHaveBeenSent()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel full = Create(fixture);

        await full.LoadCommand.ExecuteAsync(null);

        PreviewPart carried = full.Parts.Single(
            part => part.Title == WorksPackageText.SectionPreviewBackground);

        Assert.False(carried.IsDropped);
        Assert.NotEqual(string.Empty, carried.Body);
        Assert.Equal(WorksPackageText.TierPreviewFull, full.Tier);

        fixture.Budgets.Domains = new AgentBudget(WorkBudgetPlan.SafetyTokens, 20, 0.8);

        PreviewViewModel tight = Create(fixture);

        await tight.LoadCommand.ExecuteAsync(null);

        PreviewPart dropped = tight.Parts.Single(
            part => part.Title == WorksPackageText.SectionPreviewBackground);

        Assert.True(dropped.IsDropped);
        Assert.Equal(carried.Body, dropped.Body);
        Assert.Equal(WorksPackageText.TierPreviewBlocked, tight.Tier);
    }

    [Fact]
    public async Task BookingAChapterInTheConversationRecomposesThePreviewThatIsOpen()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkIndexEntry second = await SecondAsync(fixture, book);

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        const string prose = "剑光过后，山门只剩雪。林昭在雪里站了很久，才想起该走了。";

        await UIThread.RunAsync(async () =>
        {
            PreviewViewModel viewModel = Create(fixture);

            await viewModel.LoadCommand.ExecuteAsync(null);

            viewModel.SelectedChapter = viewModel.Chapters.Single(choice => choice.Id == second.Id);

            await viewModel.ComposeCommand.ExecuteAsync(second.Id);

            Assert.DoesNotContain("剑光过后", Memory(viewModel), StringComparison.Ordinal);

            Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.ChapterId, prose));

            WorkLedgerEntry entry = new();

            entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word(book.CharacterId);
            entry.Fields[WorkLedger.KeyEventField] = WorkPlaceholders.Word("走到了下一处");

            await fixture.Dispatch.RunAsync(
                book.WorkId,
                book.ChapterId,
                new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
                {
                    [WorkLedger.CharacterStatesKey] = [entry]
                },
                prose,
                Token);

            fixture.Manuscript.Mark(book.WorkId, book.ChapterId, WorkLedgerStanding.Booked);

            await Task.Yield();

            if (viewModel.ComposeCommand.ExecutionTask is { } recomposed)
            {
                await recomposed;
            }

            Assert.Contains("剑光过后", Memory(viewModel), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task SwitchingToAModelWithAnotherWindowRecomposesAChapterAlreadyOnScreen()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.TierPreviewFull, viewModel.Tier);

        fixture.Budgets.Domains = new AgentBudget(WorkBudgetPlan.SafetyTokens, 20, 0.8);

        await viewModel.ComposeCommand.ExecuteAsync(book.ChapterId);

        Assert.Equal(WorksPackageText.TierPreviewBlocked, viewModel.Tier);
    }

    [Fact]
    public async Task BookingAChapterWhileThePreviewIsHiddenWaitsUntilItIsShownAgain()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkIndexEntry second = await SecondAsync(fixture, book);

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        const string prose = "剑光过后，山门只剩雪。林昭在雪里站了很久，才想起该走了。";

        await UIThread.RunAsync(async () =>
        {
            PreviewViewModel viewModel = Create(fixture);

            await viewModel.LoadCommand.ExecuteAsync(null);

            viewModel.SelectedChapter = viewModel.Chapters.Single(choice => choice.Id == second.Id);

            await viewModel.ComposeCommand.ExecuteAsync(second.Id);

            viewModel.HideCommand.Execute(null);

            Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.ChapterId, prose));

            WorkLedgerEntry entry = new();

            entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word(book.CharacterId);
            entry.Fields[WorkLedger.KeyEventField] = WorkPlaceholders.Word("走到了下一处");

            await fixture.Dispatch.RunAsync(
                book.WorkId,
                book.ChapterId,
                new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
                {
                    [WorkLedger.CharacterStatesKey] = [entry]
                },
                prose,
                Token);

            int embedded = fixture.Embeddings.Calls;

            fixture.Manuscript.Mark(book.WorkId, book.ChapterId, WorkLedgerStanding.Booked);

            await Task.Yield();

            Assert.False(viewModel.ComposeCommand.IsRunning);
            Assert.Equal(embedded, fixture.Embeddings.Calls);
            Assert.DoesNotContain("剑光过后", Memory(viewModel), StringComparison.Ordinal);

            await viewModel.LoadCommand.ExecuteAsync(null);

            Assert.Equal(second.Id, viewModel.SelectedChapter?.Id);
            Assert.Contains("剑光过后", Memory(viewModel), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task BrowsingManyChaptersKeepsOnlyTheLastFewComposed()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        for (int number = 2; number <= PreviewViewModel.KeptChapters + 2; number++)
        {
            await NumberedAsync(fixture, book, number);
        }

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        PreviewChoice[] chapters = [.. viewModel.Chapters];

        Assert.Equal(PreviewViewModel.KeptChapters + 2, chapters.Length);

        foreach (PreviewChoice chapter in chapters)
        {
            viewModel.SelectedChapter = chapter;

            await viewModel.ComposeCommand.ExecuteAsync(chapter.Id);
        }

        Assert.Equal(PreviewViewModel.KeptChapters, viewModel.Kept);

        fixture.Store.Reads.Clear();

        viewModel.SelectedChapter = chapters[^1];

        await viewModel.ComposeCommand.ExecuteAsync(chapters[^1].Id);

        Assert.Empty(fixture.Store.Reads);

        viewModel.SelectedChapter = chapters[0];

        await viewModel.ComposeCommand.ExecuteAsync(chapters[0].Id);

        Assert.NotEmpty(fixture.Store.Reads);
        Assert.NotEmpty(viewModel.Parts);
        Assert.Equal(PreviewViewModel.KeptChapters, viewModel.Kept);
    }

    [Fact]
    public async Task ComingBackToThePageKeepsTheChapterThatWasPicked()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkIndexEntry second = await SecondAsync(fixture, book);

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedChapter = viewModel.Chapters.Single(choice => choice.Id == second.Id);

        await viewModel.ComposeCommand.ExecuteAsync(second.Id);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Chapters.Count);
        Assert.Equal(second.Id, viewModel.SelectedChapter?.Id);
        Assert.NotEmpty(viewModel.Parts);

        WorkItem other = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(other.Id, other.Title);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Null(viewModel.SelectedChapter);
    }

    [Fact]
    public async Task AChapterThatCannotBeAssembledSaysSoInsteadOfHangingOnTheBusyLine()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Embeddings.Fail = true;

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.StatusPreviewFailed, viewModel.Stand);
        Assert.Empty(viewModel.Parts);
        Assert.NotEqual(WorksPackageText.StatusPreviewComposing, viewModel.Stand);
    }

    [Fact]
    public async Task HidingWhileTheChapterListLoadsDoesNotStartACompositionWhenTheReadCompletes()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        using ManualResetEventSlim release = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await UIThread.RunAsync(async () =>
        {
            PreviewViewModel viewModel = Create(fixture);

            await viewModel.LoadCommand.ExecuteAsync(null);

            int embedded = fixture.Embeddings.Calls;
            fixture.Store.AfterRead = _ =>
            {
                if (entered.TrySetResult())
                {
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "预览加载未获释放");
                }
            };

            Task? loading = null;

            try
            {
                loading = viewModel.LoadCommand.ExecuteAsync(null);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
                viewModel.HideCommand.Execute(null);
            }
            finally
            {
                release.Set();

                if (loading is not null)
                {
                    await loading;
                }

                fixture.Store.AfterRead = null;
            }

            Assert.Equal(embedded, fixture.Embeddings.Calls);
            Assert.False(fixture.Scope.Holds(book.WorkId));

            await viewModel.LoadCommand.ExecuteAsync(null);

            Assert.NotEmpty(viewModel.Parts);
        });
    }

    private static PreviewViewModel Create(WorksFixture fixture)
    {
        return fixture.ViewModelPreview();
    }

    private static string Memory(PreviewViewModel viewModel)
    {
        return viewModel.Parts
            .Single(part => part.Title == WorksPackageText.SectionPreviewMemory)
            .Body;
    }

    private static async Task<WorkIndexEntry> SecondAsync(WorksFixture fixture, Book book)
    {
        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            second.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(2),
                ["Characters"] = List([book.CharacterId])
            },
            "第二章",
            null,
            Token);

        return second;
    }

    private static async Task NumberedAsync(WorksFixture fixture, Book book, int number)
    {
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(number),
                ["Characters"] = List([book.CharacterId])
            },
            "第" + number + "章",
            null,
            Token);
    }

    private sealed record Book(string WorkId, string VolumeId, string ChapterId, string CharacterId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        WorkIndexEntry world = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.WorldKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["HairColor"] = WorkPlaceholders.Word("黑"),
                ["Identity"] = WorkPlaceholders.Word("散修")
            },
            "林昭",
            null,
            Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.WorldKey,
            world.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["HardRules"] = Rows(("Rule", "凡人不可飞行"), ("Reason", "灵气稀薄"))
            },
            "灵气体系",
            null,
            Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(1),
                ["Characters"] = List([character.Id])
            },
            "第一章",
            null,
            Token);

        await fixture.PackAsync(work.Id, Token);

        return new Book(work.Id, volume.Id, chapter.Id, character.Id);
    }

    private static JsonElement List(IReadOnlyList<string> values)
    {
        using JsonDocument document = JsonDocument.Parse(
            "[" + string.Join(",", values.Select(value => "\"" + value + "\"")) + "]");

        return document.RootElement.Clone();
    }

    private static JsonElement Rows(params (string Key, string Value)[] fields)
    {
        string body = string.Join(",", fields.Select(field => "\"" + field.Key + "\":\"" + field.Value + "\""));

        using JsonDocument document = JsonDocument.Parse("[{" + body + "}]");

        return document.RootElement.Clone();
    }
}
