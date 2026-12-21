using System.Collections.Generic;
using System.Text.Json;

namespace TY.Modules.Works;

public sealed class WorkSeam
{
    public const string VolumeEndingField = "EndingState";

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    public WorkSeam(WorkStorage storage, WorkEntries entries)
    {
        _storage = storage;
        _entries = entries;
    }

    public string For(string workId, string domainKey, string? scopeId)
    {
        return domainKey == WorkDomains.VolumeKey
            ? Field(workId, WorkDomains.VolumeKey, Previous(workId, scopeId), VolumeEndingField)
            : string.Empty;
    }

    private string? Previous(string workId, string? scopeId)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        WorkAllocationPlan frame = _entries.Allocation(workId);
        int target = WorkFrame.Volume(scopeId);

        if (target == 0)
        {
            target = WorkFrame.FreeVolumes(frame, volumes).FirstOrDefault();
        }

        return volumes.FirstOrDefault(volume => WorkFrame.Volume(volume.Id) == target - 1)?.Id;
    }

    private string Field(string workId, string domainKey, string? entryId, string key)
    {
        if (entryId is not { Length: > 0 } id)
        {
            return string.Empty;
        }

        IReadOnlyDictionary<string, JsonElement> fields = _entries.Read(workId, domainKey, id);

        return fields.TryGetValue(key, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }
}
