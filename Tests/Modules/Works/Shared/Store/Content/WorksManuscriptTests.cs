using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksManuscriptTests
{
    private const string ChapterId = "Chapter-0007";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AChangedGeneratedManuscriptPublishesWordsAndClearsPolishInOneIndexCommit()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            entries.Single(row => row.Id == ChapterId).Title = "第七章";

            return true;
        });
        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "上一版正文", Token));
        Assert.True(fixture.Manuscript.Mark(work.Id, ChapterId, WorkLedgerStanding.Booked));
        Assert.True(fixture.Manuscript.Polishing(work.Id, ChapterId, 5));
        fixture.Store.Writes.Clear();
        int marked = 0;
        fixture.Manuscript.Marked += _ => marked++;

        Assert.True(await Generated(fixture, work.Id, "新正文更长一些"));

        Assert.Equal([fixture.Layout.ManuscriptProjectionFile(work.Id, ChapterId),
            fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey)], fixture.Store.Writes);
        Assert.Equal(1, marked);
        Assert.Equal("上一版正文", File.ReadAllText(fixture.Layout.ManuscriptFile(work.Id, ChapterId) + ".bak"));
        fixture.Storage.Forget();
        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey));
        Assert.Equal(WorkManuscript.Words("新正文更长一些"), row.Words);
        Assert.Equal(WorkLedgerStanding.Stale, row.Standing);
        Assert.Null(row.Polish);

        fixture.Store.Writes.Clear();
        Assert.True(fixture.Manuscript.Mark(work.Id, ChapterId, WorkLedgerStanding.Failed));
        Assert.Single(fixture.Store.Writes);
        Assert.Equal(WorkLedgerStanding.Failed, fixture.Manuscript.Standing(work.Id, ChapterId));
    }

    [Fact]
    public async Task UnchangedGeneratedProsePreservesItsPolishAndStandingKeepsItsOriginalCommitBoundary()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            Assert.Single(entries, row => row.Id == ChapterId);

            return true;
        });
        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "原来的正文", Token));
        Assert.True(fixture.Manuscript.Polishing(work.Id, ChapterId, 5));
        fixture.Store.Writes.Clear();

        Assert.True(await Generated(fixture, work.Id, "原来的正文"));
        Assert.Empty(fixture.Store.Writes);
        Assert.False(fixture.Manuscript.Mark(work.Id, ChapterId, WorkLedgerStanding.Pending));
        Assert.Single(fixture.Store.Writes);
        Assert.NotNull(fixture.Manuscript.Polish(work.Id, ChapterId));
    }

    [Fact]
    public async Task AFailedIndexCommitKeepsTheNewDurableProseAndDoesNotPublishSuccessfulBooking()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            Assert.Single(entries, row => row.Id == ChapterId);

            return true;
        });
        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "旧稿", Token));
        Assert.True(fixture.Manuscript.Polishing(work.Id, ChapterId, 2));
        fixture.Store.RejectWrite = path => path == fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey);
        int marked = 0;
        fixture.Manuscript.Marked += _ => marked++;

        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新的正文"));

        Assert.Equal("新的正文", fixture.Manuscript.Read(work.Id, ChapterId));
        Assert.Equal("旧稿", File.ReadAllText(fixture.Layout.ManuscriptFile(work.Id, ChapterId) + ".bak"));
        Assert.Equal(0, marked);
        Assert.NotNull(fixture.Manuscript.Polish(work.Id, ChapterId));
        Assert.Equal(WorkLedgerStanding.Pending, fixture.Manuscript.Standing(work.Id, ChapterId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryingTheSameDurableProseRepairsItsIndexWithoutReplacingTheBackup(bool reopen)
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        Assert.True(await Generated(fixture, work.Id, "旧稿"));
        fixture.Manuscript.Mark(work.Id, ChapterId, WorkLedgerStanding.Booked);
        fixture.Manuscript.Polishing(work.Id, ChapterId, 2);
        string index = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey);
        fixture.Store.RejectWrite = path => path == index;

        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新稿"));
        Assert.Equal("新稿", fixture.Manuscript.Read(work.Id, ChapterId));
        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(work.Id, ChapterId));
        Assert.NotNull(fixture.Manuscript.Polish(work.Id, ChapterId));

        fixture.Store.RejectWrite = null;
        WorkManuscript manuscript = fixture.Manuscript;

        if (reopen)
        {
            fixture.Storage.Forget();
            manuscript = new WorkManuscript(fixture.Storage, fixture.Clock, fixture.Positions, fixture.ManuscriptLog, fixture.Store);
        }

        Assert.True(await manuscript.TryWriteAsync(work.Id, ChapterId, "新稿", Token));
        Assert.Equal(WorkLedgerStanding.Stale, manuscript.Standing(work.Id, ChapterId));
        Assert.Null(manuscript.Polish(work.Id, ChapterId));
        Assert.Equal("旧稿", File.ReadAllText(fixture.Layout.ManuscriptFile(work.Id, ChapterId) + ".bak"));
        fixture.Storage.Forget();
        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey));
        Assert.Equal(2, row.Words);
        Assert.Equal(WorkLedgerStanding.Stale, row.Standing);
        Assert.Null(row.Polish);
        fixture.Store.Writes.Clear();
        Assert.True(await manuscript.TryWriteAsync(work.Id, ChapterId, "新稿", Token));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task ARepeatedIndexFailureNeverTurnsTheSameProseRetryIntoSuccess()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        Assert.True(await Generated(fixture, work.Id, "旧稿"));
        string index = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey);
        fixture.Store.RejectWrite = path => path == index;
        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新的正文"));
        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新的正文"));
        fixture.Store.RejectWrite = null;
        Assert.True(await Generated(fixture, work.Id, "新的正文"));
        Assert.Equal(4, Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey)).Words);
        Assert.Equal("旧稿", File.ReadAllText(fixture.Layout.ManuscriptFile(work.Id, ChapterId) + ".bak"));
    }

    [Fact]
    public async Task AFailedRepairRecordCannotReplaceThePreviousManuscript()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        Assert.True(await Generated(fixture, work.Id, "旧稿"));
        fixture.Store.RejectWrite = path => path == fixture.Layout.ManuscriptProjectionFile(work.Id, ChapterId);
        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新的正文"));
        Assert.Equal("旧稿", fixture.Manuscript.Read(work.Id, ChapterId));
        fixture.Store.RejectWrite = null;
    }

    [Fact]
    public async Task APreparedProjectionWithoutAChangedManuscriptDoesNotResetExistingState()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        Assert.True(await Generated(fixture, work.Id, "旧稿"));
        fixture.Manuscript.Mark(work.Id, ChapterId, WorkLedgerStanding.Booked);
        fixture.Manuscript.Polishing(work.Id, ChapterId, 2);
        string pending = fixture.Layout.ManuscriptProjectionFile(work.Id, ChapterId);
        fixture.Store.AfterWrite = path =>
        {
            if (path == pending)
            {
                throw new IOException("测试记录落盘后中断");
            }
        };
        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新稿"));
        fixture.Store.AfterWrite = null;
        Assert.Equal("旧稿", fixture.Manuscript.Read(work.Id, ChapterId));
        Assert.True(await Generated(fixture, work.Id, "旧稿"));
        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(work.Id, ChapterId));
        Assert.NotNull(fixture.Manuscript.Polish(work.Id, ChapterId));
        Assert.False(File.Exists(pending));
    }

    [Fact]
    public async Task RemovingAChapterRemovesItsUnfinishedProjection()
    {
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        Assert.True(await Generated(fixture, work.Id, "旧稿"));
        fixture.Store.RejectWrite = path => path == fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey);
        await Assert.ThrowsAsync<IOException>(() => Generated(fixture, work.Id, "新的正文"));
        fixture.Store.RejectWrite = null;
        string pending = fixture.Layout.ManuscriptProjectionFile(work.Id, ChapterId);
        Assert.True(File.Exists(pending));
        fixture.Manuscript.Remove(work.Id, ChapterId);
        Assert.False(File.Exists(pending));
        Assert.False(File.Exists(pending + ".bak"));
    }

    [Fact(Explicit = true)]
    public async Task ReportGeneratedManuscriptIndexCommits()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("正文保存边界");
        using WorksFixture fixture = new();
        WorkItem work = await SeedAsync(fixture);
        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            for (int index = 1; index <= 1000; index++)
            {
                entries.Add(new WorkIndexEntry
                {
                    Id = $"Chapter-{index:D4}",
                    Title = $"章节{index}",
                    Number = index,
                    Standing = WorkLedgerStanding.Booked,
                    Words = 3000
                });
            }

            return true;
        });

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            Assert.True(fixture.Manuscript.TryWrite(work.Id, ChapterId, new string('旧', 3000)));
            Assert.True(fixture.Manuscript.Mark(work.Id, ChapterId, WorkLedgerStanding.Booked));
            Assert.True(fixture.Manuscript.Polishing(work.Id, ChapterId, 3000));
            fixture.Store.Writes.Clear();

            Assert.True(await report.MeasureAsync("C10 1000章索引正文保存", () => Generated(fixture, work.Id, new string('新', 3200))));

            report.Count("C10 索引写入", fixture.Store.Writes.Count);
            report.Output("正文", fixture.Manuscript.Read(work.Id, ChapterId));
            report.Output("备份", File.ReadAllText(fixture.Layout.ManuscriptFile(work.Id, ChapterId) + ".bak"));
            WorkIndexEntry row = fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Single(row => row.Id == ChapterId);
            report.Output("状态", $"{row.Words}|{row.Standing}|{row.Polish is null}");
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static async Task<WorkItem> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [7], Token);

        return work;
    }

    private static async Task<bool> Generated(WorksFixture fixture, string workId, string body)
    {
        return await fixture.Manuscript.TryWriteAsync(workId, ChapterId, body, Token, unpolish: true);
    }

    [Fact]
    public async Task WhatIsWrittenComesBackWordForWord()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        Assert.True(await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "剑光过后，山门只剩雪。", Token));
        Assert.Equal("剑光过后，山门只剩雪。", await fixture.Manuscript.ReadAsync(work.Id, ChapterId, Token));
    }

    [Fact]
    public async Task ThePolishMarkSurvivesAReloadAndOnlyTheChapterIndexCarriesIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            entries.Single(row => row.Id == ChapterId).Title = "第七章";

            return true;
        });

        fixture.Storage.Mutate(work.Id, WorkDomains.CharacterKey, entries =>
        {
            entries.Add(new WorkIndexEntry { Id = "Character-0001", Title = "林昭" });

            return true;
        });

        Assert.True(fixture.Manuscript.Polishing(work.Id, ChapterId, 3000));
        Assert.True(fixture.Manuscript.Judged(
            work.Id,
            ChapterId,
            WorkPolishState.Rejected,
            1200,
            [new WorkPolishIssue { RuleKey = WorkLedgerRules.PolishShrunk, Arguments = ["1200", "3000"] }]));

        fixture.Storage.Forget();

        WorkPolishMark mark = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(work.Id, ChapterId));

        Assert.Equal(WorkPolishState.Rejected, mark.State);
        Assert.Equal(fixture.Clock.GetUtcNow(), mark.At);
        Assert.Equal(3000, mark.Before);
        Assert.Equal(1200, mark.After);

        WorkPolishIssue shrunk = Assert.Single(mark.Issues);

        Assert.Equal(WorkLedgerRules.PolishShrunk, shrunk.RuleKey);
        Assert.Equal(["1200", "3000"], shrunk.Arguments);

        Assert.Contains(
            "\"Polish\"",
            File.ReadAllText(fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey)),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"Polish\"",
            File.ReadAllText(fixture.Layout.DomainIndexFile(work.Id, WorkDomains.CharacterKey)),
            StringComparison.Ordinal);

        Assert.True(fixture.Manuscript.Unpolish(work.Id, ChapterId));
        Assert.False(fixture.Manuscript.Unpolish(work.Id, ChapterId));

        fixture.Storage.Forget();

        Assert.Null(fixture.Manuscript.Polish(work.Id, ChapterId));
    }

    [Fact]
    public async Task EditingTheIndexElsewhereNeverSharesThePolishMarkWithTheCachedCopy()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            entries.Single(row => row.Id == ChapterId).Title = "第七章";

            return true;
        });

        fixture.Manuscript.Judged(
            work.Id,
            ChapterId,
            WorkPolishState.Rejected,
            1200,
            [new WorkPolishIssue { RuleKey = WorkLedgerRules.PolishShrunk, Arguments = ["1200", "3000"] }]);

        WorkPolishMark before = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(work.Id, ChapterId));

        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, entries =>
        {
            WorkPolishMark copied = entries.Single(entry => entry.Id == ChapterId).Polish!;

            copied.State = WorkPolishState.Polished;
            copied.Issues[0].Arguments.Add("改过");

            return false;
        });

        Assert.Equal(WorkPolishState.Rejected, before.State);
        Assert.Equal(["1200", "3000"], before.Issues[0].Arguments);
    }

    [Fact]
    public async Task TheManuscriptLandsUnderTheContentSide()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "正文", Token);

        string path = fixture.Layout.ManuscriptFile(work.Id, ChapterId);

        Assert.True(File.Exists(path));
        Assert.Equal(
            Path.Combine(
                fixture.Layout.WorkDirectory(work.Id),
                WorkLayout.ContentFolderName,
                WorkLayout.ManuscriptFolderName),
            Path.GetDirectoryName(path));
    }

    [Fact]
    public async Task SavingAgainKeepsTheVersionBeforeItAndLeavesNoHalfFile()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第一版", Token);
        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第二版", Token);

        string path = fixture.Layout.ManuscriptFile(work.Id, ChapterId);

        Assert.Equal("第二版", await fixture.Manuscript.ReadAsync(work.Id, ChapterId, Token));
        Assert.Equal("第一版", File.ReadAllText(path + WorkManuscript.BackupSuffix));
        Assert.False(File.Exists(path + WorkManuscript.TempSuffix));
    }

    [Fact]
    public async Task ALostMainFileFallsBackToTheVersionBeforeItInsteadOfComingBackEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第一版", Token);
        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第二版", Token);

        File.Delete(fixture.Layout.ManuscriptFile(work.Id, ChapterId));

        Assert.Equal("第一版", await fixture.Manuscript.ReadAsync(work.Id, ChapterId, Token));
    }

    [Fact]
    public async Task AskingWhetherAChapterHasProseAgreesWithReadingItButLoadsNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        Assert.False(fixture.Manuscript.Has(work.Id, ChapterId));

        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第一版", Token);

        Assert.True(fixture.Manuscript.Has(work.Id, ChapterId));

        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第二版", Token);

        File.Delete(fixture.Layout.ManuscriptFile(work.Id, ChapterId));

        Assert.True(fixture.Manuscript.Has(work.Id, ChapterId));

        File.Delete(fixture.Layout.ManuscriptFile(work.Id, ChapterId) + WorkManuscript.BackupSuffix);

        Assert.False(fixture.Manuscript.Has(work.Id, ChapterId));

        await File.WriteAllTextAsync(fixture.Layout.ManuscriptFile(work.Id, ChapterId), string.Empty, Token);

        Assert.False(fixture.Manuscript.Has(work.Id, ChapterId));
        Assert.Equal(string.Empty, fixture.Manuscript.Read(work.Id, ChapterId));
    }

    [Fact]
    public async Task AChapterThatWasNeverWrittenReadsAsNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        Assert.Equal(string.Empty, await fixture.Manuscript.ReadAsync(work.Id, ChapterId, Token));
    }

    [Fact]
    public async Task OnlyChapterIdsAreAcceptedBecauseTheManuscriptHangsOnChapters()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        Assert.False(await fixture.Manuscript.TryWriteAsync(work.Id, "Volume-0001", "正文", Token));
    }

    [Fact]
    public async Task ALockedTargetIsReportedInsteadOfThrowing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第一版", Token);

        string path = fixture.Layout.ManuscriptFile(work.Id, ChapterId);

        using (FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(await fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第二版", Token));
        }

        Assert.Equal("第一版", File.ReadAllText(path));
        Assert.False(File.Exists(path + WorkManuscript.TempSuffix));
    }

    [Fact]
    public void TheDiskWorkNeverRunsOnTheCallingThread()
    {
        using WorksFixture fixture = new();

        WorkItem work = Blocking.Result(SeedAsync(fixture));

        Blocking.Result(fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第一版", token: Token));

        string path = fixture.Layout.ManuscriptFile(work.Id, ChapterId);

        using FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.True(Blocking.Wait(
            fixture.Manuscript.TryWriteAsync(work.Id, ChapterId, "第二版", token: Token),
            TimeSpan.FromSeconds(5)));
        Assert.NotEmpty(fixture.ManuscriptLog.Threads);
        Assert.All(
            fixture.ManuscriptLog.Threads,
            thread => Assert.NotEqual(Environment.CurrentManagedThreadId, thread));
    }
}
