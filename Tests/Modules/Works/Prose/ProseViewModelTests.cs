using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Text;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Prose;

public class ProseViewModelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void CountingIgnoresWhitespaceAndTakesASurrogatePairAsOne()
    {
        Assert.Equal(0, WorkManuscript.Words(string.Empty));
        Assert.Equal(0, WorkManuscript.Words(" \r\n\t "));
        Assert.Equal(4, WorkManuscript.Words("血色 黎明\r\n"));
        Assert.Equal(3, WorkManuscript.Words("abc"));
        Assert.Equal(1, WorkManuscript.Words("\U0001F600"));
    }

    [Fact]
    public async Task OpeningAChapterBringsBackWhatWasWrittenAndCountsIt()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "第一句。第二句。", Token);

        ProseViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);

        Assert.Equal("第一句。第二句。", viewModel.Body);
        Assert.Equal(8, viewModel.Words);
        Assert.False(viewModel.IsDirty);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task TypingTurnsOnSaveAndTheIdleFlushOnlyFiresAfterThePause()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        ProseViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);

        viewModel.Body = "刚写下的一句";

        Assert.True(viewModel.IsDirty);
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);

        Assert.False(await viewModel.FlushAsync(false, Token));
        Assert.Equal(string.Empty, await fixture.Manuscript.ReadAsync(workId, chapterId, Token));

        fixture.Clock.Advance(TimeSpan.FromSeconds(ProseViewModel.IdleSeconds));

        Assert.True(await viewModel.FlushAsync(false, Token));
        Assert.False(viewModel.IsDirty);
        Assert.Equal(FormText.StatusSaved, viewModel.Status);
        Assert.Equal("刚写下的一句", await fixture.Manuscript.ReadAsync(workId, chapterId, Token));
    }

    [Fact]
    public async Task ARetiringWorkRejectsTheProseSaveWithoutSettlingTheDraft()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);
        ProseViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);

        viewModel.Body = "退役期间不能写入";
        fixture.Scope.Retire(workId);

        Assert.False(await viewModel.FlushAsync(true, Token));
        Assert.True(viewModel.IsDirty);
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
        Assert.Equal(string.Empty, await fixture.Manuscript.ReadAsync(workId, chapterId, Token));
    }

    [Fact]
    public async Task SavingByHandNeverWaitsForThePause()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        ProseViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);

        viewModel.Body = "立刻存下来";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsDirty);
        Assert.Equal("立刻存下来", await fixture.Manuscript.ReadAsync(workId, chapterId, Token));
        Assert.False(await viewModel.FlushAsync(true, Token));
    }

    [Fact]
    public async Task AFailedIndexSaveKeepsTheEditorDirtyUntilTheSameTextRetryRepairsIt()
    {
        using WorksFixture fixture = new();
        (string workId, string chapterId) = await SeedAsync(fixture);
        Assert.True(fixture.Manuscript.TryWrite(workId, chapterId, "旧稿"));
        fixture.Manuscript.Mark(workId, chapterId, WorkLedgerStanding.Booked);
        ProseViewModel viewModel = Create(fixture);
        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);
        viewModel.Body = "新的正文";
        fixture.Store.RejectWrite = path => path == fixture.Layout.DomainIndexFile(workId, WorkDomains.ChapterKey);
        await Assert.ThrowsAsync<System.IO.IOException>(() => viewModel.FlushAsync(true, Token));
        Assert.True(viewModel.IsDirty);
        fixture.Store.RejectWrite = null;
        Assert.True(await viewModel.FlushAsync(true, Token));
        Assert.False(viewModel.IsDirty);
        Assert.Equal(4, Row(fixture, workId, chapterId).Words);
        Assert.Equal(WorkLedgerStanding.Stale, Row(fixture, workId, chapterId).Standing);
        Assert.Equal(WorksText.StatusProseStale, viewModel.Status);
    }

    [Fact]
    public async Task WritingTheChapterRefreshesTheWordCountOnItsIndexRow()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        Assert.Equal(0, Row(fixture, workId, chapterId).Words);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二三四五", Token);

        Assert.Equal(5, Row(fixture, workId, chapterId).Words);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二", Token);

        Assert.Equal(2, Row(fixture, workId, chapterId).Words);
    }

    [Fact]
    public async Task TheChapterNodeCarriesTheCountAndTheOtherDomainsDoNot()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二三", Token);

        WorkEntryNode chapter = new(workId, WorkDomains.ChapterKey, Row(fixture, workId, chapterId));

        Assert.Equal(WorksText.SummaryWords(3), chapter.Detail);

        WorkEntryNode volume = new(
            workId,
            WorkDomains.VolumeKey,
            fixture.Storage.Entries(workId, WorkDomains.VolumeKey).Single());

        Assert.Equal(string.Empty, volume.Detail);
    }

    [Fact]
    public async Task AChapterThatIsGoneSaysSoInsteadOfWriting()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture);

        ProseViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, "Chapter-9999", "不存在的章", Token);

        viewModel.Body = "写不进去";

        Assert.False(await viewModel.FlushAsync(true, Token));
        Assert.Equal(WorksText.StatusProseNoChapter, viewModel.Status);
        Assert.True(viewModel.IsDirty);
    }

    [Fact]
    public async Task TheProseTabIsItsOwnAndTheChapterSheetKeepsADifferentOne()
    {
        Assert.NotEqual(
            ProsePages.TabId("Work-0001", "Chapter-0001"),
            SheetPages.TabId("Work-0001", WorkDomains.ChapterKey, "Chapter-0001"));

        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (string workId, string chapterId) = await SeedAsync(fixture);

            DocumentTab prose = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;
            DocumentTab sheet = (await fixture.Sheets.OpenAsync(
                workId,
                WorkDomains.ChapterKey,
                chapterId,
                "第1章",
                Token))!;

            Assert.NotSame(prose, sheet);
            Assert.Equal(2, fixture.Documents.Tabs.Count);

            Assert.Same(prose, await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token));
            Assert.Equal(2, fixture.Documents.Tabs.Count);
        });
    }

    [Fact]
    public async Task ClosingTheProseTabWritesWhatWasTypedIntoItInsteadOfDroppingIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (string workId, string chapterId) = await SeedAsync(fixture);

            DocumentTab tab = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;

            ProseViewModel viewModel = (ProseViewModel)((ProsePage)tab.Content).DataContext;

            viewModel.Body = "灯一盏一盏灭了。";

            Assert.True(viewModel.IsDirty);

            fixture.Documents.Close(tab);

            Assert.False(viewModel.IsDirty);
            Assert.Equal("灯一盏一盏灭了。", fixture.Manuscript.Read(workId, chapterId));
        });
    }

    [Fact]
    public async Task TheWindowGoingAwayWritesTheOpenChapterWithoutClosingIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (string workId, string chapterId) = await SeedAsync(fixture);

            DocumentTab tab = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;

            ProseViewModel viewModel = (ProseViewModel)((ProsePage)tab.Content).DataContext;

            viewModel.Body = "还没到三秒就关了窗。";

            fixture.Documents.Flush();

            Assert.Contains(tab, fixture.Documents.Tabs);
            Assert.False(viewModel.IsDirty);
            Assert.Equal("还没到三秒就关了窗。", fixture.Manuscript.Read(workId, chapterId));
        });
    }

    [Fact]
    public async Task TheWordCountIsMergedIntoAWindowInsteadOfRecountedOnEveryKey()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        ProseViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);

        int notified = 0;

        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ProseViewModel.Counted))
            {
                notified++;
            }
        };

        for (int index = 1; index <= 200; index++)
        {
            viewModel.Body = new string('字', index);
        }

        Assert.Equal(0, notified);
        Assert.Equal(0, viewModel.Words);

        fixture.Clock.Advance(TimeSpan.FromMilliseconds(ProseViewModel.CountWindowMilliseconds));

        viewModel.Body += "字";

        Assert.Equal(201, viewModel.Words);
        Assert.Equal(1, notified);

        viewModel.Body += "再两字";

        Assert.Equal(201, viewModel.Words);

        await viewModel.IdleCommand.ExecuteAsync(null);

        Assert.Equal(204, viewModel.Words);
        Assert.Equal(WorksText.SummaryWords(204), viewModel.Counted);
    }

    [Fact]
    public async Task ASaveOnlyAsksTheTreeToRegrowWhenTheChapterEntersOrLeavesTheManuscriptTree()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        System.Collections.Generic.List<string> reshaped = [];

        ProseViewModel viewModel = new(
            fixture.Manuscript,
            fixture.Storage,
            fixture.Scope,
            fixture.Clock,
            new RecordingLogger<ProseViewModel>())
        {
            Reshaped = reshaped.Add
        };

        await viewModel.OpenAsync(workId, chapterId, "第1章", Token);

        viewModel.Body = "灯一盏一盏灭了。";

        Assert.True(await viewModel.FlushAsync(true, Token));
        Assert.Equal([workId], reshaped);

        viewModel.Body = "灯一盏一盏灭了，只剩走廊尽头那一盏。";

        Assert.True(await viewModel.FlushAsync(true, Token));
        Assert.Equal([workId], reshaped);

        viewModel.Body = "  ";

        Assert.True(viewModel.Flush());
        Assert.Equal([workId, workId], reshaped);
    }

    [Fact]
    public async Task TheProseTabTellsTheWholeWorkWhenAChapterFirstGetsProse()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (string workId, string chapterId) = await SeedAsync(fixture);

            System.Collections.Generic.List<string> touched = [];

            using IDisposable subscription = fixture.Scope.OnTouched(touched.Add);

            DocumentTab tab = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;
            ProseViewModel viewModel = (ProseViewModel)((ProsePage)tab.Content).DataContext;

            viewModel.Body = "剑光过后，山门只剩雪。";

            Assert.True(await viewModel.FlushAsync(true, Token));
            Assert.Equal([workId], touched);
        });
    }

    private static ProseViewModel Create(WorksFixture fixture)
    {
        return new ProseViewModel(fixture.Manuscript, fixture.Storage, fixture.Scope, fixture.Clock, new RecordingLogger<ProseViewModel>());
    }

    private static WorkIndexEntry Row(WorksFixture fixture, string workId, string chapterId)
    {
        return fixture.Storage.Entries(workId, WorkDomains.ChapterKey).Single(entry => entry.Id == chapterId);
    }

    private static async Task<(string WorkId, string ChapterId)> SeedAsync(WorksFixture fixture)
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

        return (work.Id, chapter.Id);
    }
}
