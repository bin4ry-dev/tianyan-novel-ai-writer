using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkWatermarkFile))]
internal sealed partial class WorkWatermarkJson : JsonSerializerContext
{
}

public sealed class WorkWatermarkFile
{
    public Dictionary<string, Dictionary<string, int>> Seen { get; set; } = new(StringComparer.Ordinal);
}

public sealed record WorkLagging(string DomainKey, string UpstreamKey, IReadOnlyList<string> EntryIds);

public static class WorkDigest
{
    private const char Separator = '\u001f';

    public static string Of(string domainKey, string title, IReadOnlyDictionary<string, JsonElement> fields)
    {
        StringBuilder body = new();

        body.Append(title);

        foreach (WorkFieldRow row in WorkFields.For(domainKey))
        {
            if (row.Kind == WorkFieldKind.Reference || !fields.TryGetValue(row.Key, out JsonElement value))
            {
                continue;
            }

            body.Append(Separator);
            body.Append(row.Key);
            body.Append(Separator);
            body.Append(row.Kind == WorkFieldKind.Table ? Table(row, value) : Flat(value));
        }

        return Hashed(body.ToString());
    }

    private static string Table(WorkFieldRow table, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        StringBuilder body = new();

        foreach (JsonElement row in value.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (WorkFieldRow child in table.Children)
            {
                if (child.Kind == WorkFieldKind.Reference)
                {
                    continue;
                }

                body.Append(Separator);
                body.Append(row.TryGetProperty(child.Key, out JsonElement held) ? Flat(held) : string.Empty);
            }
        }

        return body.ToString();
    }

    private static string Flat(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Array => string.Join(Separator, value.EnumerateArray().Select(Flat)),
            _ => string.Empty
        };
    }

    private static string Hashed(string body)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))[..16];
    }
}

public sealed class WorkWatermarks
{
    private static readonly JsonTypeInfo<WorkWatermarkFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkWatermarkFile>(WorkWatermarkJson.Default);

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    private readonly ILogger<WorkWatermarks> _logger;

    public WorkWatermarks(WorkStorage storage, IJsonStore store, ILogger<WorkWatermarks> logger)
    {
        _storage = storage;
        _store = store;
        _logger = logger;
    }

    public IReadOnlyList<WorkLagging> Lagging(string workId, string domainKey)
    {
        WorkWatermarkFile file = Read(workId);
        List<WorkLagging> lagging = [];

        foreach (string upstream in WorkDomains.Requires(domainKey))
        {
            if (WorkDomains.Find(upstream) is not { HasIndex: true })
            {
                continue;
            }

            int seen = Seen(file, domainKey, upstream);

            IReadOnlyList<string> changed =
            [
                .. _storage
                    .Entries(workId, upstream)
                    .Where(entry => entry.Revision > seen)
                    .OrderBy(entry => entry.Revision)
                    .Select(entry => entry.Id)
            ];

            if (changed.Count > 0)
            {
                lagging.Add(new WorkLagging(domainKey, upstream, changed));
            }
        }

        return lagging;
    }

    public void Settle(string workId, string domainKey)
    {
        WorkWatermarkFile file = Read(workId);

        if (!file.Seen.TryGetValue(domainKey, out Dictionary<string, int>? seen))
        {
            seen = new Dictionary<string, int>(StringComparer.Ordinal);
            file.Seen[domainKey] = seen;
        }

        foreach (string upstream in WorkDomains.Requires(domainKey))
        {
            if (WorkDomains.Find(upstream) is { HasIndex: true })
            {
                seen[upstream] = Newest(workId, upstream);
            }
        }

        Write(workId, file);
    }

    public void Begin(string workId, string domainKey)
    {
        IReadOnlyList<string> upstreams =
        [
            .. WorkDomains.Requires(domainKey).Where(upstream => WorkDomains.Find(upstream) is { HasIndex: true })
        ];

        if (upstreams.Count == 0)
        {
            return;
        }

        Dictionary<string, int> seen = new(StringComparer.Ordinal);

        foreach (string upstream in upstreams)
        {
            seen[upstream] = Newest(workId, upstream);
        }

        WorkWatermarkFile file = Read(workId);

        if (!file.Seen.ContainsKey(domainKey) && seen.Values.All(revision => revision == 0))
        {
            return;
        }

        file.Seen[domainKey] = seen;

        Write(workId, file);
    }

    public void Align(WorkLagging aligned, string workId)
    {
        if (!WorkDomains.Requires(aligned.DomainKey).Contains(aligned.UpstreamKey, StringComparer.Ordinal)
            || WorkDomains.Find(aligned.UpstreamKey) is not { HasIndex: true })
        {
            return;
        }

        WorkWatermarkFile file = Read(workId);
        int was = Seen(file, aligned.DomainKey, aligned.UpstreamKey);
        HashSet<string> examined = new(aligned.EntryIds, StringComparer.Ordinal);
        int reached = was;

        foreach (WorkIndexEntry entry in _storage
            .Entries(workId, aligned.UpstreamKey)
            .Where(entry => entry.Revision > was)
            .OrderBy(entry => entry.Revision))
        {
            if (!examined.Contains(entry.Id))
            {
                break;
            }

            reached = entry.Revision;
        }

        if (reached == was)
        {
            return;
        }

        if (!file.Seen.TryGetValue(aligned.DomainKey, out Dictionary<string, int>? seen))
        {
            seen = new Dictionary<string, int>(StringComparer.Ordinal);
            file.Seen[aligned.DomainKey] = seen;
        }

        seen[aligned.UpstreamKey] = reached;

        Write(workId, file);
    }

    public void SettleAll(string workId)
    {
        WorkWatermarkFile file = Read(workId);

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            if (WorkDomains.Requires(domain.Key).Count == 0)
            {
                continue;
            }

            if (!file.Seen.TryGetValue(domain.Key, out Dictionary<string, int>? seen))
            {
                seen = new Dictionary<string, int>(StringComparer.Ordinal);
                file.Seen[domain.Key] = seen;
            }

            foreach (string upstream in WorkDomains.Requires(domain.Key))
            {
                if (WorkDomains.Find(upstream) is { HasIndex: true })
                {
                    seen[upstream] = Newest(workId, upstream);
                }
            }
        }

        Write(workId, file);
    }

    private int Newest(string workId, string domainKey)
    {
        int newest = 0;

        foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
        {
            if (entry.Revision > newest)
            {
                newest = entry.Revision;
            }
        }

        return newest;
    }

    private static int Seen(WorkWatermarkFile file, string domainKey, string upstreamKey)
    {
        return file.Seen.TryGetValue(domainKey, out Dictionary<string, int>? seen)
            && seen.TryGetValue(upstreamKey, out int revision)
                ? revision
                : 0;
    }

    private WorkWatermarkFile Read(string workId)
    {
        return _store.Read(_storage.Layout.WatermarkFile(workId), TypeInfo) ?? new WorkWatermarkFile();
    }

    private void Write(string workId, WorkWatermarkFile file)
    {
        try
        {
            _storage.TryWrite(workId, () =>
                _store.Write(_storage.Layout.WatermarkFile(workId), file, TypeInfo));
        }
        catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "作品 {WorkId} 的上游水位没能写进去", workId);
        }
    }

    public static string Count(int number)
    {
        return number.ToString(CultureInfo.InvariantCulture);
    }
}
