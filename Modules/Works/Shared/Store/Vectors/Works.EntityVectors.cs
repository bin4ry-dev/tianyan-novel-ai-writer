using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Numerics;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(WorkEntityVectorFile))]
internal sealed partial class WorkEntityVectorJson : JsonSerializerContext
{
}

public sealed class WorkEntityVectorRow
{
    public string Entry { get; set; } = string.Empty;

    public string Data { get; set; } = string.Empty;

    public float Scale { get; set; }
}

public sealed class WorkEntityVectorFile
{
    public string Stamp { get; set; } = string.Empty;

    public List<WorkEntityVectorRow> Rows { get; set; } = [];
}

public sealed record WorkEntityRef(string Domain, string Entry);

public sealed record WorkEntityHit(string Domain, string Entry, float Score);

public sealed record WorkEntitySearch(IReadOnlyList<WorkEntityHit> Hits)
{
    public GenerationDiagnostic? Diagnostic { get; init; }
}

public sealed class WorkEntityVectors
{
    private static readonly JsonTypeInfo<WorkEntityVectorFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkEntityVectorFile>(WorkEntityVectorJson.Default);

    private readonly WorkStorage _storage;

    private readonly IWorkEmbeddings _embeddings;

    private readonly WorkEntries _entries;

    private readonly IJsonStore _store;

    private readonly ConcurrentDictionary<string, WorkEntityVectorFile> _files =
        new(StringComparer.OrdinalIgnoreCase);

    public WorkEntityVectors(
        WorkStorage storage,
        IWorkEmbeddings embeddings,
        WorkEntries entries,
        IJsonStore store)
    {
        _storage = storage;
        _embeddings = embeddings;
        _entries = entries;
        _store = store;

        storage.OnForget((Action)Forget);
        storage.OnForget((Action<string>)Forget);
        embeddings.Changed += Forget;
    }

    public WorkEmbeddingStamp Stamp => _embeddings.Stamp;

    public async Task<bool> IndexAsync(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        if (!_embeddings.Stamp.IsKnown || !WorkEntityProjection.Covers(domainKey) || entryId.Length == 0)
        {
            return false;
        }

        WorkIndexEntry? row = _storage
            .Entries(workId, domainKey)
            .FirstOrDefault(entry => string.Equals(entry.Id, entryId, StringComparison.Ordinal));

        if (row is null)
        {
            Erase(workId, domainKey, entryId);

            return false;
        }

        string text = WorkEntityProjection.Text(domainKey, row.Title, _entries.Read(workId, domainKey, entryId));

        if (text.Length == 0)
        {
            Erase(workId, domainKey, entryId);

            return false;
        }

        long revision = _embeddings.Revision;
        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync(
            [text],
            WorkEmbeddingKind.Passage,
            token);

        return encoded.Count > 0 && Replace(workId, domainKey, entryId, encoded[0], _embeddings.Stamp, revision);
    }

    public async Task<int> IndexManyAsync(
        string workId,
        string domainKey,
        IReadOnlyList<string> entryIds,
        CancellationToken token = default)
    {
        if (!_embeddings.Stamp.IsKnown || !WorkEntityProjection.Covers(domainKey) || entryIds.Count == 0)
        {
            return 0;
        }

        IReadOnlyList<WorkIndexEntry> rows = _storage.Entries(workId, domainKey);
        List<(string Entry, string Text)> pending = [];

        foreach (string entryId in entryIds)
        {
            if (entryId.Length == 0)
            {
                continue;
            }

            WorkIndexEntry? row = rows.FirstOrDefault(entry => string.Equals(entry.Id, entryId, StringComparison.Ordinal));

            if (row is null)
            {
                Erase(workId, domainKey, entryId);

                continue;
            }

            string text = WorkEntityProjection.Text(domainKey, row.Title, _entries.Read(workId, domainKey, entryId));

            if (text.Length == 0)
            {
                Erase(workId, domainKey, entryId);

                continue;
            }

            pending.Add((entryId, text));
        }

        if (pending.Count == 0)
        {
            return 0;
        }

        long revision = _embeddings.Revision;
        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync(
            [.. pending.Select(entry => entry.Text)],
            WorkEmbeddingKind.Passage,
            token);

        if (encoded.Count != pending.Count)
        {
            return 0;
        }

        WorkEmbeddingStamp stamp = _embeddings.Stamp;

        lock (Gate(workId))
        {
            if (revision != _embeddings.Revision)
            {
                return 0;
            }

            string path = _storage.Layout.EntityVectorFile(workId, domainKey);
            WorkEntityVectorFile file = Copy(File(workId, path));

            if (!WorkEmbeddingStamp.Same(stamp, file.Stamp))
            {
                file = new WorkEntityVectorFile();
            }

            int width = stamp.Width;
            int built = 0;

            for (int index = 0; index < pending.Count; index++)
            {
                file.Rows.RemoveAll(row => string.Equals(row.Entry, pending[index].Entry, StringComparison.Ordinal));

                if (Pack(pending[index].Entry, encoded[index], width) is { } packed)
                {
                    file.Rows.Add(packed);
                    built++;
                }
            }

            Save(workId, path, file, stamp);

            if (revision != _embeddings.Revision)
            {
                _files.TryRemove(path, out _);

                return 0;
            }

            return built;
        }
    }

    public bool Replace(string workId, string domainKey, string entryId, float[] vector)
    {
        long revision = _embeddings.Revision;
        return Replace(workId, domainKey, entryId, vector, _embeddings.Stamp, revision);
    }

    private bool Replace(string workId, string domainKey, string entryId, float[] vector, WorkEmbeddingStamp stamp, long revision)
    {
        if (!stamp.IsKnown || !WorkEntityProjection.Covers(domainKey))
        {
            return false;
        }

        lock (Gate(workId))
        {
            if (revision != _embeddings.Revision)
            {
                return false;
            }

            string path = _storage.Layout.EntityVectorFile(workId, domainKey);
            WorkEntityVectorFile file = Copy(File(workId, path));

            if (!WorkEmbeddingStamp.Same(stamp, file.Stamp))
            {
                file = new WorkEntityVectorFile();
            }

            file.Rows.RemoveAll(row => string.Equals(row.Entry, entryId, StringComparison.Ordinal));

            if (Pack(entryId, vector, stamp.Width) is not { } packed)
            {
                return false;
            }

            file.Rows.Add(packed);
            Save(workId, path, file, stamp);

            if (revision != _embeddings.Revision)
            {
                _files.TryRemove(path, out _);

                return false;
            }

            return true;
        }
    }

    public bool Erase(string workId, string domainKey, string entryId)
    {
        if (!WorkEntityProjection.Covers(domainKey))
        {
            return false;
        }

        lock (Gate(workId))
        {
            return Drop(workId, _storage.Layout.EntityVectorFile(workId, domainKey), entryId);
        }
    }

    public IReadOnlyList<WorkEntityRef> Absent(string workId)
    {
        if (!_embeddings.Stamp.IsKnown)
        {
            return [];
        }

        List<WorkEntityRef> absent = [];

        foreach (string domainKey in WorkEntityProjection.Domains)
        {
            HashSet<string> covered = new(
                Rows(workId, _storage.Layout.EntityVectorFile(workId, domainKey)).Select(row => row.Entry),
                StringComparer.Ordinal);

            foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
            {
                if (!covered.Contains(entry.Id))
                {
                    absent.Add(new WorkEntityRef(domainKey, entry.Id));
                }
            }
        }

        return absent;
    }

    public int Count(string workId)
    {
        int total = 0;

        foreach (string domainKey in WorkEntityProjection.Domains)
        {
            total += Rows(workId, _storage.Layout.EntityVectorFile(workId, domainKey)).Count;
        }

        return total;
    }

    public async Task<int> RefillAsync(
        string workId,
        IProgress<WorkVectorProgress>? progress = null,
        CancellationToken token = default)
    {
        IReadOnlyList<WorkEntityRef> absent = Absent(workId);

        if (absent.Count == 0)
        {
            return 0;
        }

        int done = 0;
        int built = 0;

        progress?.Report(new WorkVectorProgress(0, absent.Count));

        foreach (WorkEntityRef entry in absent)
        {
            token.ThrowIfCancellationRequested();

            if (await IndexAsync(workId, entry.Domain, entry.Entry, token))
            {
                built++;
            }

            done++;

            progress?.Report(new WorkVectorProgress(done, absent.Count));
        }

        return built;
    }

    public IReadOnlyList<WorkEntityHit> Search(
        string workId,
        string domainKey,
        float[] query,
        int topK,
        string? excludeId = null)
    {
        if (!WorkEntityProjection.Covers(domainKey) || topK <= 0)
        {
            return [];
        }

        return Best(
            domainKey,
            Rows(workId, _storage.Layout.EntityVectorFile(workId, domainKey)),
            Narrow(query),
            topK,
            excludeId);
    }

    public async Task<IReadOnlyList<WorkEntityHit>> SearchTextAsync(
        string workId,
        string domainKey,
        string text,
        int limit,
        CancellationToken token = default)
    {
        return (await SearchTextDetailedAsync(workId, domainKey, text, limit, token)).Hits;
    }

    public async Task<WorkEntitySearch> SearchTextDetailedAsync(
        string workId,
        string domainKey,
        string text,
        int limit,
        CancellationToken token = default)
    {
        if (!WorkEntityProjection.Covers(domainKey) || text.Length == 0 || limit <= 0)
        {
            return new([]) { Diagnostic = new(GenerationCause.InvalidArguments) { Tool = GenerationTools.Search } };
        }

        if (!_embeddings.Stamp.IsKnown)
        {
            return new([])
            {
                Diagnostic = new(GenerationCause.SearchUnavailable)
                {
                    Tool = GenerationTools.Search,
                    Detail = WorkFeedback.SearchModelUnavailable
                }
            };
        }

        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync(
            [text],
            WorkEmbeddingKind.Query,
            token);

        if (encoded.Count == 0 || encoded[0].Length == 0)
        {
            return new([])
            {
                Diagnostic = new(GenerationCause.SearchUnavailable)
                {
                    Tool = GenerationTools.Search,
                    Detail = WorkFeedback.SearchEncodingUnavailable
                }
            };
        }

        return new(Search(workId, domainKey, encoded[0], limit));
    }

    public float Nearest(string workId, string domainKey, float[] query, string? excludeId = null)
    {
        IReadOnlyList<WorkEntityHit> best = Search(workId, domainKey, query, 1, excludeId);

        return best.Count == 0 ? 0f : best[0].Score;
    }

    public async Task<float> NearestAsync(
        string workId,
        string domainKey,
        string text,
        string? excludeId,
        CancellationToken token = default)
    {
        if (!_embeddings.Stamp.IsKnown || !WorkEntityProjection.Covers(domainKey) || text.Length == 0)
        {
            return 0f;
        }

        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync(
            [text],
            WorkEmbeddingKind.Passage,
            token);

        return encoded.Count == 0 || encoded[0].Length == 0
            ? 0f
            : Nearest(workId, domainKey, encoded[0], excludeId);
    }

    public void Forget()
    {
        _files.Clear();
    }

    public void Forget(string workId)
    {
        lock (Gate(workId))
        {
            string prefix = Path.TrimEndingDirectorySeparator(_storage.Layout.IndexDirectory(workId)) + Path.DirectorySeparatorChar;

            foreach (string path in _files.Keys)
            {
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    _files.TryRemove(path, out _);
                }
            }
        }
    }

    private float[] Narrow(float[] query)
    {
        return query.Length == 0 ? query : VectorMath.Shrink(query, _embeddings.Stamp.Width);
    }

    private static IReadOnlyList<WorkEntityHit> Best(
        string domainKey,
        IReadOnlyList<WorkEntityVectorRow> rows,
        float[] query,
        int topK,
        string? excludeId)
    {
        if (rows.Count == 0 || query.Length == 0 || topK <= 0)
        {
            return [];
        }

        PriorityQueue<WorkEntityHit, float> heap = new(topK + 1);

        foreach (WorkEntityVectorRow row in rows)
        {
            if (excludeId is { Length: > 0 } self && string.Equals(row.Entry, self, StringComparison.Ordinal))
            {
                continue;
            }

            float[] stored = Unpack(row);

            if (stored.Length != query.Length)
            {
                continue;
            }

            float score = VectorMath.Dot(query, stored);

            if (heap.Count < topK)
            {
                heap.Enqueue(new WorkEntityHit(domainKey, row.Entry, score), score);

                continue;
            }

            if (heap.TryPeek(out _, out float weakest) && score > weakest)
            {
                heap.Dequeue();
                heap.Enqueue(new WorkEntityHit(domainKey, row.Entry, score), score);
            }
        }

        WorkEntityHit[] found = new WorkEntityHit[heap.Count];

        for (int index = found.Length - 1; index >= 0; index--)
        {
            found[index] = heap.Dequeue();
        }

        return found;
    }

    private static WorkEntityVectorRow? Pack(string entryId, float[] vector, int width)
    {
        if (vector.Length == 0)
        {
            return null;
        }

        float[] kept = VectorMath.Shrink(vector, width);
        (sbyte[] quantized, float scale) = VectorMath.Quantize(kept);

        if (scale <= 0f)
        {
            return null;
        }

        byte[] raw = new byte[quantized.Length];

        for (int index = 0; index < quantized.Length; index++)
        {
            raw[index] = (byte)quantized[index];
        }

        return new WorkEntityVectorRow
        {
            Entry = entryId,
            Data = Convert.ToBase64String(raw),
            Scale = scale
        };
    }

    private static float[] Unpack(WorkEntityVectorRow row)
    {
        if (row.Data.Length == 0 || row.Scale <= 0f)
        {
            return [];
        }

        byte[] raw = Convert.FromBase64String(row.Data);
        sbyte[] quantized = new sbyte[raw.Length];

        for (int index = 0; index < raw.Length; index++)
        {
            quantized[index] = (sbyte)raw[index];
        }

        return VectorMath.Restore(quantized, row.Scale);
    }

    private bool Drop(string workId, string path, string entryId)
    {
        WorkEntityVectorFile file = Copy(File(workId, path));

        if (file.Rows.RemoveAll(row => string.Equals(row.Entry, entryId, StringComparison.Ordinal)) == 0)
        {
            return false;
        }

        Save(workId, path, file);

        return true;
    }

    private IReadOnlyList<WorkEntityVectorRow> Rows(string workId, string path)
    {
        return File(workId, path).Rows;
    }

    private WorkEntityVectorFile File(string workId, string path)
    {
        if (_files.TryGetValue(path, out WorkEntityVectorFile? cached)
            && WorkEmbeddingStamp.Same(_embeddings.Stamp, cached.Stamp))
        {
            return cached;
        }

        lock (Gate(workId))
        {
            if (_files.TryGetValue(path, out cached)
                && WorkEmbeddingStamp.Same(_embeddings.Stamp, cached.Stamp))
            {
                return cached;
            }

            WorkEntityVectorFile read = _store.Read(path, TypeInfo) ?? new WorkEntityVectorFile();

            if (!WorkEmbeddingStamp.Same(_embeddings.Stamp, read.Stamp))
            {
                read = new WorkEntityVectorFile { Stamp = _embeddings.Stamp.Text };
            }

            _files[path] = read;

            return read;
        }
    }

    private static WorkEntityVectorFile Copy(WorkEntityVectorFile file)
    {
        return new WorkEntityVectorFile { Stamp = file.Stamp, Rows = [.. file.Rows] };
    }

    private void Save(string workId, string path, WorkEntityVectorFile file, WorkEmbeddingStamp? captured = null)
    {
        WorkEmbeddingStamp stamp = captured ?? _embeddings.Stamp;
        file.Stamp = stamp.IsMeasured && file.Stamp.Length > 0 && WorkEmbeddingStamp.Same(stamp, file.Stamp)
            ? file.Stamp
            : stamp.Text;
        file.Rows.Sort(static (left, right) => string.CompareOrdinal(left.Entry, right.Entry));

        _storage.TryWrite(workId, () => _store.Write(path, file, TypeInfo));

        if (WorkEmbeddingStamp.Same(_embeddings.Stamp, file.Stamp))
        {
            _files[path] = file;
        }
    }

    private object Gate(string workId)
    {
        return _storage.Gate(workId);
    }
}
