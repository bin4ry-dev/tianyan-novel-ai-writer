using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkPackageManifest))]
[JsonSerializable(typeof(WorkPackageDesign))]
[JsonSerializable(typeof(WorkPackageBlueprints))]
[JsonSerializable(typeof(WorkPackageContent))]
internal sealed partial class WorkPackageJson : JsonSerializerContext
{
}

public enum WorkPackageState
{
    Never,
    Changed,
    Latest
}

public sealed class WorkPackageRow
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public Dictionary<string, string> Fields { get; set; } = new(StringComparer.Ordinal);
}

public sealed class WorkPackageSlice
{
    public string Chapter { get; set; } = string.Empty;

    public string Volume { get; set; } = string.Empty;

    public int Number { get; set; }

    public string Title { get; set; } = string.Empty;

    public WorkPackageRow? Plan { get; set; }

    public List<string> Characters { get; set; } = [];

    public List<string> Roster { get; set; } = [];

    public List<string> Factions { get; set; } = [];

    public List<string> Places { get; set; } = [];

    public List<string> Plots { get; set; } = [];

    public List<string> Blueprints { get; set; } = [];

    public List<string> Conflicts { get; set; } = [];

    public List<string> ForeshadowSetups { get; set; } = [];

    public List<string> ForeshadowPayoffs { get; set; } = [];
}

public sealed class WorkPackageContent
{
    public string Volume { get; set; } = string.Empty;

    public WorkPackageRow? Design { get; set; }

    public List<WorkPackageSlice> Slices { get; set; } = [];

    public Dictionary<string, List<WorkPackageRow>> Elements { get; set; } = new(StringComparer.Ordinal);
}

public sealed class WorkPackageBlueprints
{
    public List<WorkPackageRow> Rows { get; set; } = [];
}

public sealed class WorkPackageDesign
{
    public List<WorkPackageRow> Characters { get; set; } = [];

    public List<WorkPackageRow> Rules { get; set; } = [];

    public List<WorkPackageRow> Places { get; set; } = [];

    public List<WorkPackageRow> Outline { get; set; } = [];

    public List<WorkPackageRow> Materials { get; set; } = [];
}

public sealed class WorkPackageManifest
{
    public string ScaleStamp { get; set; } = string.Empty;

    public Dictionary<string, string> Fingerprints { get; set; } = new(StringComparer.Ordinal);

    public string Stamp { get; set; } = string.Empty;

    public DateTimeOffset PackedAt { get; set; }

    public Dictionary<string, DateTimeOffset> Domains { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, int> Counts { get; set; } = new(StringComparer.Ordinal);

    public List<string> Volumes { get; set; } = [];

    public int Chapters { get; set; }
}

public sealed class WorkPackages
{
    public const string ManifestFileName = "Manifest.json";

    public const string DesignFileName = "Design.json";

    public const string BlueprintFileName = "Blueprint.json";

    public const string ContentPrefix = "Content-";

    public const string StagingSuffix = ".staging";

    public const string RetiredSuffix = ".retired";

    public static IReadOnlyList<string> Compiled { get; } =
    [
        WorkDomains.MaterialKey,
        WorkDomains.WorldKey,
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey,
        WorkDomains.PlotKey,
        WorkDomains.OutlineKey,
        WorkDomains.VolumeKey,
        WorkDomains.ChapterKey,
        WorkDomains.BlueprintKey
    ];

    private static readonly JsonTypeInfo<WorkPackageManifest> ManifestTypeInfo =
        JsonTypeInfoFactory.Readable<WorkPackageManifest>(WorkPackageJson.Default);

    private static readonly JsonTypeInfo<WorkPackageDesign> DesignTypeInfo =
        JsonTypeInfoFactory.Readable<WorkPackageDesign>(WorkPackageJson.Default);

    private static readonly JsonTypeInfo<WorkPackageBlueprints> BlueprintTypeInfo =
        JsonTypeInfoFactory.Readable<WorkPackageBlueprints>(WorkPackageJson.Default);

    private static readonly JsonTypeInfo<WorkPackageContent> ContentTypeInfo =
        JsonTypeInfoFactory.Readable<WorkPackageContent>(WorkPackageJson.Default);

    private readonly WorkStorage _storage;

    private readonly WorkPositions _positions;

    private readonly IJsonStore _store;

    public WorkPackages(WorkStorage storage, IJsonStore store, WorkPositions positions)
    {
        _storage = storage;
        _store = store;
        _positions = positions;
    }

    public string Stamp(string workId)
    {
        System.Text.StringBuilder value = new(_positions.Stamp(workId));

        foreach (string domain in Compiled)
        {
            foreach (WorkIndexEntry row in _storage.Entries(workId, domain))
            {
                value.Append('|').Append(row.Id).Append(':').Append(row.Title).Append(':').Append(row.Digest);
            }
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value.ToString())));
    }

    public string DomainStamp(string workId, string domain)
    {
        System.Text.StringBuilder value = new();

        foreach (WorkIndexEntry row in _storage.Entries(workId, domain))
        {
            value.Append('|').Append(row.Id).Append(':').Append(row.Title).Append(':').Append(row.Digest)
                .Append(':').Append(row.ParentId).Append(':').Append(row.Number).Append(':').Append(row.ChapterId);
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value.ToString())));
    }

    public WorkPositions Positions => _positions;

    public WorkPackageManifest? Manifest(string workId)
    {
        return _store.Read(Path(workId, ManifestFileName), ManifestTypeInfo);
    }

    public WorkPackageDesign? Design(string workId)
    {
        return _store.Read(Path(workId, DesignFileName), DesignTypeInfo);
    }

    public WorkPackageBlueprints? Blueprints(string workId)
    {
        return _store.Read(Path(workId, BlueprintFileName), BlueprintTypeInfo);
    }

    public WorkPackageContent? Content(string workId, string volumeId)
    {
        return _store.Read(Path(workId, ContentPrefix + volumeId + WorkLayout.EntryExtension), ContentTypeInfo);
    }

    public WorkPackageSlice? Slice(string workId, string volumeId, string chapterId)
    {
        return Content(workId, volumeId)
            ?.Slices
            .FirstOrDefault(slice => string.Equals(slice.Chapter, chapterId, StringComparison.Ordinal));
    }

    public IReadOnlyDictionary<string, WorkPackageState> Freshness(string workId)
    {
        return Freshness(workId, Manifest(workId));
    }

    public IReadOnlyDictionary<string, WorkPackageState> Freshness(string workId, WorkPackageManifest? manifest)
    {
        bool scaleChanged = manifest is not null && manifest.ScaleStamp != _positions.ScaleStamp(workId);
        Dictionary<string, WorkPackageState> states = new(StringComparer.Ordinal);

        foreach (string domainKey in Compiled)
        {
            states[domainKey] = manifest is null
                ? WorkPackageState.Never
                : !scaleChanged && Fresh(workId, domainKey, manifest)
                    ? WorkPackageState.Latest
                    : WorkPackageState.Changed;
        }

        return states;
    }

    public bool Stale(string workId)
    {
        if (Manifest(workId) is not { } manifest)
        {
            return false;
        }

        if (manifest.ScaleStamp != _positions.ScaleStamp(workId))
        {
            return true;
        }

        foreach (string domainKey in Compiled)
        {
            if (!Fresh(workId, domainKey, manifest))
            {
                return true;
            }
        }

        return false;
    }

    private bool Fresh(string workId, string domainKey, WorkPackageManifest manifest)
    {
        if (!manifest.Fingerprints.TryGetValue(domainKey, out string? fingerprint)
            || fingerprint != DomainStamp(workId, domainKey)
            || !manifest.Domains.TryGetValue(domainKey, out DateTimeOffset packed)
            || !manifest.Counts.TryGetValue(domainKey, out int counted)
            || counted != Count(workId, domainKey))
        {
            return false;
        }

        return Touched(workId, domainKey) <= packed;
    }

    public int Count(string workId, string domainKey)
    {
        return _storage.Entries(workId, domainKey).Count;
    }

    public WorkPackageState Overall(string workId)
    {
        return Overall(Freshness(workId));
    }

    public static WorkPackageState Overall(IReadOnlyDictionary<string, WorkPackageState> states)
    {
        bool changed = false;

        foreach (WorkPackageState state in states.Values)
        {
            if (state == WorkPackageState.Never)
            {
                return WorkPackageState.Never;
            }

            changed |= state == WorkPackageState.Changed;
        }

        return changed ? WorkPackageState.Changed : WorkPackageState.Latest;
    }

    public DateTimeOffset Touched(string workId, string domainKey)
    {
        DateTimeOffset newest = DateTimeOffset.MinValue;

        foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
        {
            DateTimeOffset written = Written(_storage.Layout.EntryFile(workId, domainKey, entry.Id));

            if (written > newest)
            {
                newest = written;
            }
        }

        return newest;
    }

    public string Staging(string workId)
    {
        return _storage.Layout.PackageDirectory(workId) + StagingSuffix;
    }

    public void Sweep(string workId)
    {
        Drop(Staging(workId));
        Drop(_storage.Layout.PackageDirectory(workId) + RetiredSuffix);
    }

    public void Clear(string workId)
    {
        Sweep(workId);
        Drop(_storage.Layout.PackageDirectory(workId));
    }

    public bool Packed(string workId)
    {
        return Manifest(workId) is not null;
    }

    public void Stage(string workId, WorkPackageDesign design, WorkPackageBlueprints blueprints)
    {
        string designPath = Staged(workId, DesignFileName);
        string blueprintPath = Staged(workId, BlueprintFileName);

        _storage.TryWrite(workId, () => _store.Write(designPath, design, DesignTypeInfo));
        _storage.TryWrite(workId, () => _store.Write(blueprintPath, blueprints, BlueprintTypeInfo));
    }

    public void Stage(string workId, WorkPackageContent content)
    {
        string path = Staged(workId, ContentPrefix + content.Volume + WorkLayout.EntryExtension);

        _storage.TryWrite(workId, () =>
            _store.Write(path, content, ContentTypeInfo));
    }

    public IReadOnlyList<string> StagedIds(string workId, string volumeId)
    {
        WorkPackageContent? content = _store.Read(
            Staged(workId, ContentPrefix + volumeId + WorkLayout.EntryExtension),
            ContentTypeInfo);

        if (content is null)
        {
            return [];
        }

        List<string> ids = [];

        foreach (WorkPackageSlice slice in content.Slices)
        {
            ids.AddRange(slice.Characters);
            ids.AddRange(slice.Factions);
            ids.AddRange(slice.Places);
            ids.AddRange(slice.Plots);
            ids.AddRange(slice.Blueprints);
            ids.AddRange(slice.Conflicts);
            ids.AddRange(slice.ForeshadowSetups);
            ids.AddRange(slice.ForeshadowPayoffs);
        }

        return ids;
    }

    public void Promote(string workId, WorkPackageManifest manifest)
    {
        _storage.TryWrite(workId, () =>
        {
            _store.Write(Staged(workId, ManifestFileName), manifest, ManifestTypeInfo);

            string live = _storage.Layout.PackageDirectory(workId);
            string retired = live + RetiredSuffix;

            Drop(retired);

            if (Directory.Exists(live))
            {
                Directory.Move(live, retired);
            }

            try
            {
                Directory.Move(Staging(workId), live);
            }
            catch (IOException)
            {
                if (Directory.Exists(retired) && !Directory.Exists(live))
                {
                    Directory.Move(retired, live);
                }

                throw;
            }

            Drop(retired);
        });
    }

    private static DateTimeOffset Written(string path)
    {
        FileInfo file = new(path);

        return file.Exists ? file.LastWriteTimeUtc : DateTimeOffset.MinValue;
    }

    private static void Drop(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }

    private string Path(string workId, string fileName)
    {
        return System.IO.Path.Combine(_storage.Layout.PackageDirectory(workId), fileName);
    }

    private string Staged(string workId, string fileName)
    {
        return System.IO.Path.Combine(Staging(workId), fileName);
    }
}
