using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Works;

public sealed record WorkExport(string Directory, int Chapters, int Entries);

public sealed class WorkExports
{
    public const int NameCeiling = 60;

    private static readonly UTF8Encoding Encoding = new(true);

    private static readonly SearchValues<char> Illegal =
        SearchValues.Create(Path.GetInvalidFileNameChars());

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkManuscript _manuscript;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkScope _scope;

    private readonly Func<string> _root;

    private readonly ILogger<WorkExports> _logger;

    public WorkExports(
        WorkStorage storage,
        WorkEntries entries,
        WorkManuscript manuscript,
        WorkLedgerStore ledger,
        WorkScope scope,
        Func<string> root,
        ILogger<WorkExports> logger)
    {
        _storage = storage;
        _entries = entries;
        _manuscript = manuscript;
        _ledger = ledger;
        _scope = scope;
        _root = root;
        _logger = logger;
    }

    public static string Clean(string name, string fallback)
    {
        StringBuilder kept = new(name.Length);

        foreach (char letter in name.Trim())
        {
            kept.Append(Illegal.Contains(letter) ? ' ' : letter);
        }

        string cleaned = kept.ToString().Trim(' ', '.');

        if (cleaned.Length > NameCeiling)
        {
            cleaned = cleaned[..NameCeiling].TrimEnd();
        }

        return cleaned.Length == 0 ? fallback : cleaned;
    }

    public async Task<WorkExport?> RunAsync(string workId, string title, CancellationToken token = default)
    {
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return null;
        }

        return await Task.Run(() => Run(workId, title, token), token);
    }

    private WorkExport? Run(string workId, string title, CancellationToken token)
    {
        string root = Path.Combine(_root(), WorksText.ExportFolder, Clean(title, workId));

        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "导出目录建不出来：{Path}", root);

            return null;
        }

        int chapters = Chapters(workId, root, token);
        int entries = Entries(workId, root, token);
        int records = Ledger(workId, root, token);

        _logger.LogInformation(
            "作品 {WorkId} 导出了 {Chapters} 章、{Entries} 条设定与 {Records} 条账本记录",
            workId,
            chapters,
            entries,
            records);

        return new WorkExport(root, chapters, entries);
    }

    private int Ledger(string workId, string root, CancellationToken token)
    {
        int written = 0;

        IReadOnlyDictionary<string, string> names = _ledger.Naming(workId);

        foreach (WorkIndexEntry volume in Ordered(workId, WorkDomains.VolumeKey, null))
        {
            foreach (WorkLedgerRow partition in WorkLedger.All)
            {
                token.ThrowIfCancellationRequested();

                IReadOnlyList<WorkLedgerEntry> shard = _ledger.Shard(workId, partition.Key, volume.Id);

                if (shard.Count == 0)
                {
                    continue;
                }

                StringBuilder body = new();

                body.AppendLine(partition.Name);

                string? anchor = WorkLedger.Anchor(partition.Key);

                foreach (WorkLedgerEntry entry in shard)
                {
                    string entity = anchor is null ? string.Empty : WorkLedgerStore.Text(entry, anchor);

                    body.Append(entry.Chapter);
                    body.Append(WorksText.ExportSeparator);
                    body.AppendLine(names.TryGetValue(entity, out string? name) && name.Length > 0 ? name : entity);

                    foreach (WorkLedgerField field in partition.Fields)
                    {
                        if (WorkLedgerStore.Text(entry, field.Key) is { Length: > 0 } text)
                        {
                            body.Append("  ");
                            body.Append(field.Key);
                            body.Append(WorksText.ExportSeparator);
                            body.AppendLine(text);
                        }
                    }
                }

                string directory = Path.Combine(
                    root,
                    WorksText.ExportLedger,
                    Clean(volume.Title, volume.Id));

                if (Save(directory, Clean(partition.Name, partition.Key), body.ToString()))
                {
                    written++;
                }
            }
        }

        return written;
    }

    private int Chapters(string workId, string root, CancellationToken token)
    {
        IReadOnlyList<WorkIndexEntry> volumes = Ordered(workId, WorkDomains.VolumeKey, null);
        int written = 0;

        foreach (WorkIndexEntry volume in volumes)
        {
            foreach (WorkIndexEntry chapter in Ordered(workId, WorkDomains.ChapterKey, volume.Id))
            {
                token.ThrowIfCancellationRequested();

                string body = _manuscript.Read(workId, chapter.Id);

                if (body.Length == 0)
                {
                    continue;
                }

                string directory = volumes.Count > 1
                    ? Path.Combine(root, WorksText.ExportManuscript, Clean(volume.Title, volume.Id))
                    : Path.Combine(root, WorksText.ExportManuscript);

                if (Save(directory, Clean(chapter.Title, chapter.Id), body))
                {
                    written++;
                }
            }
        }

        return written;
    }

    private int Entries(string workId, string root, CancellationToken token)
    {
        int written = 0;

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            foreach (WorkIndexEntry entry in _storage.Entries(workId, domain.Key))
            {
                token.ThrowIfCancellationRequested();

                string body = Describe(workId, domain.Key, entry);

                if (body.Length == 0)
                {
                    continue;
                }

                string directory = Path.Combine(root, WorksText.ExportDesign, Clean(domain.Name, domain.Key));

                if (Save(directory, Clean(entry.Title, entry.Id), body))
                {
                    written++;
                }
            }
        }

        return written;
    }

    private string Describe(string workId, string domainKey, WorkIndexEntry entry)
    {
        IReadOnlyDictionary<string, JsonElement> values = _entries.Read(workId, domainKey, entry.Id);

        if (!values.Any(pair => WorkFields.Find(domainKey, pair.Key)?.Fill != WorkFieldFill.System))
        {
            return string.Empty;
        }

        StringBuilder body = new();

        body.AppendLine(entry.Title);

        foreach (WorkFieldGroup group in WorkFields.Grouped(domainKey))
        {
            List<string> lines = [];

            foreach (WorkFieldRow row in group.Rows)
            {
                if (values.TryGetValue(row.Key, out JsonElement value)
                    && Flatten(row, value) is { Length: > 0 } text)
                {
                    lines.Add(row.Name + WorksText.ExportSeparator + text);
                }
            }

            if (lines.Count == 0)
            {
                continue;
            }

            body.AppendLine();
            body.AppendLine(group.Name);

            foreach (string line in lines)
            {
                body.AppendLine(line);
            }
        }

        return body.ToString();
    }

    private static string Flatten(WorkFieldRow? row, JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => WorkFieldText.Named(row, value.GetString() ?? string.Empty),
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.Array => string.Join(
                WorksText.ExportJoin,
                value.EnumerateArray().Select(item => Flatten(row, item))),
            JsonValueKind.Object => string.Join(
                WorksText.ExportJoin,
                value
                    .EnumerateObject()
                    .Select(property => Flatten(
                        WorkFieldText.Child(row, property.Name),
                        property.Value))),
            _ => string.Empty
        };
    }

    private IReadOnlyList<WorkIndexEntry> Ordered(string workId, string domainKey, string? parentId)
    {
        return
        [
            .. _storage
                .Entries(workId, domainKey)
                .Where(entry => parentId is null || entry.ParentId == parentId)
                .OrderBy(entry => entry.Order)
                .ThenBy(entry => entry.Id, StringComparer.Ordinal)
        ];
    }

    private bool Save(string directory, string name, string body)
    {
        try
        {
            Directory.CreateDirectory(directory);

            File.WriteAllText(Path.Combine(directory, name + WorkLayout.ManuscriptExtension), body, Encoding);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "导出这一份没写成：{Directory} {Name}", directory, name);

            return false;
        }
    }
}
