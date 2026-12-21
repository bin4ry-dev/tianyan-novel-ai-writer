using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogDeleteTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANumberIsNeverHandedOutTwiceEvenAfterTheEntryIsGone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry first = (await Create(fixture, work.Id, WorkDomains.PlaceKey))!;
        WorkIndexEntry second = (await Create(fixture, work.Id, WorkDomains.PlaceKey))!;

        Assert.Equal(WorkIdentity.Compose(WorkDomains.PlaceKey, 1), first.Id);
        Assert.Equal(WorkIdentity.Compose(WorkDomains.PlaceKey, 2), second.Id);

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.PlaceKey, second.Id, Token));

        WorkIndexEntry third = (await Create(fixture, work.Id, WorkDomains.PlaceKey))!;

        Assert.Equal(WorkIdentity.Compose(WorkDomains.PlaceKey, 3), third.Id);

        fixture.Storage.Forget();

        WorkIndexEntry fourth = (await Create(fixture, work.Id, WorkDomains.PlaceKey))!;

        Assert.Equal(WorkIdentity.Compose(WorkDomains.PlaceKey, 4), fourth.Id);
    }

    [Fact]
    public async Task DeletingAnEntryTakesItsContentFileWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry place = (await Create(fixture, work.Id, WorkDomains.PlaceKey))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlaceKey,
            place.Id,
            Fields("Description", "青石巷"),
            null,
            null,
            Token);

        string path = fixture.Layout.EntryFile(work.Id, WorkDomains.PlaceKey, place.Id);

        Assert.True(File.Exists(path));

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.PlaceKey, place.Id, Token));

        Assert.False(File.Exists(path));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.PlaceKey));
        Assert.Empty(await fixture.Entries.ReadAsync(work.Id, WorkDomains.PlaceKey, place.Id, Token));
    }

    [Fact]
    public async Task DeletingAVolumeTakesItsChaptersBlueprintsAndTheirProseWithIt()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId, string chapterId, string blueprintId) = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二三四五", Token);

        string prose = fixture.Layout.ManuscriptFile(workId, chapterId);

        Assert.True(File.Exists(prose));

        WorkRemoval scope = fixture.Removals.Measure(workId, WorkDomains.VolumeKey, volumeId);

        Assert.Equal(1, scope.Volumes);
        Assert.Equal(1, scope.Chapters);
        Assert.Equal(1, scope.Entries);
        Assert.Equal(5, scope.Words);

        Assert.True(await fixture.Removals.RemoveAsync(workId, WorkDomains.VolumeKey, volumeId, Token));

        Assert.Empty(fixture.Storage.Entries(workId, WorkDomains.VolumeKey));
        Assert.Empty(fixture.Storage.Entries(workId, WorkDomains.ChapterKey));
        Assert.Empty(fixture.Storage.Entries(workId, WorkDomains.BlueprintKey));
        Assert.False(File.Exists(prose));
        Assert.DoesNotContain(blueprintId, fixture.Storage.Entries(workId, WorkDomains.BlueprintKey).Select(row => row.Id));
    }

    [Fact]
    public async Task DeletingAWorkTakesTheWholeDirectoryIncludingTheConversations()
    {
        using WorksFixture fixture = new();

        (string workId, _, string chapterId, _) = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二三", Token);
        await fixture.Sessions.CreateAsync(workId, "甲", string.Empty, string.Empty, Token);

        string directory = fixture.Layout.WorkDirectory(workId);

        Assert.True(Directory.Exists(fixture.Layout.ConversationDirectory(workId)));

        WorkRemoval scope = fixture.Removals.MeasureWork(workId);

        Assert.Equal(1, scope.Volumes);
        Assert.Equal(1, scope.Chapters);
        Assert.Equal(1, scope.Entries);
        Assert.Equal(3, scope.Words);

        Assert.True(await fixture.Library.RemoveAsync(workId, Token));

        Assert.False(Directory.Exists(directory));
        Assert.Empty(await fixture.Library.ListAsync(Token));
    }

    [Fact]
    public async Task RefusingTheConfirmationLeavesEverythingWhereItWas()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId, _, _) = await SeedAsync(fixture);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        fixture.Confirm.Answer = false;

        viewModel.SelectedNode = new WorkEntryNode(
            workId,
            WorkDomains.VolumeKey,
            fixture.Storage.Entries(workId, WorkDomains.VolumeKey).Single());

        Assert.True(viewModel.DeleteCommand.CanExecute(null));

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Single(fixture.Storage.Entries(workId, WorkDomains.VolumeKey));
        Assert.Contains(volumeId, fixture.Storage.Entries(workId, WorkDomains.VolumeKey).Select(row => row.Id));
    }

    [Fact]
    public async Task TheConfirmationSpellsOutWhatGoesWithIt()
    {
        using WorksFixture fixture = new();

        (string workId, _, string chapterId, _) = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二三四", Token);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedNode = viewModel.Roots.OfType<WorkNode>().Single(node => node.Id == workId);

        await viewModel.DeleteCommand.ExecuteAsync(null);

        string message = Assert.Single(fixture.Confirm.Asked).Message;

        Assert.Contains("4", message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(fixture.Layout.WorkDirectory(workId)));
    }

    [Fact]
    public async Task DeletingAVolumeRewritesTheChapterIndexOnceInsteadOfOncePerChapter()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await Create(fixture, work.Id, WorkDomains.VolumeKey))!;

        for (int index = 0; index < 8; index++)
        {
            await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token);
            await fixture.Structure.CreateAsync(work.Id, WorkDomains.BlueprintKey, volume.Id, null, Token);
        }

        string chapters = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey);
        string blueprints = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.BlueprintKey);

        int beforeChapters = fixture.Store.Writes.Count(path => path == chapters);
        int beforeBlueprints = fixture.Store.Writes.Count(path => path == blueprints);

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.VolumeKey, volume.Id, Token));

        Assert.Equal(beforeChapters + 1, fixture.Store.Writes.Count(path => path == chapters));
        Assert.Equal(beforeBlueprints + 1, fixture.Store.Writes.Count(path => path == blueprints));

        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.BlueprintKey));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey));
    }

    [Fact]
    public async Task MeasuringWhatGoesAwayNeverRunsOnTheCallingThread()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId, string chapterId, _) = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(workId, chapterId, "一二三", Token);

        int callingThread = Environment.CurrentManagedThreadId;

        fixture.Storage.Forget();
        fixture.Store.ReadThreads.Clear();

        WorkRemoval whole = Blocking.Result(fixture.Removals.MeasureWorkAsync(workId, Token));

        Assert.Equal(3, whole.Words);
        Assert.NotEmpty(fixture.Store.ReadThreads);
        Assert.DoesNotContain(callingThread, fixture.Store.ReadThreads);

        fixture.Storage.Forget();
        fixture.Store.ReadThreads.Clear();

        WorkRemoval scope = Blocking.Result(
            fixture.Removals.MeasureAsync(workId, WorkDomains.VolumeKey, volumeId, Token));

        Assert.Equal(1, scope.Chapters);
        Assert.Equal(3, scope.Words);
        Assert.NotEmpty(fixture.Store.ReadThreads);
        Assert.DoesNotContain(callingThread, fixture.Store.ReadThreads);
    }

    [Fact]
    public async Task DeletingASettingEntryWithLedgerRecordsSaysHowManyPointAtIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await Create(fixture, work.Id, WorkDomains.VolumeKey))!;
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry character = (await Create(fixture, work.Id, WorkDomains.CharacterKey))!;

        WorkLedgerEntry row = new() { Chapter = chapter.Id };

        row.Fields["Character"] = WorkPlaceholders.Word(character.Id);

        fixture.Ledger.Commit(
            work.Id,
            volume.Id,
            new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<WorkLedgerEntry>>(
                StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [row]
            });

        Assert.Equal(1, fixture.Removals.Measure(work.Id, WorkDomains.CharacterKey, character.Id).Records);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedNode = new WorkEntryNode(work.Id, WorkDomains.CharacterKey, character);

        await viewModel.DeleteCommand.ExecuteAsync(null);

        string message = Assert.Single(fixture.Confirm.Asked).Message;

        Assert.Contains(
            WorksText.MessageDeleteLedger(character.Title, 1),
            message,
            StringComparison.Ordinal);

        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task DeletingASettingEntryWithoutLedgerRecordsKeepsTheMessageShort()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry place = (await Create(fixture, work.Id, WorkDomains.PlaceKey))!;

        Assert.Equal(0, fixture.Removals.Measure(work.Id, WorkDomains.PlaceKey, place.Id).Records);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedNode = new WorkEntryNode(work.Id, WorkDomains.PlaceKey, place);

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(
            WorksText.MessageDeleteEntry(place.Title, 1, 0),
            Assert.Single(fixture.Confirm.Asked).Message);
    }

    [Fact]
    public async Task DeletingAnUpstreamMarksTheReferringDownstreamForReview()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry character = (await Create(fixture, work.Id, WorkDomains.CharacterKey))!;
        WorkIndexEntry faction = (await Create(fixture, work.Id, WorkDomains.FactionKey))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.FactionKey,
            faction.Id,
            Fields("Leader", character.Id),
            null,
            null,
            Token);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedNode = new WorkEntryNode(work.Id, WorkDomains.CharacterKey, character);

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Contains(
            WorksText.MessageDeleteReferrers(1),
            Assert.Single(fixture.Confirm.Asked).Message,
            StringComparison.Ordinal);

        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
        Assert.True(fixture.Storage.Entries(work.Id, WorkDomains.FactionKey).Single().Shaky);
        Assert.Contains(fixture.Revisions.Pending(work.Id), stale => stale.EntryId == faction.Id);
    }

    private static async Task<WorkIndexEntry?> Create(WorksFixture fixture, string workId, string domainKey)
    {
        return await fixture.Structure.CreateAsync(workId, domainKey, null, null, Token);
    }

    private static System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement> Fields(
        string key,
        string value)
    {
        return new System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
        {
            [key] = WorkPlaceholders.Word(value)
        };
    }

    private static async Task<(string WorkId, string VolumeId, string ChapterId, string BlueprintId)> SeedAsync(
        WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await Create(fixture, work.Id, WorkDomains.VolumeKey))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry blueprint = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.BlueprintKey,
            volume.Id,
            null,
            Token))!;

        return (work.Id, volume.Id, chapter.Id, blueprint.Id);
    }
}
