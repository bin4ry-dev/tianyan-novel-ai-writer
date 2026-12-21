using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class LedgerRunsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Original = "剑光过后，山门只剩雪。林昭在雪里站了很久。";

    [Fact]
    public async Task ADirectRunNamesTheDomainTheEntryAndTakesABusyTicket()
    {
        using WorksFixture fixture = new();

        fixture.Runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.ManuscriptKey,
            [new AgentEntryRef(WorkDomains.ManuscriptKey, "Chapter-0001", "第一章")]));

        fixture.Runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        LedgerRunResult ran = await fixture.Runs.OneAsync(
            "Work-0001",
            WorkDomains.ManuscriptKey,
            "Chapter-0001",
            "第一章",
            Token);

        GenerationRequest request = Assert.Single(fixture.Runner.Requests);

        Assert.Equal(GenerationModes.Plan, request.ModeKey);
        Assert.Equal(WorkDomains.ManuscriptKey, request.TargetKey);
        Assert.Equal("Chapter-0001", Assert.Single(request.EntryIds));

        Assert.True(ran.Ran);
        Assert.False(ran.Cancelled);
        Assert.Single(ran.Entries);
        Assert.Contains("第一章", fixture.Busy.Entered);
        Assert.Empty(fixture.Busy.Busy);
    }

    [Fact]
    public async Task ADirectRunCollectsTheIssuesAndTheStoppingSentence()
    {
        using WorksFixture fixture = new();

        AgentIssue issue = WorkLedgerRules.Issue(WorkLedgerRules.ChangesMissedReport, "林昭", "角色状态");

        fixture.Runner.Script.Add(new GenerationUpdate.Issue(WorkDomains.ManuscriptKey, issue));
        fixture.Runner.Script.Add(new GenerationUpdate.Text("这一章还没有正文"));
        fixture.Runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        LedgerRunResult ran = await fixture.Runs.OneAsync(
            "Work-0001",
            WorkDomains.ManuscriptKey,
            "Chapter-0001",
            "第一章",
            Token);

        Assert.False(ran.Ran);
        Assert.Equal(issue.RuleKey, Assert.Single(ran.Issues).RuleKey);
        Assert.Equal("这一章还没有正文", ran.Notice);
    }

    [Fact]
    public async Task AnIncompleteAskNeverReachesTheRunner()
    {
        using WorksFixture fixture = new();

        Assert.Equal(
            LedgerRunResult.None,
            await fixture.Runs.OneAsync("Work-0001", WorkDomains.ManuscriptKey, string.Empty, "第一章", Token));

        Assert.Empty(fixture.Runner.Requests);
    }

    [Fact]
    public async Task TheLedgerPageDeclaresTheSelectedChapterAgain()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId) = await SeedAsync(fixture);

        fixture.Scope.Activate(workId, "测试作品");

        LedgerViewModel viewModel = new(
            fixture.Scope,
            fixture.Ledger,
            fixture.Entities,
            fixture.Memory,
            fixture.Issues,
            fixture.Vectors,
            fixture.EntityVectors,
            fixture.Manuscript,
            fixture.Storage,
            fixture.Structure,
            fixture.Runs,
            fixture.Revisions,
            fixture.Input,
            fixture.Confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Single(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.UnbookedKind, StringComparison.Ordinal));

        fixture.Runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.ManuscriptKey,
            [new AgentEntryRef(WorkDomains.ManuscriptKey, chapterId, "第一章")]));

        fixture.Runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await viewModel.MendOneCommand.ExecuteAsync(LedgerViewModel.UnbookedKind);

        GenerationRequest request = Assert.Single(fixture.Runner.Requests);

        Assert.Equal(WorkDomains.ManuscriptKey, request.TargetKey);
        Assert.Equal(chapterId, Assert.Single(request.EntryIds));
        Assert.Equal(WorksLedgerText.StatusLedgerDeclared(chapterId), viewModel.Status);
    }

    [Fact]
    public async Task TheLedgerPageRebuildsASelectedStaleSettingAndClearsTheMark()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, "测试作品");

        string category = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;
        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            category,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            "林昭",
            category,
            Token);

        Assert.True(fixture.Revisions.Shake(work.Id, WorkDomains.CharacterKey, character.Id));

        LedgerViewModel viewModel = new(
            fixture.Scope,
            fixture.Ledger,
            fixture.Entities,
            fixture.Memory,
            fixture.Issues,
            fixture.Vectors,
            fixture.EntityVectors,
            fixture.Manuscript,
            fixture.Storage,
            fixture.Structure,
            fixture.Runs,
            fixture.Revisions,
            fixture.Input,
            fixture.Confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        LedgerFaultRow row = Assert.Single(
            viewModel.Faults,
            kept => string.Equals(kept.Kind, LedgerViewModel.StaleKind, StringComparison.Ordinal));

        Assert.Contains("林昭", row.Detail, StringComparison.Ordinal);

        fixture.Runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, character.Id, "林昭")]));

        fixture.Runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await viewModel.MendOneCommand.ExecuteAsync(LedgerViewModel.StaleKind);

        GenerationRequest request = Assert.Single(fixture.Runner.Requests);

        Assert.Equal(WorkDomains.CharacterKey, request.TargetKey);
        Assert.Equal(character.Id, Assert.Single(request.EntryIds));
        Assert.False(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Single().Shaky);

        Assert.DoesNotContain(
            viewModel.Faults,
            kept => string.Equals(kept.Kind, LedgerViewModel.StaleKind, StringComparison.Ordinal));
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

        await fixture.Manuscript.TryWriteAsync(work.Id, chapter.Id, Original, Token);

        return (work.Id, chapter.Id);
    }
}
