using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationCardsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePolishCardListsOnlyChaptersWhosePolishLandedWhileTheProseCardListsEveryWrittenChapter()
    {
        using WorksFixture fixture = new();

        (WorkItem work, string polished, string drafted) = await TwoWrittenChaptersAsync(fixture);

        fixture.Manuscript.Judged(work.Id, polished, WorkPolishState.Polished, 3052, []);

        ConversationCards cards = new(fixture.Navigator, fixture.Storage, fixture.Manuscript);

        Assert.Equal(
            [polished],
            cards.Entries(work.Id, WorkDomains.PolishKey).Select(entry => entry.EntryId));

        Assert.Equal(
            [polished, drafted],
            cards.Entries(work.Id, WorkDomains.ManuscriptKey).Select(entry => entry.EntryId));
    }

    [Fact]
    public async Task APolishSessionOpensWithoutACardUntilSomeChapterIsActuallyPolished()
    {
        using WorksFixture fixture = new();

        (WorkItem work, string rejected, string running) = await TwoWrittenChaptersAsync(fixture);

        fixture.Manuscript.Judged(work.Id, rejected, WorkPolishState.Rejected, 21, []);
        fixture.Manuscript.Polishing(work.Id, running, 2874);

        ConversationBubbles bubbles = new(
            new ConversationCards(fixture.Navigator, fixture.Storage, fixture.Manuscript),
            new FixedClock());

        Assert.Null(bubbles.OpenedFor(work.Id, WorkDomains.PolishKey));
        Assert.NotNull(bubbles.OpenedFor(work.Id, WorkDomains.ManuscriptKey));
    }

    private static async Task<(WorkItem Work, string First, string Second)> TwoWrittenChaptersAsync(
        WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, first.Id, "雪落在山门上。", Token));
        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, second.Id, "灯还亮着。", Token));

        return (work, first.Id, second.Id);
    }
}
