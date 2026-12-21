using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksAuditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSweepCatchesTheStatusThatWalkedBackwardsBetweenTwoChapters()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.FirstId, "Revealed");
        Declare(fixture, book, book.SecondId, "Hidden");

        WorkAuditReport report = await fixture.Audit.RunAsync(book.WorkId, null, Token);

        Assert.Equal(2, report.Chapters);

        WorkAuditFinding finding = Assert.Single(report.Findings);

        Assert.Equal(WorkLedgerRules.SecretStatusBackward, finding.Issue.RuleKey);
        Assert.Equal(book.SecondId, finding.Chapter);
        Assert.Equal(AgentIssueState.Open, finding.Issue.State);
        Assert.Equal(1, report.Errors);
    }

    [Fact]
    public async Task ThePassOfAChapterIsMeasuredAgainstWhatCameBeforeItAndNotAgainstItself()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.FirstId, "Hidden");
        Declare(fixture, book, book.SecondId, "Revealed");

        Assert.Empty((await fixture.Audit.RunAsync(book.WorkId, null, Token)).Findings);
    }

    [Fact]
    public async Task TheSweepJudgesWordCountAgainstTheGenreTargetInsteadOfAgainstTheProseItself()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.DoesNotContain(
            (await fixture.Audit.RunAsync(book.WorkId, null, Token)).Findings,
            finding => finding.Issue.RuleKey == WorkLedgerRules.WordCountOff);

        fixture.Prompts.Words = 3000;

        Assert.Equal(
            2,
            (await fixture.Audit.RunAsync(book.WorkId, null, Token))
                .Findings
                .Count(finding => finding.Issue.RuleKey == WorkLedgerRules.WordCountOff));
    }

    [Fact]
    public async Task ABlankChapterOnDiskIsReportedAsEmptyRatherThanAsAWordCountMiss()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.FirstId, "  \n\t\n  "));

        foreach (int target in new[] { 0, 3000 })
        {
            fixture.Prompts.Words = target;

            IReadOnlyList<WorkAuditFinding> findings =
                (await fixture.Audit.RunAsync(book.WorkId, null, Token)).Findings;

            Assert.Contains(
                findings,
                finding => finding.Chapter == book.FirstId
                    && finding.Issue.RuleKey == WorkLedgerRules.ProseEmpty);

            Assert.DoesNotContain(
                findings,
                finding => finding.Chapter == book.FirstId
                    && finding.Issue.RuleKey == WorkLedgerRules.WordCountOff);
        }
    }

    [Fact]
    public async Task EverySweepIsKeptBesideTheLastOneInsteadOfOverwritingIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.FirstId, "Hidden");

        WorkAuditReport first = await fixture.Audit.RunAsync(book.WorkId, null, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        WorkAuditReport second = await fixture.Audit.RunAsync(book.WorkId, null, Token);

        Assert.NotEqual(first.Stamp, second.Stamp);
        Assert.Equal([first.Stamp, second.Stamp], fixture.Audits.Stamps(book.WorkId));
        Assert.Equal(second.Stamp, fixture.Audits.Latest(book.WorkId)?.Stamp);
        Assert.NotNull(fixture.Audits.Read(book.WorkId, first.Stamp));
    }

    [Fact]
    public async Task AFindingLeftAloneStaysThatWayAcrossTheNextSweepAndTheNextDeclare()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.FirstId, "Revealed");
        Declare(fixture, book, book.SecondId, "Hidden");

        WorkAuditReport found = await fixture.Audit.RunAsync(book.WorkId, null, Token);

        Assert.True(fixture.Issues.Ignore(
            book.WorkId,
            book.VolumeId,
            book.SecondId,
            Assert.Single(found.Findings).Issue.RuleKey,
            true));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        WorkAuditReport again = await fixture.Audit.RunAsync(book.WorkId, null, Token);

        Assert.Equal(AgentIssueState.Ignored, Assert.Single(again.Findings).Issue.State);
        Assert.Equal(0, again.Errors);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.SecondId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal),
            string.Empty,
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭")],
            Token);

        IReadOnlyList<WorkIssueRow> kept = fixture.Issues.Rows(book.WorkId, book.VolumeId);

        Assert.Contains(kept, row => row.RuleKey == WorkLedgerRules.SecretStatusBackward
            && row.State == nameof(AgentIssueState.Ignored));
        Assert.Contains(kept, row => row.RuleKey == WorkLedgerRules.ChangesPatched);
    }

    [Fact]
    public async Task ABookWithoutAnyProseOnDiskIsNotSweptAndLeavesNoRecord()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, prose: false);

        WorkAuditReport report = await fixture.Audit.RunAsync(book.WorkId, null, Token);

        Assert.Equal(0, report.Chapters);
        Assert.Empty(report.Findings);
        Assert.Empty(fixture.Audits.Stamps(book.WorkId));
    }

    [Fact]
    public async Task TheSweepReportsItsProgressAndStopsWhenItIsCancelled()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        List<WorkAuditProgress> beats = [];

        await fixture.Audit.RunAsync(book.WorkId, new Beats(beats.Add), Token);

        Assert.Equal(new WorkAuditProgress(0, 2), beats[0]);
        Assert.Equal(new WorkAuditProgress(2, 2), beats[^1]);

        using CancellationTokenSource stopped = new();

        await stopped.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Audit.RunAsync(book.WorkId, null, stopped.Token));
    }

    private static void Declare(WorksFixture fixture, Book book, string chapterId, string status)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };

        entry.Fields["Secret"] = WorkPlaceholders.Word(book.SecretId);
        entry.Fields["Status"] = WorkPlaceholders.Word(status);

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.SecretsKey] = [entry]
            });
    }

    private sealed record Book(
        string WorkId,
        string VolumeId,
        string FirstId,
        string SecondId,
        string SecretId);

    private static async Task<Book> SeedAsync(WorksFixture fixture, bool prose = true)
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

        if (prose)
        {
            Assert.True(fixture.Manuscript.TryWrite(work.Id, first.Id, "山门前的雪停了，他抬头看向石阶尽头。"));
            Assert.True(fixture.Manuscript.TryWrite(work.Id, second.Id, "客栈的灯芯爆了一下，桌上的茶已经凉透。"));
        }

        WorkEntityRow secret = fixture.Entities.Append(
            work.Id,
            WorkLedger.SecretKind,
            "旧年的约定",
            first.Id,
            WorkEntityOrigin.Declared);

        return new Book(work.Id, volume.Id, first.Id, second.Id, secret.Id);
    }

    private sealed class Beats : IProgress<WorkAuditProgress>
    {
        private readonly Action<WorkAuditProgress> _report;

        public Beats(Action<WorkAuditProgress> report)
        {
            _report = report;
        }

        public void Report(WorkAuditProgress value)
        {
            _report(value);
        }
    }
}
