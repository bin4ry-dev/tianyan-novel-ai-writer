using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class ConversationGatesTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    private readonly StubPromptCatalog _prompts = new() { Words = 3000 };

    private readonly List<string> _reported = [];

    public ConversationGatesTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍生成参数面板测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private WorkWordGateStore Store(IJsonStore? json = null)
    {
        return new WorkWordGateStore(_paths, json ?? new JsonStore());
    }

    private ConversationGates Panel(WorkWordGateStore store)
    {
        return new ConversationGates(store, _prompts, NullLogger.Instance, _reported.Add);
    }

    [Fact]
    public void OpeningThePanelShowsTheNumbersTheStoreAlreadyHolds()
    {
        WorkWordGateStore store = Store();

        store.Save(new WorkWordGates
        {
            ProseFloor = 70,
            ProseCeiling = 130,
            PolishFloor = 96,
            PolishCeiling = 104
        });

        ConversationGates panel = Panel(store);

        Assert.Equal("70", panel.ProseFloor);
        Assert.Equal("130", panel.ProseCeiling);
        Assert.Equal("96", panel.PolishFloor);
        Assert.Equal("104", panel.PolishCeiling);
        Assert.Equal(string.Empty, panel.Validation);
    }

    [Fact]
    public void TheHeaderStaysEmptyUntilThePanelOpensSoBuildingThePanelReadsNoPrompt()
    {
        ConversationGates panel = Panel(Store());

        Assert.Equal(string.Empty, panel.ProseRange);
        Assert.Equal(string.Empty, panel.PolishRange);

        panel.IsOpen = true;

        Assert.Equal(ChatText.SummaryGateProse("3000", "1860", "4140"), panel.ProseRange);
        Assert.Equal(
            ChatText.SummaryGatePolish(
                WorkLedgerThresholds.PolishFloorPercent,
                WorkLedgerThresholds.PolishCeilingPercent),
            panel.PolishRange);
    }

    [Fact]
    public void ThePolishEndsAreTwoNumbersTheAuthorSetsApartNotOneMirroredAroundTheSource()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.PolishFloor = "95";
        panel.PolishCeiling = "115";
        panel.IsOpen = false;

        Assert.Equal(95, store.Current.PolishFloor);
        Assert.Equal(115, store.Current.PolishCeiling);
        Assert.Equal(2850, store.Current.PolishWordFloor(3000));
        Assert.Equal(3450, store.Current.PolishWordCeiling(3000));
    }

    [Fact]
    public void APolishFloorAboveItsCeilingIsRefusedTheSameWayTheProseOneIs()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.PolishFloor = "150";

        Assert.Equal(ChatText.ValidationGateOrder, panel.Validation);

        panel.IsOpen = false;

        Assert.Equal(0, store.Revision);
        Assert.Equal(WorkLedgerThresholds.PolishFloorPercent, store.Current.PolishFloor);
    }

    [Fact]
    public void AGenreWithoutATargetSaysSoInTheHeader()
    {
        _prompts.Words = 0;

        ConversationGates panel = Panel(Store());

        panel.IsOpen = true;

        Assert.Equal(ChatText.NoneGateTarget, panel.ProseRange);
    }

    [Fact]
    public void AnEditedGenreTargetReachesTheHeaderTheNextTimeThePanelIsOpened()
    {
        ConversationGates panel = Panel(Store());

        panel.IsOpen = true;

        Assert.Equal(ChatText.SummaryGateProse("3000", "1860", "4140"), panel.ProseRange);

        panel.IsOpen = false;
        _prompts.Words = 2000;
        panel.IsOpen = true;

        Assert.Equal(ChatText.SummaryGateProse("2000", "1240", "2760"), panel.ProseRange);
    }

    [Fact]
    public void TurningTheProseSwitchOffAndBackOnGivesThePolishSwitchBackTheWayItWas()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.ProseChecked = false;

        Assert.False(store.Current.ProseChecked);
        Assert.True(store.Current.PolishChecked);
        Assert.False(store.Current.PolishGated);

        panel.ProseChecked = true;

        Assert.True(panel.PolishChecked);
        Assert.True(store.Current.PolishGated);
    }

    [Fact]
    public void APolishSwitchTheAuthorClosedHimselfStaysClosedAcrossTheProseSwitch()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.PolishChecked = false;
        panel.ProseChecked = false;
        panel.ProseChecked = true;

        Assert.False(panel.PolishChecked);
        Assert.False(store.Current.PolishChecked);
        Assert.False(store.Current.PolishGated);
    }

    [Fact]
    public void AFlippedSwitchLandsAtOnceWithoutWaitingForThePanelToClose()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.PolishChecked = false;

        Assert.False(store.Current.PolishChecked);
        Assert.Equal(1, store.Revision);
    }

    [Fact]
    public void AHalfTypedNumberNeverReachesTheStoreOnlyTheFinishedOneDoesWhenThePanelCloses()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.ProseFloor = "7";
        panel.ProseFloor = "70";

        Assert.Equal(0, store.Revision);
        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, store.Current.ProseFloor);

        panel.IsOpen = false;

        Assert.Equal(1, store.Revision);
        Assert.Equal(70, store.Current.ProseFloor);
    }

    [Fact]
    public void ClosingThePanelWithNothingChangedLeavesTheStoreAlone()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.IsOpen = false;

        Assert.Equal(0, store.Revision);
    }

    [Fact]
    public void TheHeaderPreviewsTheTypedRangeBeforeAnythingIsSaved()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.ProseFloor = "50";

        Assert.Equal(ChatText.SummaryGateProse("3000", "1500", "4140"), panel.ProseRange);
        Assert.Equal(0, store.Revision);
    }

    [Fact]
    public void GarbageInThePercentBoxIsRefusedAndClosingWritesNothingBehindIt()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.ProseFloor = "abc";

        Assert.Equal(
            ChatText.ValidationGateRange(WorkWordGates.MinimumPercent, WorkWordGates.MaximumPercent),
            panel.Validation);

        panel.IsOpen = false;

        Assert.Equal(0, store.Revision);
        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, store.Current.ProseFloor);
    }

    [Fact]
    public void AFloorAboveTheCeilingIsRefusedWithItsOwnWordsRatherThanBeingSilentlySwapped()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.ProseFloor = "200";

        Assert.Equal(ChatText.ValidationGateOrder, panel.Validation);

        panel.IsOpen = false;

        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, store.Current.ProseFloor);
    }

    [Fact]
    public void ReopeningThePanelAfterRefusedTypingShowsTheStoredNumbersNotTheRefusedOnes()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.ProseFloor = "abc";
        panel.IsOpen = false;
        panel.IsOpen = true;

        Assert.Equal(string.Empty, panel.Validation);
        Assert.Equal(
            WorkLedgerThresholds.WordCountFloorPercent.ToString(System.Globalization.CultureInfo.InvariantCulture),
            panel.ProseFloor);
    }

    [Fact]
    public void AFlippedSwitchStillLandsWhileABoxHoldsRefusedText()
    {
        WorkWordGateStore store = Store();

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.ProseFloor = "abc";
        panel.PolishChecked = false;

        Assert.False(store.Current.PolishChecked);
        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, store.Current.ProseFloor);
    }

    [Fact]
    public void WhenTheStoreCannotWriteTheOldGatesStayInForceAndThePageIsTold()
    {
        WorkWordGateStore store = Store(new RefusingJsonStore());

        ConversationGates panel = Panel(store);

        panel.IsOpen = true;
        panel.PolishChecked = false;

        Assert.True(store.Current.PolishChecked);
        Assert.True(panel.PolishChecked);
        Assert.Equal(0, store.Revision);
        Assert.Equal(ChatText.StatusGateSaveFailed, panel.Validation);
        Assert.Equal([ChatText.StatusGateSaveFailed], _reported);

        panel.ProseFloor = "50";
        panel.IsOpen = false;

        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, store.Current.ProseFloor);
        Assert.Equal(2, _reported.Count);
    }

    private sealed class RefusingJsonStore : IJsonStore
    {
        public T? Read<T>(string filePath, JsonTypeInfo<T> typeInfo) where T : class
        {
            return null;
        }

        public void Write<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class
        {
            throw new IOException("磁盘拒写");
        }

        public void Delete(string filePath)
        {
        }
    }
}
