using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkWordGates))]
internal sealed partial class WorkWordGateJson : JsonSerializerContext
{
}

public sealed record WorkWordGates
{
    public const int MinimumPercent = 1;

    public const int MaximumPercent = 500;

    public static WorkWordGates Default { get; } = new();

    public bool ProseChecked { get; init; } = true;

    public bool PolishChecked { get; init; } = true;

    public int ProseFloor { get; init; } = WorkLedgerThresholds.WordCountFloorPercent;

    public int ProseCeiling { get; init; } = WorkLedgerThresholds.WordCountCeilingPercent;

    public int PolishFloor { get; init; } = WorkLedgerThresholds.PolishFloorPercent;

    public int PolishCeiling { get; init; } = WorkLedgerThresholds.PolishCeilingPercent;

    public bool PolishGated => ProseChecked && PolishChecked;

    public int Floor(int target)
    {
        return WorkLedgerThresholds.Bound(target, ProseFloor);
    }

    public int Ceiling(int target)
    {
        return WorkLedgerThresholds.Bound(target, ProseCeiling);
    }

    public int PolishWordFloor(int original)
    {
        return WorkLedgerThresholds.Bound(original, PolishFloor);
    }

    public int PolishWordCeiling(int original)
    {
        return WorkLedgerThresholds.Bound(original, PolishCeiling);
    }

    public WorkWordGates Normalized()
    {
        (int proseFloor, int proseCeiling) = Ordered(ProseFloor, ProseCeiling);
        (int polishFloor, int polishCeiling) = Ordered(PolishFloor, PolishCeiling);

        return new WorkWordGates
        {
            ProseChecked = ProseChecked,
            PolishChecked = PolishChecked,
            ProseFloor = proseFloor,
            ProseCeiling = proseCeiling,
            PolishFloor = polishFloor,
            PolishCeiling = polishCeiling
        };
    }

    private static (int Floor, int Ceiling) Ordered(int floor, int ceiling)
    {
        int bottom = Clamp(floor, MinimumPercent, MaximumPercent);
        int top = Clamp(ceiling, MinimumPercent, MaximumPercent);

        return bottom > top ? (top, bottom) : (bottom, top);
    }

    private static int Clamp(int value, int lowest, int highest)
    {
        return value < lowest ? lowest : value > highest ? highest : value;
    }
}

public sealed class WorkWordGateStore
{
    public const string FileName = "生成参数.json";

    private static readonly JsonTypeInfo<WorkWordGates> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkWordGates>(WorkWordGateJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly Lock _gate = new();

    private volatile WorkWordGates _current;

    private int _revision;

    public WorkWordGateStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new WorkWordGates()).Normalized();
    }

    public string DirectoryPath =>
        _paths.GetFeaturePath(StorageLayer.Modules, WorkLayout.FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public WorkWordGates Current => _current;

    public int Revision => Volatile.Read(ref _revision);

    public void Save(WorkWordGates gates)
    {
        WorkWordGates normalized = gates.Normalized();

        lock (_gate)
        {
            _store.Write(FilePath, normalized, TypeInfo);

            _current = normalized;

            Interlocked.Increment(ref _revision);
        }
    }

    public void Reset()
    {
        Save(new WorkWordGates());
    }
}
