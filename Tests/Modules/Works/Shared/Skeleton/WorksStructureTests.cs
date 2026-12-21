using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksStructureTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreatingAWholeBatchTouchesTheIndexOnceAndNumbersThemInOrder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string index = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.CharacterKey);
        string category = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;

        fixture.Store.Writes.Clear();

        IReadOnlyList<WorkIndexEntry> created = await fixture.Structure.CreateManyAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            [null, category, "根本没有这一类"],
            Token);

        Assert.Equal(3, created.Count);
        Assert.Equal(1, fixture.Store.Writes.Count(path => path == index));
        Assert.Equal(3, fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Count);
        Assert.Equal([0, 1, 2], created.Select(entry => entry.Order));
        Assert.Equal(3, created.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(WorkCategories.Fallback(WorkDomains.CharacterKey)!.Key, created[0].CategoryKey);
        Assert.Equal(category, created[1].CategoryKey);
        Assert.Equal(WorkCategories.Fallback(WorkDomains.CharacterKey)!.Key, created[2].CategoryKey);
    }

    [Fact]
    public async Task ABatchForADomainThatWantsAParentIsRefusedWithoutOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Empty(await fixture.Structure.CreateManyAsync(
            work.Id,
            WorkDomains.ChapterKey,
            null,
            [null, null],
            Token));

        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey));
    }

    [Fact]
    public async Task AnEmptyDomainReadsBackAsAnEmptyList()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot =
            await fixture.Structure.SnapshotAsync(work.Id, Token);

        Assert.Equal(WorkDomains.Indexed.Count, snapshot.Count);
        Assert.All(snapshot.Values, Assert.Empty);
    }

    [Fact]
    public async Task EntriesGetConsecutiveIdsWithinTheirOwnDomain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry? first = await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);
        WorkIndexEntry? second = await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);
        WorkIndexEntry? other = await fixture.Structure.CreateAsync(work.Id, WorkDomains.WorldKey, token: Token);

        Assert.Equal("Character-0001", first!.Id);
        Assert.Equal("Character-0002", second!.Id);
        Assert.Equal("World-0001", other!.Id);
    }

    [Fact]
    public async Task SixteenEntriesAskedForAtTheSameTimeNeverCollide()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Task<WorkIndexEntry?>[] asked =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(_ => Task.Run(
                    () => fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token),
                    Token))
        ];

        WorkIndexEntry?[] created = await Task.WhenAll(asked);

        string[] ids = [.. created.Select(entry => entry!.Id)];

        Assert.Equal(16, ids.Distinct(StringComparer.Ordinal).Count());

        fixture.Structure.Forget();

        IReadOnlyList<WorkIndexEntry> stored = fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(16, stored.Count);
        Assert.Equal(16, stored.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task TheIndexLandsDirectlyUnderTheWorkAndOnlyForTheDomainThatWasTouched()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);

        string expected = Path.Combine(
            fixture.Layout.WorkDirectory(work.Id),
            WorkLayout.ContentFolderName,
            WorkDomains.CharacterKey,
            WorkLayout.IndexFileName);

        Assert.Equal(expected, fixture.Layout.DomainIndexFile(work.Id, WorkDomains.CharacterKey));
        Assert.True(File.Exists(expected));
        Assert.False(Directory.Exists(fixture.Layout.DomainDirectory(work.Id, WorkDomains.WorldKey)));
        Assert.False(Directory.Exists(fixture.Layout.ManuscriptDirectory(work.Id)));
    }

    [Fact]
    public async Task ANewEntryTakesTheCategoryItWasCreatedUnder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry created =
            (await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token))!;

        Assert.Equal("Protagonist", created.CategoryKey);

        fixture.Structure.Forget();

        IReadOnlyList<WorkIndexEntry> reread =
            (await fixture.Structure.SnapshotAsync(work.Id, Token))[WorkDomains.CharacterKey];

        Assert.Equal("Protagonist", Assert.Single(reread).CategoryKey);
    }

    [Fact]
    public async Task ACategoryThatIsNotInTheTableLandsOnTheDomainsFallbackInsteadOfNowhere()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry created =
            (await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Nope", token: Token))!;

        Assert.Equal(WorkCategories.Fallback(WorkDomains.CharacterKey)!.Key, created.CategoryKey);
        Assert.NotNull(WorkCategories.Find(WorkDomains.CharacterKey, created.CategoryKey));
    }

    [Fact]
    public async Task ACategoryGivenByItsDisplayNameIsAcceptedBecauseModelsAnswerInChinese()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkCategoryRow asked = WorkCategories.Fixed(WorkDomains.CharacterKey)[0];

        WorkIndexEntry created = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            categoryKey: asked.Name,
            token: Token))!;

        Assert.Equal(asked.Key, created.CategoryKey);
    }

    [Fact]
    public void EveryDomainWithFixedCategoriesDeclaresExactlyOneFallbackRow()
    {
        foreach (WorkDomainRow domain in WorkDomains.All
            .Where(row => row.CategorySource == WorkCategorySource.Fixed))
        {
            IReadOnlyList<WorkCategoryRow> rows = WorkCategories.Fixed(domain.Key);

            Assert.NotEmpty(rows);
            Assert.Single(rows, row => row.IsFallback);
            Assert.NotNull(WorkCategories.Fallback(domain.Key));
            Assert.NotEqual(WorkCategories.UnassignedKey, WorkCategories.Fallback(domain.Key)!.Key);
        }
    }

    [Fact]
    public async Task AHandMadeEntryInAManyWayDomainStillLandsOnTheFallbackRatherThanNowhere()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        foreach (WorkDomainRow domain in WorkDomains.All
            .Where(row => row.CategorySource == WorkCategorySource.Fixed))
        {
            WorkIndexEntry created = (await fixture.Structure.CreateAsync(work.Id, domain.Key, token: Token))!;

            Assert.Equal(WorkCategories.Fallback(domain.Key)!.Key, created.CategoryKey);
            Assert.NotNull(WorkCategories.Find(domain.Key, created.CategoryKey));
        }
    }

    [Fact]
    public async Task APlaceThatTheProseDeclaredOnItsOwnIsSortedInsteadOfLeftUnassigned()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry declared = fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "青石巷")!;

        Assert.Equal("青石巷", declared.Title);
        Assert.Equal(WorkCategories.Fallback(WorkDomains.PlaceKey)!.Key, declared.CategoryKey);
    }

    [Fact]
    public async Task SortingAnEntryMovesItAndRefusesACategoryThatIsNotInTheTable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            categoryKey: "Extra",
            token: Token))!;

        Assert.True(await fixture.Structure.SortAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            "Protagonist",
            Token));

        fixture.Structure.Forget();

        Assert.Equal(
            "Protagonist",
            Assert.Single((await fixture.Structure.SnapshotAsync(work.Id, Token))[WorkDomains.CharacterKey])
                .CategoryKey);

        Assert.False(await fixture.Structure.SortAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            "根本没有这一类",
            Token));

        Assert.False(await fixture.Structure.SortAsync(
            work.Id,
            WorkDomains.CharacterKey,
            "Character-0404",
            "Major",
            Token));

        Assert.False(await fixture.Structure.SortAsync(
            work.Id,
            WorkDomains.ChapterKey,
            entry.Id,
            "Volume-0001",
            Token));
    }

    [Fact]
    public async Task SortingAcceptsTheChineseNameTheWayTheMenuHandsItOver()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkCategoryRow wanted = WorkCategories.Fixed(WorkDomains.CharacterKey)[0];

        Assert.True(await fixture.Structure.SortAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            wanted.Name,
            Token));

        Assert.Equal(
            wanted.Key,
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    [Fact]
    public async Task NothingAnyoneCanCreateByHandEverLandsInTheUnassignedBucket()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        foreach (WorkDomainRow domain in WorkDomains.All
            .Where(row => row.CategorySource == WorkCategorySource.Fixed))
        {
            foreach (string? asked in new[] { null, "", "   ", "根本没有这一类", WorkCategories.UnassignedKey })
            {
                WorkIndexEntry created = (await fixture.Structure.CreateAsync(
                    work.Id,
                    domain.Key,
                    categoryKey: asked,
                    token: Token))!;

                Assert.NotNull(created.CategoryKey);
                Assert.NotEqual(WorkCategories.UnassignedKey, created.CategoryKey);
                Assert.NotNull(WorkCategories.Find(domain.Key, created.CategoryKey));
            }
        }
    }

    [Fact]
    public async Task DomainsThatFollowTheVolumesNeverStoreACategoryKey()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, token: Token))!;

        Assert.Null(volume.CategoryKey);
        Assert.Null(chapter.CategoryKey);
        Assert.Equal(volume.Id, chapter.ParentId);
    }

    [Fact]
    public async Task ChaptersAndBlueprintsRefuseToExistWithoutAVolume()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Null(await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, token: Token));
        Assert.Null(await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, "Volume-9", token: Token));
        Assert.Null(await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, "Character-0001", token: Token));
        Assert.Null(await fixture.Structure.CreateAsync(work.Id, WorkDomains.BlueprintKey, token: Token));
    }

    [Fact]
    public async Task TheAttachedDomainAndUnknownDomainsRefuseEntries()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Null(await fixture.Structure.CreateAsync(work.Id, WorkDomains.ManuscriptKey, token: Token));
        Assert.Null(await fixture.Structure.CreateAsync(work.Id, "Nope", token: Token));
    }

    [Fact]
    public async Task OrderStartsAtZeroAndCountsPerParent()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry firstVolume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry secondVolume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry firstChapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, firstVolume.Id, token: Token))!;
        WorkIndexEntry secondChapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, firstVolume.Id, token: Token))!;
        WorkIndexEntry elsewhere = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, secondVolume.Id, token: Token))!;

        Assert.Equal(0, firstVolume.Order);
        Assert.Equal(1, secondVolume.Order);
        Assert.Equal(0, firstChapter.Order);
        Assert.Equal(1, secondChapter.Order);
        Assert.Equal(0, elsewhere.Order);
    }

    [Fact]
    public async Task RenamingAnEntryKeepsItsIdAndItsCategoryAndSurvivesAColdRead()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry =
            (await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Major", token: Token))!;

        Assert.True(await fixture.Structure.RenameAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            " 沈昭 ",
            Token));

        fixture.Structure.Forget();

        WorkIndexEntry reread =
            (await fixture.Structure.SnapshotAsync(work.Id, Token))[WorkDomains.CharacterKey][0];

        Assert.Equal(entry.Id, reread.Id);
        Assert.Equal("沈昭", reread.Title);
        Assert.Equal("Major", reread.CategoryKey);
    }

    [Fact]
    public async Task RenamingRefusesBlanksAndUnknownTargets()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token))!;

        Assert.False(await fixture.Structure.RenameAsync(work.Id, WorkDomains.CharacterKey, entry.Id, "  ", token: Token));
        Assert.False(await fixture.Structure.RenameAsync(work.Id, WorkDomains.CharacterKey, "Character-0404", "沈昭", token: Token));
        Assert.False(await fixture.Structure.RenameAsync(work.Id, "Nope", entry.Id, "沈昭", token: Token));
    }

    [Fact]
    public async Task ABrokenIndexFallsBackToTheBackupCopy()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);

        string index = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.CharacterKey);

        Assert.True(File.Exists(index + ".bak"));

        File.WriteAllText(index, "{ 半截文件");

        fixture.Structure.Forget();

        Assert.Single((await fixture.Structure.SnapshotAsync(work.Id, Token))[WorkDomains.CharacterKey]);
    }

    [Fact]
    public async Task ContentFilesWithNoIndexRowStayInvisibleAndUntouched()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);

        string orphan = fixture.Layout.EntryFile(work.Id, WorkDomains.CharacterKey, "Character-9999");

        File.WriteAllText(orphan, "{}");

        fixture.Structure.Forget();

        Assert.Single((await fixture.Structure.SnapshotAsync(work.Id, Token))[WorkDomains.CharacterKey]);
        Assert.True(File.Exists(orphan));
    }

    [Fact]
    public async Task ASnapshotOnlyTouchesEachIndexOnce()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.SnapshotAsync(work.Id, Token);

        int first = fixture.Store.Reads.Count;

        await fixture.Structure.SnapshotAsync(work.Id, Token);
        await fixture.Structure.SnapshotAsync(work.Id, Token);

        Assert.Equal(first, fixture.Store.Reads.Count);
        Assert.Equal(
            WorkDomains.Indexed.Count,
            fixture.Store.Reads.Count(path => path.EndsWith(WorkLayout.IndexFileName, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task LayoutRefusesIdentifiersThatDoNotBelong()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Throws<ArgumentException>(() => fixture.Layout.WorkDirectory("神秘"));
        Assert.Throws<ArgumentException>(() => fixture.Layout.DomainDirectory(work.Id, "Nope"));
        Assert.Throws<ArgumentException>(() => fixture.Layout.EntryFile(work.Id, WorkDomains.CharacterKey, "World-0001"));
        Assert.Throws<ArgumentException>(() => fixture.Layout.ManuscriptFile(work.Id, "Volume-0001"));
    }

    [Fact]
    public async Task TheConversationDomainTakesNoEntriesBecauseItIsNotContent()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Null(await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ConversationKey,
            token: Token));

        Assert.False(await fixture.Structure.RenameAsync(
            work.Id,
            WorkDomains.ConversationKey,
            "Conversation-0001",
            "甲",
            Token));

        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot =
            await fixture.Structure.SnapshotAsync(work.Id, Token);

        Assert.Equal(11, snapshot.Count);
        Assert.DoesNotContain(WorkDomains.ConversationKey, snapshot.Keys);
    }

    [Fact]
    public void TheContentSideAndTheProcessSideAreTheOnlyTwoDirectoriesUnderAWork()
    {
        using WorksFixture fixture = new();

        string root = fixture.Layout.WorkDirectory("Work-0001");

        Assert.Equal(
            Path.Combine(root, WorkLayout.ContentFolderName),
            fixture.Layout.ContentDirectory("Work-0001"));

        Assert.Equal(
            Path.Combine(root, WorkLayout.ContentFolderName, WorkDomains.CharacterKey),
            fixture.Layout.DomainDirectory("Work-0001", WorkDomains.CharacterKey));

        Assert.Equal(
            Path.Combine(root, WorkLayout.ContentFolderName, WorkLayout.ManuscriptFolderName),
            fixture.Layout.ManuscriptDirectory("Work-0001"));

        Assert.Equal(
            Path.Combine(root, WorkLayout.ConversationFolderName),
            fixture.Layout.ConversationDirectory("Work-0001"));
    }

    [Fact]
    public void TheContentSideRefusesTheConversationKeyBecauseThatOneLivesOnTheProcessSide()
    {
        using WorksFixture fixture = new();

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.DomainDirectory("Work-0001", WorkDomains.ConversationKey));

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.DomainIndexFile("Work-0001", WorkDomains.ConversationKey));
    }

    [Fact]
    public void ManuscriptFilesSitBesideTheirChapterId()
    {
        using WorksFixture fixture = new();

        string manuscript = fixture.Layout.ManuscriptFile("Work-0001", "Chapter-0007");

        Assert.EndsWith(
            Path.Combine(WorkLayout.ManuscriptFolderName, "Chapter-0007.txt"),
            manuscript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheLayoutDoesNotResolveEitherRootUntilSomeoneAsksForAPath()
    {
        int resolves = 0;
        int caches = 0;

        WorkLayout layout = new(
            () =>
            {
                resolves++;

                return Path.GetTempPath();
            },
            () =>
            {
                caches++;

                return Path.GetTempPath();
            });

        Assert.Equal(0, resolves);
        Assert.Equal(0, caches);

        _ = layout.WorkFile("Work-0001");

        Assert.Equal(1, resolves);
        Assert.Equal(0, caches);

        _ = layout.WorkFile("Work-0002");
        _ = layout.DomainIndexFile("Work-0001", WorkDomains.CharacterKey);

        Assert.Equal(1, resolves);

        _ = layout.PackageDirectory("Work-0001");
        _ = layout.PackageDirectory("Work-0002");

        Assert.Equal(1, caches);
        Assert.Equal(1, resolves);
    }

    [Fact]
    public void LookingUpAnAbsentDomainIsCheapAndSafe()
    {
        Assert.Null(WorkDomains.Find(null));
        Assert.Null(WorkDomains.Find(""));
        Assert.Null(WorkDomains.Find("character"));
        Assert.Same(
            WorkDomains.InBranch(WorkDomains.DesignBranch),
            WorkDomains.InBranch(WorkDomains.DesignBranch));
    }

    [Fact]
    public async Task AHandMadeChapterIsNamedAfterItsOwnNumberEvenAfterAnEarlierOneWasDeleted()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, token: Token);

        Assert.True((await fixture.Removals.RemoveAndDetachAsync(
            work.Id,
            WorkDomains.ChapterKey,
            first.Id,
            Token)).Removed);

        WorkIndexEntry third = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        Assert.Equal("Chapter-0001", third.Id);
        Assert.Equal(WorksText.DefaultChapterName(1), third.Title);
        Assert.Equal(WorksText.DefaultChapterName(1), new WorkEntryNode(work.Id, WorkDomains.ChapterKey, third).Label);
    }

    [Fact]
    public async Task AHandMadeVolumeRefillsTheMissingOfficialNumber()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token);

        Assert.True((await fixture.Removals.RemoveAndDetachAsync(
            work.Id,
            WorkDomains.VolumeKey,
            first.Id,
            Token)).Removed);

        WorkIndexEntry third = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        Assert.Equal("Volume-0001", third.Id);
        Assert.Equal(WorksText.DefaultVolumeName(1), third.Title);
    }

    [Fact]
    public async Task AChapterCreatedForANumberCarriesThatNumberInItsIdAndItsIndexRow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        IReadOnlyDictionary<int, WorkIndexEntry> created = await fixture.Structure.CreateChaptersAsync(
            work.Id,
            volume.Id,
            [246, 247],
            Token);

        Assert.Equal("Chapter-0246", created[246].Id);
        Assert.Equal("Chapter-0247", created[247].Id);
        Assert.Equal(246, created[246].Number);
        Assert.Equal(WorksText.DefaultChapterName(247), created[247].Title);
        Assert.All(created.Values, chapter => Assert.Equal(volume.Id, chapter.ParentId));

        WorkIndexEntry manual = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        Assert.Equal("Chapter-0001", manual.Id);
    }

    [Fact]
    public async Task ANumberThatAnotherChapterAlreadyHoldsIsNeverCreatedTwice()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [5], Token);

        IReadOnlyDictionary<int, WorkIndexEntry> again = await fixture.Structure.CreateChaptersAsync(
            work.Id,
            volume.Id,
            [5, 5, 6],
            Token);

        Assert.Equal([6], again.Keys);
        Assert.Equal(2, fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Count);
        Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey), entry => entry.Id == "Chapter-0005");
    }

    [Fact]
    public async Task AFilledHoleSitsBetweenItsNeighboursInsteadOfAtTheEndOfTheVolume()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [1, 2, 4, 5], Token);
        await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [3], Token);

        Assert.Equal(
            ["Chapter-0001", "Chapter-0002", "Chapter-0003", "Chapter-0004", "Chapter-0005"],
            fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Select(entry => entry.Id));
        Assert.Equal(
            [0, 1, 2, 3, 4],
            fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Select(entry => entry.Order));
    }
}
