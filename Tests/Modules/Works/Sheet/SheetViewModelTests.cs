using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Text;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Modules.Works.Sheet;

public class SheetViewModelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEntryWithNothingInItOpensWithEverySectionAndSaysSo()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Assert.Equal(
            WorkFields.For(WorkDomains.PlaceKey).Select(row => row.GroupName).Distinct().Count(),
            viewModel.Sections.Count);

        Assert.Equal(WorksText.StatusEntryEmpty, viewModel.Status);
        Assert.False(viewModel.IsDirty);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task EditingAFieldTurnsOnSaveAndTheValueComesBackFromDisk()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Field(viewModel, "Description").Text = "雨后的青石巷";

        Assert.True(viewModel.IsDirty);
        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsDirty);
        Assert.Equal(FormText.StatusSaved, viewModel.Status);

        IReadOnlyDictionary<string, JsonElement> stored = await fixture.Entries.ReadAsync(
            workId,
            WorkDomains.PlaceKey,
            entryId,
            Token);

        Assert.Equal("雨后的青石巷", stored["Description"].GetString());
    }

    [Fact]
    public async Task SavingLeavesTheTitleAndTheCategoryToTheTree()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        WorkIndexEntry before = fixture.Storage.Entries(workId, WorkDomains.PlaceKey).Single();

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, before.Title, Token);

        Field(viewModel, "Description").Text = "改一句";

        await viewModel.SaveCommand.ExecuteAsync(null);

        WorkIndexEntry after = fixture.Storage.Entries(workId, WorkDomains.PlaceKey).Single();

        Assert.Equal(before.Title, after.Title);
        Assert.Equal(before.CategoryKey, after.CategoryKey);
    }

    [Fact]
    public async Task WhatTheCodeFilledStaysOnDiskEvenAfterTheUserSaves()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.OutlineKey);

        Dictionary<string, JsonElement> seeded = new(StringComparer.Ordinal)
        {
            [WorkEntries.AllocatedVolumesField] = WorkPlaceholders.Number(8)
        };

        Assert.True(fixture.Scale.TrySave(workId, null, new WorkScalePlan { TotalChapters = 800, TotalVolumes = 8 }, out _));

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.OutlineKey, entryId, "全书大纲", Token);

        Assert.True(Field(viewModel, WorkEntries.AllocatedVolumesField).IsReadOnly);

        Field(viewModel, "OneLineOutline").Text = "一句话立意";

        await viewModel.SaveCommand.ExecuteAsync(null);

        IReadOnlyDictionary<string, JsonElement> stored = await fixture.Entries.ReadAsync(
            workId,
            WorkDomains.OutlineKey,
            entryId,
            Token);

        Assert.Equal(8, stored[WorkEntries.AllocatedVolumesField].GetInt32());
        Assert.Equal("一句话立意", stored["OneLineOutline"].GetString());
    }

    [Fact]
    public async Task ThePickerOffersTheTargetDomainAndNeverTheEntryItself()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        SheetField spot = Field(viewModel, "Place");

        Assert.False(viewModel.IsPicking);

        viewModel.PickCommand.Execute(spot);

        Assert.True(viewModel.IsPicking);
        Assert.Equal(place.Id, Assert.Single(viewModel.Candidates.All).EntryId);
        Assert.DoesNotContain(viewModel.Candidates.All, link => link.EntryId == entryId);

        viewModel.TakeCommand.Execute(viewModel.Candidates.Page.Single());

        Assert.Equal(place.Id, Assert.Single(spot.Links).EntryId);
        Assert.False(viewModel.IsPicking);
        Assert.True(viewModel.IsDirty);
    }

    [Fact]
    public async Task CancellingThePickerClosesItEvenWhenNoFieldIsPassed()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        await fixture.Structure.CreateAsync(workId, WorkDomains.PlaceKey, null, null, Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        viewModel.PickCommand.Execute(Field(viewModel, "Place"));

        Assert.True(viewModel.IsPicking);

        viewModel.PickCommand.Execute(null);

        Assert.False(viewModel.IsPicking);
    }

    [Fact]
    public async Task ALongTextFieldOpensTheSamePanelAndWritesStraightIntoTheField()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        viewModel.IsReading = false;

        SheetField description = Field(viewModel, "Description");

        Assert.False(viewModel.ShowPanel);

        viewModel.WriteCommand.Execute(description);

        Assert.True(viewModel.IsWriting);
        Assert.True(viewModel.ShowPanel);
        Assert.Same(description, viewModel.Writing);

        viewModel.Writing!.Text = "雨后的青石巷";

        Assert.Equal("雨后的青石巷", description.Text);
        Assert.True(viewModel.IsDirty);

        viewModel.WriteCommand.Execute(null);

        Assert.False(viewModel.IsWriting);
        Assert.False(viewModel.ShowPanel);
        Assert.Equal("雨后的青石巷", description.Text);
    }

    [Fact]
    public async Task OpeningOnePanelClosesTheOtherAndReadingModeHidesBoth()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        await fixture.Structure.CreateAsync(workId, WorkDomains.PlaceKey, null, null, Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        viewModel.IsReading = false;

        viewModel.WriteCommand.Execute(Field(viewModel, "OneLineSummary"));

        Assert.True(viewModel.IsWriting);

        viewModel.PickCommand.Execute(Field(viewModel, "Characters"));

        Assert.True(viewModel.IsPicking);
        Assert.False(viewModel.IsWriting);

        viewModel.WriteCommand.Execute(Field(viewModel, "OneLineSummary"));

        Assert.True(viewModel.IsWriting);
        Assert.False(viewModel.IsPicking);
        Assert.True(viewModel.ShowPanel);

        viewModel.IsReading = true;
        viewModel.RefreshMode();

        Assert.False(viewModel.ShowPanel);
        Assert.False(viewModel.IsWriting);
        Assert.False(viewModel.IsPicking);
    }

    [Fact]
    public async Task TheWritingPanelTurnsDownShortFieldsAndTheOnesItCannotEdit()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.CharacterKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.CharacterKey, entryId, "林昭", Token);

        viewModel.IsReading = false;

        SheetField gender = Field(viewModel, "Gender");

        Assert.True(gender.SingleLine);
        Assert.False(gender.IsReadOnly);

        viewModel.WriteCommand.Execute(gender);

        Assert.False(viewModel.IsWriting);

        viewModel.IsReading = true;
        viewModel.RefreshMode();

        viewModel.WriteCommand.Execute(Field(viewModel, "Appearance"));

        Assert.False(viewModel.IsWriting);
    }

    [Fact]
    public async Task AReadOnlySheetNeverOpensTheWritingPanel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenReadOnlyAsync(work.Id, WorkDomains.CharacterKey, "主角", Token);

        viewModel.WriteCommand.Execute(Field(viewModel, "Appearance"));

        Assert.False(viewModel.IsWriting);
        Assert.False(viewModel.ShowPanel);
    }

    [Fact]
    public async Task TheCandidateSearchGoesThroughTheSharedPagedView()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        WorkIndexEntry kept = (await fixture.Structure.CreateAsync(workId, WorkDomains.PlaceKey, null, null, Token))!;
        WorkIndexEntry other = (await fixture.Structure.CreateAsync(workId, WorkDomains.PlaceKey, null, null, Token))!;

        await fixture.Structure.RenameAsync(workId, WorkDomains.PlaceKey, kept.Id, "青石巷", Token);
        await fixture.Structure.RenameAsync(workId, WorkDomains.PlaceKey, other.Id, "断魂崖", Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        viewModel.PickCommand.Execute(Field(viewModel, "Place"));

        Assert.Equal(2, viewModel.Candidates.Total);

        viewModel.Candidates.Filter = "青石";

        Assert.Equal("青石巷", Assert.Single(viewModel.Candidates.Page).Title);
    }

    [Fact]
    public async Task AnEntryThatIsGoneSaysSoInsteadOfWritingAnything()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, "Place-9999", "不存在的地点", Token);

        Field(viewModel, "Description").Text = "写不进去";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.StatusEntryLost, viewModel.Status);
        Assert.True(viewModel.IsDirty);
    }

    [Fact]
    public async Task FlushingWritesTheSameThingSaveDoesAndDoesNothingWhenNothingChanged()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Assert.False(viewModel.Flush());

        Field(viewModel, "Description").Text = "雨后的青石巷";

        Assert.True(viewModel.Flush());
        Assert.False(viewModel.IsDirty);
        Assert.False(viewModel.Flush());

        IReadOnlyDictionary<string, JsonElement> stored = await fixture.Entries.ReadAsync(
            workId,
            WorkDomains.PlaceKey,
            entryId,
            Token);

        Assert.Equal("雨后的青石巷", stored["Description"].GetString());
    }

    [Fact]
    public async Task FlushingAnEntryThatIsGoneSaysSoAndLeavesNoFileBehind()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, "Place-9999", "不存在的地点", Token);

        Field(viewModel, "Description").Text = "写不进去";

        Assert.False(viewModel.Flush());
        Assert.True(viewModel.IsDirty);
        Assert.Equal(WorksText.StatusEntryLost, viewModel.Status);
        Assert.False(File.Exists(fixture.Layout.EntryFile(workId, WorkDomains.PlaceKey, "Place-9999")));
    }

    [Fact]
    public async Task ADiskThatRefusesTheWriteIsReportedInsteadOfThrown()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        RecordingLogger<WorkEntries> log = new();
        CountingJsonStore refused = new() { FailWrites = true };
        WorkEntries refusing = new(
            fixture.Storage,
            refused,
            fixture.GenreLink,
            new WorkReciprocity(fixture.Storage, refused, new RecordingLogger<WorkReciprocity>()),
            fixture.Scale,
            fixture.Positions,
            log);

        SheetViewModel viewModel = new(
            refusing,
            fixture.Revisions,
            fixture.Storage,
            fixture.Scope,
            fixture.Clock,
            new SheetMode(),
            new RecordingLogger<SheetViewModel>());

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Field(viewModel, "Description").Text = "磁盘满了";

        Assert.False(viewModel.Flush());
        Assert.False(await viewModel.FlushAsync(true, Token));
        Assert.True(viewModel.IsDirty);
        Assert.Equal(WorksText.StatusEntryLost, viewModel.Status);
        Assert.NotEmpty(log.Messages);
    }

    [Fact]
    public async Task ARetiringWorkRejectsBothSheetSavePathsWithoutSettlingTheDraft()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);
        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Field(viewModel, "Description").Text = "退役期间不能写入";
        fixture.Scope.Retire(workId);

        Assert.False(viewModel.Flush());
        Assert.False(await viewModel.FlushAsync(true, Token));
        Assert.True(viewModel.IsDirty);
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);

        IReadOnlyDictionary<string, JsonElement> saved = await fixture.Entries.ReadAsync(
            workId,
            WorkDomains.PlaceKey,
            entryId,
            Token);

        Assert.DoesNotContain("Description", saved.Keys);
    }

    [Fact]
    public async Task TheIdleFlushWaitsForThePauseAndTheForcedOneDoesNot()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Field(viewModel, "Description").Text = "刚敲完还没停手";

        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
        Assert.False(await viewModel.FlushAsync(false, Token));
        Assert.True(viewModel.IsDirty);

        fixture.Clock.Advance(TimeSpan.FromSeconds(SheetViewModel.IdleSeconds));

        Assert.True(await viewModel.FlushAsync(false, Token));
        Assert.False(viewModel.IsDirty);
        Assert.Equal(FormText.StatusSaved, viewModel.Status);

        Assert.Equal(
            "刚敲完还没停手",
            fixture.Entries.Read(workId, WorkDomains.PlaceKey, entryId)["Description"].GetString());
    }

    [Fact]
    public async Task AStoredReferenceComesBackAsTheTargetTitleInsteadOfItsId()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(workId, WorkDomains.PlaceKey, place.Id, "青石巷", Token);

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.PlotKey,
            entryId,
            Fields("Place", place.Id),
            null,
            null,
            Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        SheetLink link = Assert.Single(Field(viewModel, "Place").Links);

        Assert.Equal(place.Id, link.EntryId);
        Assert.Equal("青石巷", link.Title);
    }

    [Fact]
    public async Task ASingleReferenceOffersAClearRowAndEveryCandidateWithTheStoredOnePreselected()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(workId, WorkDomains.PlaceKey, place.Id, "青石巷", Token);

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.PlotKey,
            entryId,
            Fields("Place", place.Id),
            null,
            null,
            Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        SheetField spot = Field(viewModel, "Place");

        Assert.Equal(2, spot.Options.Count);
        Assert.Contains(spot.Options, option => option.EntryId.Length == 0);
        Assert.Equal(place.Id, spot.Selected?.EntryId);
        Assert.False(viewModel.IsDirty);
    }

    [Fact]
    public async Task PickingACandidateFromTheDropdownStoresThatReference()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        SheetField spot = Field(viewModel, "Place");

        Assert.Equal(string.Empty, spot.Selected?.EntryId);

        spot.Selected = spot.Options.Single(option => option.EntryId == place.Id);

        Assert.True(viewModel.IsDirty);
        Assert.Equal(place.Id, Assert.Single(spot.Links).EntryId);

        await viewModel.SaveCommand.ExecuteAsync(null);

        IReadOnlyDictionary<string, JsonElement> stored = await fixture.Entries.ReadAsync(
            workId,
            WorkDomains.PlotKey,
            entryId,
            Token);

        Assert.Equal(place.Id, stored["Place"].GetString());
    }

    [Fact]
    public async Task ClearingASingleReferenceFromTheDropdownEmptiesItOnDisk()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.PlotKey,
            entryId,
            Fields("Place", place.Id),
            null,
            null,
            Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        SheetField spot = Field(viewModel, "Place");

        spot.Selected = spot.Options.Single(option => option.EntryId.Length == 0);

        Assert.True(viewModel.IsDirty);
        Assert.Empty(spot.Links);

        await viewModel.SaveCommand.ExecuteAsync(null);

        IReadOnlyDictionary<string, JsonElement> stored = await fixture.Entries.ReadAsync(
            workId,
            WorkDomains.PlotKey,
            entryId,
            Token);

        Assert.Equal(string.Empty, stored["Place"].GetString());
    }

    [Fact]
    public async Task OpeningAnEntryWarmsTheDomainsItReferencesSoPickingTouchesNoDisk()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlotKey);

        await fixture.Structure.CreateAsync(workId, WorkDomains.PlaceKey, null, null, Token);

        fixture.Storage.Forget();

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlotKey, entryId, "血色黎明", Token);

        int reads = fixture.Store.Reads.Count;

        viewModel.PickCommand.Execute(Field(viewModel, "Place"));

        Assert.Equal(reads, fixture.Store.Reads.Count);
        Assert.Single(viewModel.Candidates.All);
    }

    [Fact]
    public async Task OpeningReadOnlyLaysOutEveryFieldEmptyAndRefusesEdits()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenReadOnlyAsync(work.Id, WorkDomains.CharacterKey, "主角", Token);

        Assert.True(viewModel.IsReadOnly);
        Assert.False(viewModel.IsEditable);
        Assert.Equal(
            WorkFields.For(WorkDomains.CharacterKey).Select(row => row.GroupName).Distinct().Count(),
            viewModel.Sections.Count);
        Assert.All(
            viewModel.Sections.SelectMany(section => section.Fields),
            field => Assert.True(field.IsReadOnly));

        SheetField appearance = Field(viewModel, "Appearance");

        Assert.Empty(appearance.Text);

        appearance.Text = "改不动";

        Assert.False(viewModel.IsDirty);
        Assert.False(viewModel.Flush());
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheSaveStatusRidesAlongTheSectionHoldingTheFieldBeingEdited()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        SheetField spot = Field(viewModel, "Description");
        SheetSection owner = viewModel.Sections.Single(section => section.Holds(spot));

        Assert.Empty(owner.Status);

        spot.Text = "雨后的青石巷";

        Assert.Equal(FormText.StatusUnsaved, owner.Status);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(FormText.StatusSaved, owner.Status);
    }

    [Fact]
    public async Task TheStatusLeavesTheOldSectionAndFollowsTheNewOne()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        SheetField first = Field(viewModel, "Description");
        SheetField second = Field(viewModel, "Significance");

        SheetSection firstOwner = viewModel.Sections.Single(section => section.Holds(first));
        SheetSection secondOwner = viewModel.Sections.Single(section => section.Holds(second));

        Assert.NotSame(firstOwner, secondOwner);

        first.Text = "旧巷";

        Assert.NotEmpty(firstOwner.Status);

        second.Text = "一条巷子";

        Assert.Empty(firstOwner.Status);
        Assert.Equal(FormText.StatusUnsaved, secondOwner.Status);
    }

    [Fact]
    public async Task ACellInsideATableReportsItsStatusOnTheSectionThatOwnsTheTable()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        SheetField table = Field(viewModel, "Environment");
        SheetSection owner = viewModel.Sections.Single(section => section.Holds(table));

        table.AddRowCommand.Execute(null);

        SheetField cell = table.Rows[^1].Fields[0];

        Assert.True(owner.Holds(cell));

        cell.Text = "夜雨";

        Assert.Equal(FormText.StatusUnsaved, owner.Status);
        Assert.All(
            viewModel.Sections.Where(section => !ReferenceEquals(section, owner)),
            section => Assert.Empty(section.Status));
    }

    [Fact]
    public async Task AnEntryOpensInReadingModeUntilYouSwitchToEditing()
    {
        using WorksFixture fixture = new();

        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "无名之地", Token);

        Assert.True(viewModel.IsReading);
        Assert.True(viewModel.ShowReader);
        Assert.False(viewModel.ShowEditor);
        Assert.Equal(WorksText.MenuEditing, viewModel.ModeToggle);
        Assert.Equal(string.Empty, viewModel.SaveNotice);

        viewModel.IsReading = false;

        Assert.True(viewModel.ShowEditor);
        Assert.False(viewModel.ShowReader);
        Assert.Equal(WorksText.MenuReading, viewModel.ModeToggle);
    }

    [Fact]
    public async Task EditingAnUpstreamSheetMarksTheReferringDownstreamForReview()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string characterCategory = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;
        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            characterCategory,
            Token))!;

        string factionCategory = WorkCategories.Fixed(WorkDomains.FactionKey)[0].Key;
        WorkIndexEntry faction = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.FactionKey,
            null,
            factionCategory,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.FactionKey,
            faction.Id,
            new System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>(System.StringComparer.Ordinal)
            {
                ["Leader"] = WorkPlaceholders.Word(character.Id)
            },
            null,
            factionCategory,
            Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(work.Id, WorkDomains.CharacterKey, character.Id, "林昭", Token);

        Field(viewModel, "Appearance").Text = "改了外貌";

        Assert.True(await viewModel.FlushAsync(true, Token));

        Assert.True(fixture.Storage.Entries(work.Id, WorkDomains.FactionKey).Single().Shaky);
        Assert.Contains(fixture.Revisions.Pending(work.Id), stale => stale.EntryId == faction.Id);
    }

    [Fact]
    public async Task SavingWhileARefreshIsReadingDoesNotLoseTheLocalEdit()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;
        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(work.Id, WorkDomains.CharacterKey, entry.Id, entry.Title, Token);

        string entryPath = fixture.Layout.EntryFile(work.Id, WorkDomains.CharacterKey, entry.Id);
        using ManualResetEventSlim read = new();
        using ManualResetEventSlim release = new();
        int first = 1;

        fixture.Store.AfterRead = path =>
        {
            if (path == entryPath && Interlocked.Exchange(ref first, 0) == 1)
            {
                read.Set();
                release.Wait(Token);
            }
        };

        Task refreshing = viewModel.RefreshAsync(Token);
        await Task.Run(() => read.Wait(Token), Token);

        try
        {
            Field(viewModel, "Appearance").Text = "刷新期间的本地修改";

            Assert.True(viewModel.Flush());
        }
        finally
        {
            release.Set();
        }

        await refreshing;

        Assert.Equal("刷新期间的本地修改", Field(viewModel, "Appearance").Text);
        Assert.False(viewModel.IsDirty);
        Assert.Equal(
            "刷新期间的本地修改",
            fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, entry.Id)["Appearance"].GetString());
    }

    [Fact]
    public async Task ARefreshWaitsForAnUnsavedEditAndThenLoadsTheLatestMergedContent()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Origin"] = WorkPlaceholders.Word("旧来历")
            },
            token: Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(work.Id, WorkDomains.CharacterKey, entry.Id, entry.Title, Token);
        Field(viewModel, "Appearance").Text = "本地未保存外貌";

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Origin"] = WorkPlaceholders.Word("Agent更新的来历")
            },
            token: Token);

        await viewModel.RefreshAsync(Token);

        Assert.Equal("本地未保存外貌", Field(viewModel, "Appearance").Text);
        Assert.Equal("旧来历", Field(viewModel, "Origin").Text);
        Assert.True(viewModel.IsDirty);

        Assert.True(await viewModel.FlushAsync(true, Token));

        Assert.Equal("本地未保存外貌", Field(viewModel, "Appearance").Text);
        Assert.Equal("Agent更新的来历", Field(viewModel, "Origin").Text);
    }

    [Fact]
    public async Task AnOpenTabKeepsARelationWrittenElsewhereWhileItWasOpen()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string yang = await Named(fixture, work.Id, "杨间");
        string zhou = await Named(fixture, work.Id, "周正");

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(work.Id, WorkDomains.CharacterKey, yang, "杨间", Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            yang,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Relations"] = Related((zhou, "周正教他规矩"))
            },
            token: Token);

        Field(viewModel, "Appearance").Text = "这一页改的外貌";

        Assert.True(await viewModel.FlushAsync(true, Token));

        IReadOnlyDictionary<string, JsonElement> fields = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang);
        JsonElement row = Assert.Single(fields["Relations"].EnumerateArray());

        Assert.Equal("这一页改的外貌", fields["Appearance"].GetString());
        Assert.Equal(zhou, row.GetProperty("Target").GetString());
        Assert.Equal("周正教他规矩", row.GetProperty("Note").GetString());
    }

    [Fact]
    public async Task RemovingARelationRowInTheTabRemovesItFromTheOtherSide()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string yang = await Named(fixture, work.Id, "杨间");
        string zhou = await Named(fixture, work.Id, "周正");

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            yang,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Relations"] = Related((zhou, "周正教他规矩"))
            },
            token: Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(work.Id, WorkDomains.CharacterKey, yang, "杨间", Token);

        SheetField relations = Field(viewModel, "Relations");

        relations.RemoveRowCommand.Execute(Assert.Single(relations.Rows));

        Assert.True(await viewModel.FlushAsync(true, Token));

        Assert.Empty(fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang)["Relations"].EnumerateArray());
        Assert.Empty(fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, zhou)["Relations"].EnumerateArray());
    }

    private static async Task<string> Named(WorksFixture fixture, string workId, string title)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.CharacterKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            title,
            token: Token);

        return entry.Id;
    }

    private static JsonElement Related(params (string Target, string Note)[] rows)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach ((string target, string note) in rows)
            {
                writer.WriteStartObject();
                writer.WriteString("Target", target);
                writer.WriteString("Type", "师徒");
                writer.WriteString("Emotion", string.Empty);
                writer.WriteString("Note", note);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    [Fact]
    public async Task DownstreamMarkingRunsOffTheUiThreadAndKeepsTheWorkHeldUntilItFinishes()
    {
        using WorksFixture fixture = new();
        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);
        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(workId, WorkDomains.PlotKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(workId, WorkDomains.PlotKey, plot.Id, Fields("Place", entryId), token: Token);

        using ManualResetEventSlim release = new();
        TaskCompletionSource<int> entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string watched = fixture.Layout.EntryFile(workId, WorkDomains.PlotKey, plot.Id);

        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            SheetViewModel viewModel = Create(fixture);

            await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "山门", Token);

            int ui = Environment.CurrentManagedThreadId;
            fixture.Store.AfterRead = path =>
            {
                if (path == watched)
                {
                    entered.TrySetResult(Environment.CurrentManagedThreadId);
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "引用遍历未获释放");
                }
            };

            Task<bool>? saving = null;

            try
            {
                Field(viewModel, "Description").Text = "保存后的山门";
                saving = viewModel.FlushAsync(true, Token);

                int producer = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

                Assert.NotEqual(ui, producer);
                Assert.Equal(FormText.StatusSaved, viewModel.Status);
                Assert.False(viewModel.IsDirty);
                Assert.False(saving.IsCompleted);
                Assert.True(fixture.Scope.Holds(workId));
                Assert.False(fixture.Scope.TryRetire(workId));
            }
            finally
            {
                release.Set();

                if (saving is not null)
                {
                    await saving;
                }

                fixture.Store.AfterRead = null;
            }

            viewModel.CompleteRevisions();

            Assert.False(fixture.Scope.Holds(workId));
            Assert.True(fixture.Storage.Entries(workId, WorkDomains.PlotKey).Single().Shaky);
        });
    }

    [Fact]
    public async Task AFailedDownstreamMarkKeepsTheEntrySavedAndSavingAgainRetriesOnlyTheMark()
    {
        using WorksFixture fixture = new();
        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);
        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(workId, WorkDomains.PlotKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(workId, WorkDomains.PlotKey, plot.Id, Fields("Place", entryId), token: Token);

        SheetViewModel viewModel = Create(fixture);

        await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "山门", Token);

        string watched = fixture.Layout.EntryFile(workId, WorkDomains.PlotKey, plot.Id);
        fixture.Store.AfterRead = path =>
        {
            if (path == watched)
            {
                fixture.Store.FailWrites = true;
            }
        };

        try
        {
            Field(viewModel, "Description").Text = "正文已经保存";

            Assert.True(await viewModel.FlushAsync(true, Token));
            Assert.False(viewModel.IsDirty);
            Assert.Equal(WorksText.StatusEntryRevisionsFailed, viewModel.Status);
            Assert.True(viewModel.SaveCommand.CanExecute(null));
        }
        finally
        {
            fixture.Store.AfterRead = null;
            fixture.Store.FailWrites = false;
        }

        fixture.Store.Writes.Clear();

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(FormText.StatusSaved, viewModel.Status);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(fixture.Layout.DomainIndexFile(workId, WorkDomains.PlotKey), Assert.Single(fixture.Store.Writes));
    }

    [Fact]
    public async Task ClosingDuringTheEntryWriteWaitsForTheWriteAndItsDownstreamMarkWithoutUiContinuations()
    {
        using WorksFixture fixture = new();
        (string workId, string entryId) = await SeedAsync(fixture, WorkDomains.PlaceKey);
        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(workId, WorkDomains.PlotKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(workId, WorkDomains.PlotKey, plot.Id, Fields("Place", entryId), token: Token);

        using ManualResetEventSlim release = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string watched = fixture.Layout.EntryFile(workId, WorkDomains.PlaceKey, entryId);

        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            SheetViewModel viewModel = Create(fixture);

            await viewModel.OpenAsync(workId, WorkDomains.PlaceKey, entryId, "山门", Token);

            fixture.Store.AfterWrite = path =>
            {
                if (path == watched && entered.TrySetResult())
                {
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "条目写入未获释放");
                }
            };

            Task<bool>? saving = null;

            try
            {
                Field(viewModel, "Description").Text = "关闭前的草稿";
                saving = viewModel.FlushAsync(true, Token);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

                Field(viewModel, "Description").Text = "保存途中又改了一句";
                release.Set();
                viewModel.Flush();

                Assert.True(fixture.Storage.Entries(workId, WorkDomains.PlotKey).Single().Shaky);
                Assert.Equal("保存途中又改了一句", fixture.Entries.Read(workId, WorkDomains.PlaceKey, entryId)["Description"].GetString());
                Assert.False(viewModel.IsDirty);
            }
            finally
            {
                release.Set();

                if (saving is not null)
                {
                    await saving;
                }

                fixture.Store.AfterWrite = null;
            }
        });
    }

    private static SheetViewModel Create(WorksFixture fixture)
    {
        return new SheetViewModel(
            fixture.Entries,
            fixture.Revisions,
            fixture.Storage,
            fixture.Scope,
            fixture.Clock,
            new SheetMode(),
            new RecordingLogger<SheetViewModel>());
    }

    private static SheetField Field(SheetViewModel viewModel, string key)
    {
        return Assert.Single(
            viewModel.Sections.SelectMany(section => section.Fields),
            field => field.Key == key);
    }

    private static Dictionary<string, JsonElement> Fields(string key, string value)
    {
        return new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [key] = WorkPlaceholders.Word(value)
        };
    }

    private static async Task<(string WorkId, string EntryId)> SeedAsync(WorksFixture fixture, string domainKey)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(work.Id, domainKey, null, null, Token))!;

        return (work.Id, entry.Id);
    }
}
