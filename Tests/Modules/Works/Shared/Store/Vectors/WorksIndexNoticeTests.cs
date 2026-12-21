using System;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksIndexNoticeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwitchingTheModelSaysHowManyChaptersNeedBuildingAgain()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        RecordingNotifier notifier = new();

        using WorkIndexNotice notice = new(fixture.Embeddings, fixture.Vectors, fixture.Scope, notifier);

        fixture.Embeddings.Reroute(WorkEmbeddingStamp.Measured("在线模型"));

        NotificationEntry told = Assert.Single(notifier.Shown);

        Assert.Equal(NotificationLevel.Warning, told.Level);
        Assert.Equal(WorksLedgerText.StatusIndexStaleTitle, told.Title);
        Assert.Contains(WorkAllocation.Count(2), told.Message, StringComparison.Ordinal);
        Assert.Equal(1, notice.Told);
    }

    [Fact]
    public async Task WithNothingLeftToBuildTheSwitchPassesWithoutAWord()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkEmbeddingStamp online = WorkEmbeddingStamp.Measured("在线模型");

        fixture.Embeddings.Reroute(online);

        Assert.Equal(2, await fixture.Vectors.RefillAsync(book.WorkId, null, Token));

        RecordingNotifier notifier = new();

        using WorkIndexNotice notice = new(fixture.Embeddings, fixture.Vectors, fixture.Scope, notifier);

        fixture.Embeddings.Reroute(online with { Dimension = 256 });

        Assert.Empty(notifier.Shown);
        Assert.Equal(0, notice.Told);
    }

    [Fact]
    public async Task WithNoWorkOpenNothingIsSaidBecauseThereIsNothingToPointAt()
    {
        using WorksFixture fixture = new();

        await SeedAsync(fixture);

        fixture.Scope.Clear();

        RecordingNotifier notifier = new();

        using WorkIndexNotice notice = new(fixture.Embeddings, fixture.Vectors, fixture.Scope, notifier);

        fixture.Embeddings.Reroute(WorkEmbeddingStamp.Measured("在线模型"));

        Assert.Empty(notifier.Shown);
    }

    [Fact]
    public async Task AModelThatIsGoneAltogetherStaysQuietBecauseTheRouteIsOffNotStale()
    {
        using WorksFixture fixture = new();

        await SeedAsync(fixture);

        RecordingNotifier notifier = new();

        using WorkIndexNotice notice = new(fixture.Embeddings, fixture.Vectors, fixture.Scope, notifier);

        fixture.Embeddings.Reroute(WorkEmbeddingStamp.None);

        Assert.Empty(notifier.Shown);
    }

    [Fact]
    public async Task OnceDisposedItStopsListeningInsteadOfTalkingOverTheNextPage()
    {
        using WorksFixture fixture = new();

        await SeedAsync(fixture);

        RecordingNotifier notifier = new();

        WorkIndexNotice notice = new(fixture.Embeddings, fixture.Vectors, fixture.Scope, notifier);

        notice.Dispose();

        fixture.Embeddings.Reroute(WorkEmbeddingStamp.Measured("在线模型"));

        Assert.Empty(notifier.Shown);
        Assert.Null(Record.Exception(notice.Dispose));
    }

    private sealed record Book(string WorkId, string VolumeId, string FirstId, string SecondId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        Assert.True(fixture.Manuscript.TryWrite(work.Id, first.Id, "山门前的雪停了，他抬头看石阶。"));
        Assert.True(fixture.Manuscript.TryWrite(work.Id, second.Id, "客栈的灯芯爆了一下，茶凉透了。"));

        fixture.Scope.Activate(work.Id, work.Title);

        return new Book(work.Id, volume.Id, first.Id, second.Id);
    }
}
