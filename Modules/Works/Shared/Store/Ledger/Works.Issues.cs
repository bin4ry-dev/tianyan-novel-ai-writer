using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkIssueFile))]
internal sealed partial class WorkIssueJson : JsonSerializerContext
{
}

public sealed class WorkIssueRow
{
    public string Chapter { get; set; } = string.Empty;

    public string RuleKey { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public List<string> Arguments { get; set; } = [];
}

public sealed class WorkIssueFile
{
    public List<WorkIssueRow> Issues { get; set; } = [];
}

public sealed class WorkIssues
{
    private static readonly JsonTypeInfo<WorkIssueFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkIssueFile>(WorkIssueJson.Default);

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    public WorkIssues(WorkStorage storage, IJsonStore store)
    {
        _storage = storage;
        _store = store;
    }

    public IReadOnlyList<WorkIssueRow> Rows(string workId, string volumeId)
    {
        return _store.Read(_storage.Layout.IssueFile(workId, volumeId), TypeInfo)?.Issues ?? [];
    }

    public bool Ignore(string workId, string volumeId, string chapterId, string ruleKey, bool ignored)
    {
        string path = _storage.Layout.IssueFile(workId, volumeId);

        if (_store.Read(path, TypeInfo) is not { } file)
        {
            file = new WorkIssueFile();
        }

        string wanted = ignored ? nameof(AgentIssueState.Ignored) : nameof(AgentIssueState.Open);
        int touched = 0;

        foreach (WorkIssueRow row in file.Issues.Where(row =>
            string.Equals(row.Chapter, chapterId, StringComparison.Ordinal)
            && string.Equals(row.RuleKey, ruleKey, StringComparison.Ordinal)
            && !string.Equals(row.State, wanted, StringComparison.Ordinal)))
        {
            row.State = wanted;
            touched++;
        }

        if (touched == 0 && ignored)
        {
            file.Issues.Add(new WorkIssueRow
            {
                Chapter = chapterId,
                RuleKey = ruleKey,
                Severity = WorkLedgerRules.Find(ruleKey)?.Severity.ToString() ?? string.Empty,
                State = wanted
            });

            touched++;
        }

        if (touched == 0)
        {
            return false;
        }

        Save(workId, path, file);

        return true;
    }

    public int Report(string workId, string volumeId, string chapterId, IReadOnlyList<AgentIssue> issues)
    {
        string path = _storage.Layout.IssueFile(workId, volumeId);
        WorkIssueFile? kept = _store.Read(path, TypeInfo);

        if (kept is null && issues.Count == 0)
        {
            return 0;
        }

        WorkIssueFile file = kept ?? new WorkIssueFile();

        file.Issues.RemoveAll(row => string.Equals(row.Chapter, chapterId, StringComparison.Ordinal)
            && !string.Equals(row.State, nameof(AgentIssueState.Ignored), StringComparison.Ordinal));

        HashSet<string> sunk = new(StringComparer.Ordinal);

        foreach (WorkIssueRow row in file.Issues)
        {
            if (string.Equals(row.Chapter, chapterId, StringComparison.Ordinal))
            {
                sunk.Add(row.RuleKey);
            }
        }

        int added = 0;

        foreach (AgentIssue issue in issues)
        {
            if (sunk.Contains(issue.RuleKey))
            {
                continue;
            }

            file.Issues.Add(new WorkIssueRow
            {
                Chapter = chapterId,
                RuleKey = issue.RuleKey,
                Severity = issue.Severity.ToString(),
                State = issue.State.ToString(),
                Arguments = [.. issue.Arguments]
            });

            added++;
        }

        Save(workId, path, file);

        return added;
    }

    public int Forget(string workId, IReadOnlySet<string> chapterIds)
    {
        if (chapterIds.Count == 0)
        {
            return 0;
        }

        int dropped = 0;

        foreach (WorkIndexEntry volume in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            string path = _storage.Layout.IssueFile(workId, volume.Id);

            if (_store.Read(path, TypeInfo) is not { } file)
            {
                continue;
            }

            int removed = file.Issues.RemoveAll(row => chapterIds.Contains(row.Chapter));

            if (removed > 0)
            {
                dropped += removed;

                Settle(workId, path, file);
            }
        }

        return dropped;
    }

    public bool Discard(string workId, string volumeId)
    {
        if (volumeId.Length == 0)
        {
            return false;
        }

        string path = _storage.Layout.IssueFile(workId, volumeId);
        bool held = _store.Read(path, TypeInfo) is { Issues.Count: > 0 };

        _storage.TryWrite(workId, () => _store.Delete(path));

        return held;
    }

    public int Relocate(string workId, string chapterId, string targetVolumeId)
    {
        if (chapterId.Length == 0 || targetVolumeId.Length == 0)
        {
            return 0;
        }

        return Rehome(
            workId,
            new Dictionary<string, string>(StringComparer.Ordinal) { [chapterId] = targetVolumeId },
            false);
    }

    public int Align(string workId)
    {
        Dictionary<string, string> homes = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (chapter.ParentId is { Length: > 0 } parent)
            {
                homes[chapter.Id] = parent;
            }
        }

        return Rehome(workId, homes, true);
    }

    private int Rehome(string workId, IReadOnlyDictionary<string, string> homes, bool strict)
    {
        Dictionary<string, List<WorkIssueRow>> arriving = new(StringComparer.Ordinal);
        int touched = 0;

        foreach (WorkIndexEntry volume in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            string path = _storage.Layout.IssueFile(workId, volume.Id);

            if (_store.Read(path, TypeInfo) is not { } file)
            {
                continue;
            }

            int removed = file.Issues.RemoveAll(row =>
            {
                if (homes.TryGetValue(row.Chapter, out string? home))
                {
                    if (string.Equals(home, volume.Id, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (!arriving.TryGetValue(home, out List<WorkIssueRow>? landing))
                    {
                        landing = [];
                        arriving[home] = landing;
                    }

                    landing.Add(row);

                    return true;
                }

                return strict;
            });

            if (removed > 0)
            {
                touched += removed;

                Settle(workId, path, file);
            }
        }

        foreach ((string volumeId, List<WorkIssueRow> rows) in arriving)
        {
            string path = _storage.Layout.IssueFile(workId, volumeId);
            WorkIssueFile file = _store.Read(path, TypeInfo) ?? new WorkIssueFile();

            foreach (WorkIssueRow row in rows)
            {
                if (!file.Issues.Exists(kept =>
                    string.Equals(kept.Chapter, row.Chapter, StringComparison.Ordinal)
                    && string.Equals(kept.RuleKey, row.RuleKey, StringComparison.Ordinal)))
                {
                    file.Issues.Add(row);
                }
            }

            Settle(workId, path, file);
        }

        return touched;
    }

    private void Settle(string workId, string path, WorkIssueFile file)
    {
        if (file.Issues.Count == 0)
        {
            _storage.TryWrite(workId, () => _store.Delete(path));

            return;
        }

        Save(workId, path, file);
    }

    private void Save(string workId, string path, WorkIssueFile file)
    {
        file.Issues.Sort(static (left, right) => string.CompareOrdinal(left.Chapter, right.Chapter));

        _storage.TryWrite(workId, () => _store.Write(path, file, TypeInfo));
    }
}
