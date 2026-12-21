using System;
using System.IO;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksWordGatesTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    private readonly JsonStore _store;

    public WorksWordGatesTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍生成参数测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
        _store = new JsonStore();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void AFreshStoreHandsBackTheSameNumbersTheConstantsFileAlwaysHeld()
    {
        WorkWordGateStore store = new(_paths, _store);
        WorkWordGates gates = store.Current;

        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, gates.ProseFloor);
        Assert.Equal(WorkLedgerThresholds.WordCountCeilingPercent, gates.ProseCeiling);
        Assert.Equal(WorkLedgerThresholds.PolishFloorPercent, gates.PolishFloor);
        Assert.Equal(WorkLedgerThresholds.PolishCeilingPercent, gates.PolishCeiling);

        Assert.True(gates.ProseChecked);
        Assert.True(gates.PolishChecked);
        Assert.True(gates.PolishGated);
    }

    [Fact]
    public void TheDefaultGatesComputeTheBoundsTheOldConstantsComputed()
    {
        WorkWordGates gates = WorkWordGates.Default;

        Assert.Equal(WorkLedgerThresholds.WordFloor(3000), gates.Floor(3000));
        Assert.Equal(WorkLedgerThresholds.WordCeiling(3000), gates.Ceiling(3000));
        Assert.Equal(WorkLedgerThresholds.PolishWordFloor(3000), gates.PolishWordFloor(3000));
        Assert.Equal(WorkLedgerThresholds.PolishWordCeiling(3000), gates.PolishWordCeiling(3000));
    }

    [Fact]
    public void ASavedGateSurvivesTheNextStoreAndBumpsTheRevision()
    {
        WorkWordGateStore store = new(_paths, _store);

        Assert.Equal(0, store.Revision);

        store.Save(new WorkWordGates
        {
            ProseFloor = 80,
            ProseCeiling = 120,
            PolishFloor = 97,
            PolishCeiling = 103,
            ProseChecked = true,
            PolishChecked = false
        });

        Assert.Equal(1, store.Revision);

        WorkWordGates reopened = new WorkWordGateStore(_paths, _store).Current;

        Assert.Equal(80, reopened.ProseFloor);
        Assert.Equal(120, reopened.ProseCeiling);
        Assert.Equal(97, reopened.PolishFloor);
        Assert.Equal(103, reopened.PolishCeiling);
        Assert.True(reopened.ProseChecked);
        Assert.False(reopened.PolishChecked);
        Assert.False(reopened.PolishGated);
    }

    [Fact]
    public void AFlippedPairIsPutBackInOrderAndOutOfRangeNumbersAreClamped()
    {
        WorkWordGates straightened = new WorkWordGates
        {
            ProseFloor = 150,
            ProseCeiling = 90,
            PolishFloor = 120,
            PolishCeiling = 95
        }.Normalized();

        Assert.Equal(90, straightened.ProseFloor);
        Assert.Equal(150, straightened.ProseCeiling);
        Assert.Equal(95, straightened.PolishFloor);
        Assert.Equal(120, straightened.PolishCeiling);

        WorkWordGates clamped = new WorkWordGates
        {
            ProseFloor = 0,
            ProseCeiling = 9000,
            PolishFloor = 0,
            PolishCeiling = 9000
        }.Normalized();

        Assert.Equal(WorkWordGates.MinimumPercent, clamped.ProseFloor);
        Assert.Equal(WorkWordGates.MaximumPercent, clamped.ProseCeiling);
        Assert.Equal(WorkWordGates.MinimumPercent, clamped.PolishFloor);
        Assert.Equal(WorkWordGates.MaximumPercent, clamped.PolishCeiling);
    }

    [Fact]
    public void ThePolishEndsCanSitUnevenlyAroundTheSourceInsteadOfMirroringIt()
    {
        WorkWordGates uneven = new WorkWordGates { PolishFloor = 95, PolishCeiling = 120 }.Normalized();

        Assert.Equal(95, uneven.PolishFloor);
        Assert.Equal(120, uneven.PolishCeiling);
        Assert.Equal(2850, uneven.PolishWordFloor(3000));
        Assert.Equal(3600, uneven.PolishWordCeiling(3000));
    }

    [Fact]
    public void ClosingTheProseGateClosesThePolishGateWithIt()
    {
        WorkWordGates shut = new() { ProseChecked = false, PolishChecked = true };

        Assert.False(shut.PolishGated);

        WorkWordGates open = new() { ProseChecked = true, PolishChecked = true };

        Assert.True(open.PolishGated);
    }

    [Fact]
    public void ResetPutsTheStoreBackOnTheConstantsFileNumbers()
    {
        WorkWordGateStore store = new(_paths, _store);

        store.Save(new WorkWordGates
        {
            ProseFloor = 70,
            ProseCeiling = 130,
            PolishFloor = 98,
            PolishCeiling = 102
        });

        store.Reset();

        Assert.Equal(WorkLedgerThresholds.WordCountFloorPercent, store.Current.ProseFloor);
        Assert.Equal(WorkLedgerThresholds.WordCountCeilingPercent, store.Current.ProseCeiling);
        Assert.Equal(WorkLedgerThresholds.PolishFloorPercent, store.Current.PolishFloor);
        Assert.Equal(WorkLedgerThresholds.PolishCeilingPercent, store.Current.PolishCeiling);
    }

    [Fact]
    public void TheGateFileLandsInTheWorksSettingsZone()
    {
        WorkWordGateStore store = new(_paths, _store);

        Assert.Equal(
            _paths.GetFeaturePath(StorageLayer.Modules, WorkLayout.FeaturePath, StorageZone.Settings),
            store.DirectoryPath);

        Assert.Equal(WorkWordGateStore.FileName, Path.GetFileName(store.FilePath));
    }
}
