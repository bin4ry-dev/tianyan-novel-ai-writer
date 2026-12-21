using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksFrontierTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AChapterWithNoProseYetIsNotHeldBackByTheFrontier()
    {
        using WorksFixture fixture = new();

        (string workId, WorkIndexEntry chapter) = await StageAsync(fixture);

        Assert.DoesNotContain(
            "已经有正文",
            fixture.Gate.Hard(workId, chapter, null),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnceTheProseIsWrittenTheChapterIsFinalAndCannotBeGeneratedAgain()
    {
        using WorksFixture fixture = new();

        (string workId, WorkIndexEntry chapter) = await StageAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapter.Id, "这一章的正文", Token);

        Assert.True(fixture.Manuscript.Has(workId, chapter.Id));

        string held = fixture.Gate.Hard(workId, chapter, null);

        Assert.NotEqual(string.Empty, held);
        Assert.Contains("正文", held, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFrontierHoldsEvenWhenTheAuthorSaysCarryOn()
    {
        using WorksFixture fixture = new();

        (string workId, WorkIndexEntry chapter) = await StageAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapter.Id, "这一章的正文", Token);

        Assert.NotEqual(string.Empty, fixture.Gate.Ahead(workId, chapter, null, true));
    }

    private static async Task<(string WorkId, WorkIndexEntry Chapter)> StageAsync(WorksFixture fixture)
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

        return (work.Id, chapter);
    }
}
