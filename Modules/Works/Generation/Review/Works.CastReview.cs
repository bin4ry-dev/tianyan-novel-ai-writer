using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkCastReview
{
    private static readonly Dictionary<string, string> Fields = new(StringComparer.Ordinal)
    {
        ["Characters"] = WorkDomains.CharacterKey,
        ["Factions"] = WorkDomains.FactionKey,
        ["Places"] = WorkDomains.PlaceKey
    };

    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkReferences _references;

    public WorkCastReview(
        WorkDomainRow domain,
        WorkStorage storage,
        WorkEntries entries,
        WorkReferences references)
    {
        _domain = domain;
        _storage = storage;
        _entries = entries;
        _references = references;
    }

    public IReadOnlyList<AgentIssue> Run(AgentDomainCall call)
    {
        if (_domain.Key != WorkDomains.ChapterKey)
        {
            return [];
        }

        List<JsonElement> produced = [.. WorkOutput.Produced(call.Generated)];

        if (produced.Count == 0)
        {
            return [];
        }

        IReadOnlyList<string> staged = Staged(call.WorkId, call.ScopeId);

        if (staged.Count == 0)
        {
            return [];
        }

        HashSet<string> owed = new(_references.Unpaid(call.WorkId, staged), StringComparer.Ordinal);
        List<AgentIssue> issues = [];
        WorkRoster? roster = null;

        foreach (JsonElement item in produced.Where(row => row.ValueKind == JsonValueKind.Object))
        {
            string chapter = WorkOutput.Text(item, WorkArguments.Title) ?? string.Empty;

            foreach ((string field, string domainKey) in Fields)
            {
                foreach (string entryId in Named(item, field))
                {
                    if (Extra(call.WorkId, domainKey, entryId))
                    {
                        continue;
                    }

                    roster ??= Roster(call.WorkId, staged, owed);

                    if (roster.Wanted(domainKey).Contains(entryId))
                    {
                        continue;
                    }

                    issues.Add(WorkLedgerRules.Issue(
                        WorkLedgerRules.ReferenceOffStage,
                        chapter.Length > 0 ? chapter : call.ScopeId ?? string.Empty,
                        Titled(call.WorkId, domainKey, entryId)));
                }
            }
        }

        return issues;
    }

    private WorkRoster Roster(string workId, IReadOnlyList<string> staged, IReadOnlySet<string> owed)
    {
        Dictionary<string, IReadOnlySet<string>> onStage = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlySet<string>> carried = new(StringComparer.Ordinal);

        foreach (string domainKey in WorkReferences.Casts)
        {
            onStage[domainKey] = Cast(workId, staged, domainKey);
            carried[domainKey] = Cast(workId, [.. owed], domainKey);
        }

        return new WorkRoster { Staged = onStage, Owed = carried };
    }

    private IReadOnlySet<string> Cast(string workId, IReadOnlyList<string> plots, string domainKey)
    {
        HashSet<string> cast = new(StringComparer.Ordinal);

        foreach (string plotId in plots)
        {
            IReadOnlyDictionary<string, JsonElement> held = _entries.Read(
                workId,
                WorkDomains.PlotKey,
                plotId);

            foreach (string field in WorkReferences.Fields(domainKey))
            {
                if (held.TryGetValue(field, out JsonElement value))
                {
                    cast.UnionWith(WorkMerge.Words(value));
                }
            }
        }

        return cast;
    }

    private bool Extra(string workId, string domainKey, string entryId)
    {
        if (_storage.Entries(workId, domainKey).FirstOrDefault(entry => entry.Id == entryId) is not { } row)
        {
            return false;
        }

        return row.Background
            || (domainKey == WorkDomains.CharacterKey
                && string.Equals(row.CategoryKey, WorkSeal.ExtraCategory, StringComparison.Ordinal));
    }

    private IReadOnlyList<string> Staged(string workId, string? volumeId)
    {
        if (volumeId is not { Length: > 0 })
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

    private string Titled(string workId, string domainKey, string entryId)
    {
        return _storage
            .Entries(workId, domainKey)
            .FirstOrDefault(entry => entry.Id == entryId)?.Title is { Length: > 0 } title
                ? title
                : entryId;
    }

    private static IReadOnlyList<string> Named(JsonElement item, string field)
    {
        return item.TryGetProperty(field, out JsonElement value)
            ? [.. WorkMerge.Words(value)]
            : [];
    }
}
