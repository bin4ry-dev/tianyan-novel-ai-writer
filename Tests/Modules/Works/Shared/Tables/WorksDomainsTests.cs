using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksDomainsTests
{
    [Fact]
    public void EveryIndexedDomainCarriesItsOwnIconAndNoTwoShareOne()
    {
        string[] keys = [.. WorkDomains.Indexed.Select(row => row.IconKey)];

        Assert.Equal(11, keys.Length);
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(global::TY.Framework.UI.Icons.IconKeys.Config, keys);
        Assert.DoesNotContain(global::TY.Framework.UI.Icons.IconKeys.File, keys);

        Assert.Equal(
            global::TY.Framework.UI.Icons.IconKeys.Person,
            WorkDomains.Find(WorkDomains.CharacterKey)!.IconKey);

        Assert.Equal(
            global::TY.Framework.UI.Icons.IconKeys.Page,
            WorkDomains.Find(WorkDomains.ChapterKey)!.IconKey);
    }

    [Fact]
    public void ADomainNodeAndItsEntriesWearTheSameIcon()
    {
        WorkDomainRow domain = WorkDomains.Find(WorkDomains.PlaceKey)!;

        WorkDomainNode node = new("Work-0001", domain, []);
        WorkEntryNode entry = new("Work-0001", domain.Key, new WorkIndexEntry { Id = "Place-0001" });

        Assert.Equal(global::TY.Framework.UI.Icons.IconKeys.Pin, node.IconKey);
        Assert.Equal(global::TY.Framework.UI.Icons.IconKeys.Pin, entry.IconKey);
    }

    [Fact]
    public void ThereAreFourteenDomains()
    {
        Assert.Equal(14, WorkDomains.All.Count);
        Assert.Equal(11, WorkDomains.Indexed.Count);
    }

    [Fact]
    public void TheConversationIsASessionDomainSoItStaysOutOfTheContentIndex()
    {
        WorkDomainRow conversation = Assert.Single(
            WorkDomains.All,
            row => row.Shape == WorkDomainShape.Session);

        Assert.Equal(WorkDomains.ConversationKey, conversation.Key);
        Assert.False(conversation.HasIndex);
        Assert.DoesNotContain(conversation, WorkDomains.Indexed);
    }

    [Fact]
    public void DomainKeysAreUnique()
    {
        Assert.Equal(
            WorkDomains.All.Count,
            WorkDomains.All.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ElevenDomainsSitInTheTwoBranchesAndTheOtherThreeSitOutside()
    {
        Assert.Equal(2, WorkDomains.Branches.Count);
        Assert.Equal(7, WorkDomains.InBranch(WorkDomains.DesignBranch).Count);
        Assert.Equal(4, WorkDomains.InBranch(WorkDomains.WritingBranch).Count);

        string[] outside = [.. WorkDomains.All.Where(row => row.BranchKey is null).Select(row => row.Key)];

        Assert.Equal(
            [WorkDomains.ManuscriptKey, WorkDomains.PolishKey, WorkDomains.ConversationKey],
            outside);
    }

    [Fact]
    public void DesignHoldsTheSevenSettingDomainsAndWritingHoldsTheFourStructureOnes()
    {
        Assert.Equal(
            [
                WorkDomains.AnalysisKey, WorkDomains.MaterialKey, WorkDomains.WorldKey, WorkDomains.CharacterKey,
                WorkDomains.FactionKey, WorkDomains.PlaceKey, WorkDomains.PlotKey
            ],
            WorkDomains.InBranch(WorkDomains.DesignBranch).Select(row => row.Key));

        Assert.Equal(
            [WorkDomains.OutlineKey, WorkDomains.VolumeKey, WorkDomains.ChapterKey, WorkDomains.BlueprintKey],
            WorkDomains.InBranch(WorkDomains.WritingBranch).Select(row => row.Key));
    }

    [Fact]
    public void TheTwoProseDomainsAreAttachedToTheChapterAndCarryNoIndex()
    {
        WorkDomainRow[] attached = [.. WorkDomains.All.Where(row => row.Shape == WorkDomainShape.Attached)];

        Assert.Equal([WorkDomains.ManuscriptKey, WorkDomains.PolishKey], attached.Select(row => row.Key));
        Assert.Equal(WorkDomains.Prose, attached.Select(row => row.Key));

        Assert.All(attached, row =>
        {
            Assert.False(row.HasIndex);
            Assert.Null(row.BranchKey);
            Assert.Equal(WorkDomains.ChapterKey, row.ParentKey);
            Assert.True(WorkDomains.WritesProse(row.Key));
        });

        Assert.False(WorkDomains.WritesProse(WorkDomains.ChapterKey));
    }

    [Fact]
    public void EightDomainsClassifyByAFixedTableAndThreeFollowTheVolumes()
    {
        Assert.Equal(8, WorkDomains.All.Count(row => row.CategorySource == WorkCategorySource.Fixed));
        Assert.Equal(3, WorkDomains.All.Count(row => row.CategorySource == WorkCategorySource.Volumes));

        Assert.Equal(
            [WorkDomains.VolumeKey, WorkDomains.ChapterKey, WorkDomains.BlueprintKey],
            WorkDomains.All.Where(row => row.CategorySource == WorkCategorySource.Volumes).Select(row => row.Key));
    }

    [Fact]
    public void EveryFixedSourceDomainNamesItsAxisAndHasAtLeastOneValue()
    {
        foreach (WorkDomainRow row in WorkDomains.All.Where(row => row.CategorySource == WorkCategorySource.Fixed))
        {
            Assert.False(string.IsNullOrWhiteSpace(row.CategoryField));
            Assert.NotEmpty(WorkCategories.Fixed(row.Key));
        }
    }

    [Fact]
    public void DomainsThatFollowTheVolumesDoNotNameAnAxis()
    {
        foreach (WorkDomainRow row in WorkDomains.All.Where(row => row.CategorySource != WorkCategorySource.Fixed))
        {
            Assert.Null(row.CategoryField);
            Assert.Empty(WorkCategories.Fixed(row.Key));
        }
    }

    [Fact]
    public void TheFixedTablesHoldThirtyTwoValuesInTotal()
    {
        Assert.Equal(32, WorkDomains.All.Sum(row => WorkCategories.Fixed(row.Key).Count));
    }

    [Fact]
    public void CharacterCarriesTheFiveTypesTheOldBuildUsed()
    {
        Assert.Equal(
            ["Protagonist", "Major", "KeySupporting", "MinorSupporting", "Extra"],
            WorkCategories.Fixed(WorkDomains.CharacterKey).Select(row => row.Key));
    }

    [Fact]
    public void FactionHasTenValuesAndPlaceHasNine()
    {
        Assert.Equal(10, WorkCategories.Fixed(WorkDomains.FactionKey).Count);
        Assert.Equal(9, WorkCategories.Fixed(WorkDomains.PlaceKey).Count);
        Assert.Equal(4, WorkCategories.Fixed(WorkDomains.PlotKey).Count);
    }

    [Fact]
    public void CategoryKeysAreAsciiAndUniqueWithinTheirDomainAndOrderIsStrictlyIncreasing()
    {
        foreach (WorkDomainRow domain in WorkDomains.All)
        {
            IReadOnlyList<WorkCategoryRow> rows = WorkCategories.Fixed(domain.Key);

            Assert.Equal(rows.Count, rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count());
            Assert.All(rows, row => Assert.True(row.Key.All(char.IsAsciiLetter), row.Key));
            Assert.All(rows, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
            Assert.Equal([.. rows.OrderBy(row => row.Order).Select(row => row.Key)], rows.Select(row => row.Key));
        }
    }

    [Fact]
    public void TheVolumeSlotsAreNamedAfterTheVolumeIdsSoEntriesLineUpWithThem()
    {
        IReadOnlyList<WorkCategoryRow> slots = WorkCategories.Slots(3);

        Assert.Equal(["Volume-0001", "Volume-0002", "Volume-0003"], slots.Select(row => row.Key));
        Assert.Empty(WorkCategories.Slots(0));
        Assert.Empty(WorkCategories.Slots(-1));
    }

    [Fact]
    public void EveryVolumeSitsInTheOneWholeBookSlotAChapterSitsInItsParentSlot()
    {
        WorkDomainRow volume = WorkDomains.Find(WorkDomains.VolumeKey)!;
        WorkDomainRow chapter = WorkDomains.Find(WorkDomains.ChapterKey)!;
        WorkDomainRow character = WorkDomains.Find(WorkDomains.CharacterKey)!;

        WorkIndexEntry volumeEntry = new() { Id = "Volume-0002" };
        WorkIndexEntry chapterEntry = new() { Id = "Chapter-0009", ParentId = "Volume-0002" };
        WorkIndexEntry characterEntry = new() { Id = "Character-0001", CategoryKey = "Protagonist" };

        Assert.Equal(WorkCategories.BookKey, WorkCategories.Resolve(volume, volumeEntry));
        Assert.Equal(WorkCategories.BookKey, WorkCategories.Resolve(volume, new WorkIndexEntry { Id = "Volume-0007" }));
        Assert.Equal("Volume-0002", WorkCategories.Resolve(chapter, chapterEntry));
        Assert.Equal("Protagonist", WorkCategories.Resolve(character, characterEntry));
    }

    [Fact]
    public void TheWholeBookSlotIsASingleFallbackRowThatStaysOutOfTheFixedTables()
    {
        WorkCategoryRow book = Assert.Single(WorkCategories.Book());

        Assert.Equal(WorkCategories.BookKey, book.Key);
        Assert.True(book.IsFallback);
        Assert.False(string.IsNullOrWhiteSpace(book.Name));
        Assert.Empty(WorkCategories.Fixed(WorkDomains.VolumeKey));
        Assert.Null(WorkCategories.Find(WorkDomains.VolumeKey, WorkCategories.BookKey));
    }

    [Fact]
    public void ChaptersHangUnderVolumesAndBlueprintsDoToo()
    {
        Assert.Equal(WorkDomains.VolumeKey, WorkDomains.Find(WorkDomains.ChapterKey)!.ParentKey);
        Assert.Equal(WorkDomains.VolumeKey, WorkDomains.Find(WorkDomains.BlueprintKey)!.ParentKey);
        Assert.Null(WorkDomains.Find(WorkDomains.VolumeKey)!.ParentKey);
    }

    [Fact]
    public void EveryParentKeyPointsAtARealDomain()
    {
        foreach (WorkDomainRow row in WorkDomains.All)
        {
            if (row.ParentKey is not null)
            {
                Assert.NotNull(WorkDomains.Find(row.ParentKey));
            }
        }
    }

    [Fact]
    public void DomainKeysStayAsciiAndLegalAsPathSegments()
    {
        char[] invalid = Path.GetInvalidFileNameChars();

        Assert.All(WorkDomains.All, row =>
        {
            Assert.True(row.Key.All(char.IsAsciiLetter), row.Key);
            Assert.Equal(-1, row.Key.IndexOfAny(invalid));
            Assert.False(string.IsNullOrWhiteSpace(row.Name));
        });
    }

    [Fact]
    public void EveryIndexedDomainHasAFieldTableEvenWhileItIsStillEmpty()
    {
        foreach (WorkDomainRow row in WorkDomains.All.Where(row => row.BranchKey is not null))
        {
            Assert.NotNull(WorkFields.For(row.Key));
        }
    }

    [Fact]
    public void ThereAreThreeModesAndManuscriptIsTheDefault()
    {
        Assert.Equal(3, WorkModes.Table.Count);
        Assert.Equal(WorkTreeMode.Manuscript, WorkModes.Default);
        Assert.Equal(WorkTreeMode.Manuscript, WorkModes.Table[0].Mode);
        Assert.Equal(WorkTreeMode.Ledger, WorkModes.Table[^1].Mode);

        foreach (WorkTreeMode mode in Enum.GetValues<WorkTreeMode>())
        {
            Assert.Equal(mode, WorkModes.Find(mode).Mode);
        }
    }

    [Fact]
    public void UnknownKeysResolveToNothing()
    {
        Assert.Null(WorkDomains.Find("Nope"));
        Assert.Null(WorkDomains.Find(null));
        Assert.Empty(WorkDomains.InBranch("Nope"));
        Assert.Empty(WorkCategories.Fixed("Nope"));
        Assert.Null(WorkCategories.Find(WorkDomains.CharacterKey, "Nope"));
        Assert.Null(WorkCategories.Find(WorkDomains.CharacterKey, null));
    }
}
