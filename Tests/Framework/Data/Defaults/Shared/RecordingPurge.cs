using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Data.Defaults;

namespace TY.Tests.Framework.Data.Defaults;

public sealed class RecordingPurge : IDefaultsPurge
{
    public List<IReadOnlySet<string>> Purged { get; } = [];

    public PurgeResult Result { get; set; } = new(0, 0);

    public List<PurgeArea> AreaList { get; set; } =
    [
        new PurgeArea(PurgeAreas.Framework, @"X:\Storage\Framework"),
        new PurgeArea(PurgeAreas.Modules, @"X:\Storage\Modules"),
        new PurgeArea(PurgeAreas.Services, @"X:\Storage\Services"),
        new PurgeArea(PurgeAreas.Log, @"X:\Storage\Log")
    ];

    public Dictionary<string, IReadOnlyList<string>> ChildrenByKey { get; } = [];

    public IReadOnlyList<PurgeArea> Areas()
    {
        return AreaList;
    }

    public IReadOnlyList<string> Children(string key)
    {
        return ChildrenByKey.TryGetValue(key, out IReadOnlyList<string>? names) ? names : [];
    }

    public Task<PurgeResult> PurgeAsync(IReadOnlySet<string> keys, IProgress<int>? progress, CancellationToken token)
    {
        Purged.Add(keys);

        progress?.Report(100);

        return Task.FromResult(Result);
    }
}
