using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkAuditFile))]
internal sealed partial class WorkAuditJson : JsonSerializerContext
{
}

public sealed record WorkAuditFinding(string Chapter, AgentIssue Issue);

public sealed class WorkAuditRow
{
    public string Chapter { get; set; } = string.Empty;

    public string RuleKey { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public List<string> Arguments { get; set; } = [];
}

public sealed class WorkAuditFile
{
    public string Stamp { get; set; } = string.Empty;

    public int Chapters { get; set; }

    public List<WorkAuditRow> Issues { get; set; } = [];
}

public sealed class WorkAuditStore
{
    private static readonly JsonTypeInfo<WorkAuditFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkAuditFile>(WorkAuditJson.Default);

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    public WorkAuditStore(WorkStorage storage, IJsonStore store)
    {
        _storage = storage;
        _store = store;
    }

    public void Write(string workId, string stamp, int chapters, IReadOnlyList<WorkAuditFinding> findings)
    {
        WorkAuditFile file = new() { Stamp = stamp, Chapters = chapters };

        foreach (WorkAuditFinding finding in findings)
        {
            file.Issues.Add(new WorkAuditRow
            {
                Chapter = finding.Chapter,
                RuleKey = finding.Issue.RuleKey,
                Severity = finding.Issue.Severity.ToString(),
                State = finding.Issue.State.ToString(),
                Arguments = [.. finding.Issue.Arguments]
            });
        }

        string path = _storage.Layout.AuditFile(workId, stamp);

        _storage.TryWrite(workId, () => _store.Write(path, file, TypeInfo));
    }

    public IReadOnlyList<string> Stamps(string workId)
    {
        string directory = _storage.Layout.AuditDirectory(workId);

        if (!Directory.Exists(directory))
        {
            return [];
        }

        List<string> stamps =
        [
            .. Directory
                .EnumerateFiles(directory, WorkLayout.AuditPrefix + "*" + WorkLayout.EntryExtension)
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>()
                .Select(name => name[WorkLayout.AuditPrefix.Length..])
                .Where(stamp => stamp.Length > 0)
        ];

        stamps.Sort(StringComparer.Ordinal);

        return stamps;
    }

    public WorkAuditFile? Latest(string workId)
    {
        return Stamps(workId).LastOrDefault() is { } stamp ? Read(workId, stamp) : null;
    }

    public WorkAuditFile? Read(string workId, string stamp)
    {
        return _store.Read(_storage.Layout.AuditFile(workId, stamp), TypeInfo);
    }

    public IReadOnlyList<WorkAuditFinding> Standing(string workId, WorkAuditFile file)
    {
        HashSet<string> known = new(
            _storage.Entries(workId, WorkDomains.ChapterKey).Select(entry => entry.Id),
            StringComparer.Ordinal);

        return [.. Findings(file).Where(finding => known.Contains(finding.Chapter))];
    }

    public static IReadOnlyList<WorkAuditFinding> Findings(WorkAuditFile file)
    {
        return
        [
            .. file.Issues.Select(row => new WorkAuditFinding(
                row.Chapter,
                new AgentIssue(row.RuleKey, Read(row.Severity, AgentIssueSeverity.Warning))
                {
                    Arguments = [.. row.Arguments],
                    State = Read(row.State, AgentIssueState.Open)
                }))
        ];
    }

    private static TValue Read<TValue>(string word, TValue fallback)
        where TValue : struct, Enum
    {
        return Enum.TryParse(word, true, out TValue parsed) ? parsed : fallback;
    }
}
