using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TY.Modules.Works;

public sealed record WorkRoster
{
    public static WorkRoster None { get; } = new();

    public IReadOnlyDictionary<string, IReadOnlySet<string>> Staged { get; init; } =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, IReadOnlySet<string>> Owed { get; init; } =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);

    public bool Covers(string domainKey)
    {
        return Staged.ContainsKey(domainKey);
    }

    public IReadOnlySet<string> Wanted(string domainKey)
    {
        HashSet<string> wanted = new(StringComparer.Ordinal);

        if (Staged.TryGetValue(domainKey, out IReadOnlySet<string>? staged))
        {
            wanted.UnionWith(staged);
        }

        if (Owed.TryGetValue(domainKey, out IReadOnlySet<string>? owed))
        {
            wanted.UnionWith(owed);
        }

        return wanted;
    }

    public bool Carried(string domainKey, string entryId)
    {
        return Owed.TryGetValue(domainKey, out IReadOnlySet<string>? owed) && owed.Contains(entryId);
    }
}

public sealed partial class WorkReferences
{
    public static IReadOnlyList<string> Casts { get; } =
    [
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey
    ];

    private static readonly Dictionary<string, string[]> Participants = new(StringComparer.Ordinal)
    {
        [WorkDomains.CharacterKey] = ["Characters", "PovCharacter"],
        [WorkDomains.FactionKey] = ["Factions"],
        [WorkDomains.PlaceKey] = ["Place"]
    };

    public static IReadOnlyList<string> Fields(string domainKey)
    {
        return Participants.TryGetValue(domainKey, out string[]? fields) ? fields : [];
    }

    public WorkRoster Roster(string workId, string chapterId)
    {
        IReadOnlyList<string> staged = Siblinged(workId, chapterId);

        if (staged.Count == 0)
        {
            return WorkRoster.None;
        }

        IReadOnlyList<string> unpaid = Unpaid(workId, staged);

        Dictionary<string, IReadOnlySet<string>> onStage = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlySet<string>> carried = new(StringComparer.Ordinal);

        foreach (string domainKey in Casts)
        {
            onStage[domainKey] = Cast(workId, staged, domainKey);
            carried[domainKey] = Cast(workId, unpaid, domainKey);
        }

        return new WorkRoster { Staged = onStage, Owed = carried };
    }

    public IReadOnlyList<string> Unpaid(string workId, IReadOnlyList<string> staged)
    {
        HashSet<string> here = new(staged, StringComparer.Ordinal);
        HashSet<string> paid = new(StringComparer.Ordinal);
        List<string> setups = [];

        foreach (WorkIndexEntry plot in _storage.Entries(workId, WorkDomains.PlotKey))
        {
            IReadOnlyDictionary<string, JsonElement> held = _entries.Read(
                workId,
                WorkDomains.PlotKey,
                plot.Id);

            string kind = held.TryGetValue("EventType", out JsonElement type)
                && type.ValueKind == JsonValueKind.String
                    ? type.GetString() ?? string.Empty
                    : string.Empty;

            if (kind == WorkPlotFields.ForeshadowSetup)
            {
                setups.Add(plot.Id);

                continue;
            }

            if (kind != WorkPlotFields.ForeshadowReveal
                || !held.TryGetValue("Prerequisites", out JsonElement needed))
            {
                continue;
            }

            paid.UnionWith(WorkMerge.Words(needed));
        }

        return [.. setups.Where(id => !paid.Contains(id) && !here.Contains(id))];
    }

    private IReadOnlyList<string> Siblinged(string workId, string chapterId)
    {
        if (_storage.Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId) is not { ParentId: { Length: > 0 } volumeId })
        {
            return [];
        }

        HashSet<string> plots = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (!string.Equals(chapter.ParentId, volumeId, StringComparison.Ordinal))
            {
                continue;
            }

            if (_entries.Read(workId, WorkDomains.ChapterKey, chapter.Id)
                .TryGetValue(WorkChapterFields.OwningPlotField, out JsonElement owning)
                && owning.ValueKind == JsonValueKind.String
                && owning.GetString() is { Length: > 0 } plot)
            {
                plots.Add(plot);
            }
        }

        return [.. plots];
    }

    private IReadOnlySet<string> Cast(string workId, IReadOnlyList<string> plots, string domainKey)
    {
        HashSet<string> cast = new(StringComparer.Ordinal);

        if (plots.Count == 0 || !Participants.TryGetValue(domainKey, out string[]? fields))
        {
            return cast;
        }

        foreach (string plotId in plots)
        {
            IReadOnlyDictionary<string, JsonElement> held = _entries.Read(
                workId,
                WorkDomains.PlotKey,
                plotId);

            foreach (string field in fields)
            {
                if (held.TryGetValue(field, out JsonElement value))
                {
                    cast.UnionWith(WorkMerge.Words(value));
                }
            }
        }

        return cast;
    }

    private WorkReferenceGroup Staged(
        string workId,
        string domainKey,
        WorkRoster roster,
        string query,
        float[] queryVector)
    {
        IReadOnlySet<string> wanted = roster.Wanted(domainKey);

        if (wanted.Count == 0)
        {
            return For(workId, domainKey, query, queryVector);
        }

        List<WorkIndexEntry> rows =
        [
            .. _storage
                .Entries(workId, domainKey)
                .Where(entry => wanted.Contains(entry.Id))
        ];

        return new WorkReferenceGroup(domainKey, [.. rows.Select(Item)], 0)
        {
            Owed = [.. rows.Where(entry => roster.Carried(domainKey, entry.Id)).Select(entry => entry.Id)]
        };
    }
}
