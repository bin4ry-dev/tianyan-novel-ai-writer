using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Numerics;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(WorkVectorFile))]
internal sealed partial class WorkVectorJson : JsonSerializerContext
{
}

public sealed class WorkVectorRow
{
    public string Chapter { get; set; } = string.Empty;

    public int Position { get; set; }

    public string Data { get; set; } = string.Empty;

    public float Scale { get; set; }
}

public sealed class WorkVectorFile
{
    public string Stamp { get; set; } = string.Empty;

    public List<WorkVectorRow> Rows { get; set; } = [];
}

public sealed record WorkChunk(string Chapter, int Position, string Text);

public sealed record WorkVectorProgress(int Done, int Total);

public sealed record WorkVectorHit(string Chapter, int Position, float Score);

public sealed class WorkVectors
{
    private static readonly JsonTypeInfo<WorkVectorFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkVectorFile>(WorkVectorJson.Default);

    private readonly WorkStorage _storage;

    private readonly IWorkEmbeddings _embeddings;

    private readonly WorkManuscript _manuscript;

    private readonly IJsonStore _store;

    private readonly ConcurrentDictionary<string, WorkVectorFile> _files =
        new(StringComparer.OrdinalIgnoreCase);

    public WorkVectors(
        WorkStorage storage,
        IWorkEmbeddings embeddings,
        WorkManuscript manuscript,
        IJsonStore store)
    {
        _storage = storage;
        _embeddings = embeddings;
        _manuscript = manuscript;
        _store = store;

        storage.OnForget((Action)Forget);
        storage.OnForget((Action<string>)Forget);
        embeddings.Changed += Forget;
    }

    public WorkEmbeddingStamp Stamp => _embeddings.Stamp;

    public async Task<bool> IndexAsync(
        string workId,
        string volumeId,
        string chapterId,
        string prose,
        CancellationToken token = default)
    {
        if (!_embeddings.Stamp.IsKnown || volumeId.Length == 0 || prose.Length == 0)
        {
            return false;
        }

        long revision = _embeddings.Revision;
        IReadOnlyList<WorkChunk> chunks = Split(chapterId, prose);

        if (chunks.Count == 0)
        {
            return false;
        }

        IReadOnlyList<float[]> parts = await _embeddings.EncodeAsync(
            [.. chunks.Select(chunk => chunk.Text)],
            WorkEmbeddingKind.Passage,
            token);

        if (parts.Count != chunks.Count || revision != _embeddings.Revision)
        {
            return false;
        }

        IReadOnlyList<float[]> whole = await _embeddings.EncodeAsync(
            [Head(prose)],
            WorkEmbeddingKind.Passage,
            token);

        return Replace(workId, volumeId, chapterId, parts, whole.Count == 0 ? null : whole[0],
            _embeddings.Stamp, revision);
    }

    public async Task<int> RefillAsync(
        string workId,
        IProgress<WorkVectorProgress>? progress = null,
        CancellationToken token = default)
    {
        IReadOnlyList<string> absent = Absent(workId);

        if (absent.Count == 0)
        {
            return 0;
        }

        Dictionary<string, string> volumes = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (chapter.ParentId is { Length: > 0 } parent)
            {
                volumes[chapter.Id] = parent;
            }
        }

        int done = 0;
        int built = 0;

        progress?.Report(new WorkVectorProgress(0, absent.Count));

        foreach (string chapterId in absent)
        {
            token.ThrowIfCancellationRequested();

            if (volumes.TryGetValue(chapterId, out string? volumeId)
                && await IndexAsync(workId, volumeId, chapterId, _manuscript.Read(workId, chapterId), token))
            {
                built++;
            }

            done++;

            progress?.Report(new WorkVectorProgress(done, absent.Count));
        }

        return built;
    }

    private static string Head(string prose)
    {
        return prose.Length <= WorkLedgerThresholds.ChunkChars
            ? prose
            : prose[..WorkLedgerThresholds.ChunkChars];
    }

    public static IReadOnlyList<WorkChunk> Split(string chapterId, string prose)
    {
        if (chapterId.Length == 0 || prose.Length == 0)
        {
            return [];
        }

        List<string> bodies = [];
        StringBuilder pending = new();

        foreach (string paragraph in prose
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (pending.Length > 0)
            {
                pending.Append('\n');
            }

            pending.Append(paragraph);

            if (pending.Length < WorkLedgerThresholds.ChunkChars)
            {
                continue;
            }

            bodies.Add(pending.ToString());
            pending.Clear();
        }

        if (pending.Length > 0)
        {
            if (bodies.Count == 0 || pending.Length >= WorkLedgerThresholds.ChunkFloor)
            {
                bodies.Add(pending.ToString());
            }
            else
            {
                bodies[^1] = string.Concat(bodies[^1], "\n", pending.ToString());
            }
        }

        List<WorkChunk> chunks = new(bodies.Count);

        for (int position = 0; position < bodies.Count; position++)
        {
            string body = position == 0
                ? bodies[position]
                : string.Concat(Tail(bodies[position - 1], WorkLedgerThresholds.ChunkOverlap), bodies[position]);

            chunks.Add(new WorkChunk(chapterId, position, body));
        }

        return chunks;
    }

    private static string Tail(string body, int length)
    {
        return body.Length <= length ? body : body[^length..];
    }

    public bool Replace(
        string workId,
        string volumeId,
        string chapterId,
        IReadOnlyList<float[]> chunks,
        float[]? chapter)
    {
        long revision = _embeddings.Revision;
        return Replace(workId, volumeId, chapterId, chunks, chapter, _embeddings.Stamp, revision);
    }

    private bool Replace(
        string workId,
        string volumeId,
        string chapterId,
        IReadOnlyList<float[]> chunks,
        float[]? chapter,
        WorkEmbeddingStamp stamp,
        long revision)
    {
        if (!stamp.IsKnown)
        {
            return false;
        }

        lock (Gate(workId))
        {
            if (revision != _embeddings.Revision)
            {
                return false;
            }

            int width = stamp.Width;
            WorkVectorFile shard = Copy(File(workId, _storage.Layout.ChunkVectorFile(workId, volumeId)));

            if (!WorkEmbeddingStamp.Same(stamp, shard.Stamp))
            {
                shard = new WorkVectorFile();
            }

            int chunked = shard.Rows.RemoveAll(row => string.Equals(row.Chapter, chapterId, StringComparison.Ordinal));

            for (int position = 0; position < chunks.Count; position++)
            {
                if (Pack(chapterId, position, chunks[position], width) is { } row)
                {
                    shard.Rows.Add(row);
                }
            }

            Save(workId, _storage.Layout.ChunkVectorFile(workId, volumeId), shard, stamp);

            WorkVectorFile heads = Copy(File(workId, _storage.Layout.ChapterVectorFile(workId)));

            if (!WorkEmbeddingStamp.Same(stamp, heads.Stamp))
            {
                heads = new WorkVectorFile();
            }

            int headed = heads.Rows.RemoveAll(row => string.Equals(row.Chapter, chapterId, StringComparison.Ordinal));

            if (chapter is not null && Pack(chapterId, 0, chapter, width) is { } head)
            {
                heads.Rows.Add(head);
            }

            Save(workId, _storage.Layout.ChapterVectorFile(workId), heads, stamp);

            if (revision != _embeddings.Revision)
            {
                _files.TryRemove(_storage.Layout.ChunkVectorFile(workId, volumeId), out _);
                _files.TryRemove(_storage.Layout.ChapterVectorFile(workId), out _);

                return false;
            }

            if (headed > 0 && chunked == 0)
            {
                Sweep(workId, chapterId, volumeId);
            }

            return true;
        }
    }

    public bool Erase(string workId, string volumeId, string chapterId)
    {
        lock (Gate(workId))
        {
            bool chunked = Drop(workId, _storage.Layout.ChunkVectorFile(workId, volumeId), chapterId);
            bool headed = Drop(workId, _storage.Layout.ChapterVectorFile(workId), chapterId);

            if (headed && !chunked)
            {
                chunked = Sweep(workId, chapterId, volumeId);
            }

            return chunked || headed;
        }
    }

    public bool Discard(string workId, string volumeId)
    {
        if (volumeId.Length == 0)
        {
            return false;
        }

        lock (Gate(workId))
        {
            string path = _storage.Layout.ChunkVectorFile(workId, volumeId);
            WorkVectorFile? stored = _store.Read(path, TypeInfo);

            _storage.TryWrite(workId, () => _store.Delete(path));
            _files.TryRemove(path, out _);

            if (stored is null)
            {
                return false;
            }

            HashSet<string> carried = new(stored.Rows.Select(row => row.Chapter), StringComparer.Ordinal);

            foreach (WorkIndexEntry survivor in _storage.Entries(workId, WorkDomains.ChapterKey))
            {
                if (carried.Contains(survivor.Id) && survivor.ParentId is { Length: > 0 } home)
                {
                    Rehome(workId, survivor.Id, stored, home);
                }
            }

            return true;
        }
    }

    private void Rehome(string workId, string chapterId, WorkVectorFile leaving, string homeVolumeId)
    {
        string target = _storage.Layout.ChunkVectorFile(workId, homeVolumeId);
        WorkVectorFile landing = _store.Read(target, TypeInfo) ?? new WorkVectorFile { Stamp = leaving.Stamp };

        if (landing.Rows.Exists(row => string.Equals(row.Chapter, chapterId, StringComparison.Ordinal)))
        {
            return;
        }

        if (!string.Equals(landing.Stamp, leaving.Stamp, StringComparison.Ordinal))
        {
            Drop(workId, _storage.Layout.ChapterVectorFile(workId), chapterId);

            return;
        }

        landing.Rows.AddRange(leaving.Rows.Where(row => string.Equals(row.Chapter, chapterId, StringComparison.Ordinal)));

        Settle(workId, target, landing);
    }

    private bool Sweep(string workId, string chapterId, string keptVolumeId)
    {
        bool swept = false;

        foreach (WorkIndexEntry volume in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            if (string.Equals(volume.Id, keptVolumeId, StringComparison.Ordinal))
            {
                continue;
            }

            swept |= Drop(workId, _storage.Layout.ChunkVectorFile(workId, volume.Id), chapterId);
        }

        return swept;
    }

    public IReadOnlyList<string> Absent(string workId)
    {
        if (!_embeddings.Stamp.IsKnown)
        {
            return [];
        }

        HashSet<string> covered = new(
            Rows(workId, _storage.Layout.ChapterVectorFile(workId)).Select(row => row.Chapter),
            StringComparer.Ordinal);

        List<string> absent =
        [
            .. _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .Where(chapter => chapter.ParentId is { Length: > 0 })
                .Where(chapter => !covered.Contains(chapter.Id))
                .Select(chapter => chapter.Id)
        ];

        absent.Sort(StringComparer.Ordinal);

        return absent;
    }

    public int Count(string workId)
    {
        return Rows(workId, _storage.Layout.ChapterVectorFile(workId)).Count;
    }

    public IReadOnlyList<WorkVectorHit> Chapters(string workId, float[] query, int topK)
    {
        return Best(Rows(workId, _storage.Layout.ChapterVectorFile(workId)), query, topK, null);
    }

    public IReadOnlyList<WorkVectorHit> Chunks(
        string workId,
        float[] query,
        IReadOnlySet<string> chapters,
        int topK)
    {
        if (chapters.Count == 0)
        {
            return [];
        }

        List<WorkVectorRow> gathered = [];

        foreach (WorkIndexEntry volume in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            gathered.AddRange(Rows(workId, _storage.Layout.ChunkVectorFile(workId, volume.Id)));
        }

        return Best(gathered, query, topK, chapters);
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

    private static IReadOnlyList<WorkVectorHit> Best(
        IReadOnlyList<WorkVectorRow> rows,
        float[] query,
        int topK,
        IReadOnlySet<string>? kept)
    {
        if (rows.Count == 0 || query.Length == 0 || topK <= 0)
        {
            return [];
        }

        PriorityQueue<WorkVectorHit, float> heap = new(topK + 1);

        foreach (WorkVectorRow row in rows)
        {
            if (kept is not null && !kept.Contains(row.Chapter))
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
                heap.Enqueue(new WorkVectorHit(row.Chapter, row.Position, score), score);

                continue;
            }

            if (heap.TryPeek(out _, out float weakest) && score > weakest)
            {
                heap.Dequeue();
                heap.Enqueue(new WorkVectorHit(row.Chapter, row.Position, score), score);
            }
        }

        WorkVectorHit[] found = new WorkVectorHit[heap.Count];

        for (int index = found.Length - 1; index >= 0; index--)
        {
            found[index] = heap.Dequeue();
        }

        return found;
    }

    private static WorkVectorRow? Pack(string chapterId, int position, float[] vector, int width)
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

        return new WorkVectorRow
        {
            Chapter = chapterId,
            Position = position,
            Data = Convert.ToBase64String(raw),
            Scale = scale
        };
    }

    private static float[] Unpack(WorkVectorRow row)
    {
        if (row.Data.Length == 0 || row.Scale <= 0f)
        {
            return [];
        }

        byte[] raw = Convert.FromBase64String(row.Data);
        return VectorMath.Restore(MemoryMarshal.Cast<byte, sbyte>(raw), row.Scale);
    }

    private bool Drop(string workId, string path, string chapterId)
    {
        WorkVectorFile? stored = _store.Read(path, TypeInfo);

        if (stored is null
            || stored.Rows.RemoveAll(row => string.Equals(row.Chapter, chapterId, StringComparison.Ordinal)) == 0)
        {
            return false;
        }

        Settle(workId, path, stored);

        return true;
    }

    private void Settle(string workId, string path, WorkVectorFile stored)
    {
        if (stored.Rows.Count == 0)
        {
            _storage.TryWrite(workId, () => _store.Delete(path));
            _files.TryRemove(path, out _);

            return;
        }

        Write(workId, path, stored);

        if (WorkEmbeddingStamp.Same(_embeddings.Stamp, stored.Stamp))
        {
            _files[path] = stored;
        }
        else
        {
            _files.TryRemove(path, out _);
        }
    }

    private IReadOnlyList<WorkVectorRow> Rows(string workId, string path)
    {
        return File(workId, path).Rows;
    }

    private WorkVectorFile File(string workId, string path)
    {
        if (_files.TryGetValue(path, out WorkVectorFile? cached)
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

            WorkVectorFile read = _store.Read(path, TypeInfo) ?? new WorkVectorFile();

            if (!WorkEmbeddingStamp.Same(_embeddings.Stamp, read.Stamp))
            {
                read = new WorkVectorFile { Stamp = _embeddings.Stamp.Text };
            }

            _files[path] = read;

            return read;
        }
    }

    private static WorkVectorFile Copy(WorkVectorFile file)
    {
        return new WorkVectorFile { Stamp = file.Stamp, Rows = [.. file.Rows] };
    }

    private void Save(string workId, string path, WorkVectorFile file, WorkEmbeddingStamp stamp)
    {
        file.Stamp = stamp.IsMeasured && file.Stamp.Length > 0 && WorkEmbeddingStamp.Same(stamp, file.Stamp)
            ? file.Stamp
            : stamp.Text;

        Write(workId, path, file);

        if (WorkEmbeddingStamp.Same(_embeddings.Stamp, file.Stamp))
        {
            _files[path] = file;
        }
    }

    private void Write(string workId, string path, WorkVectorFile file)
    {
        file.Rows.Sort(Order);

        _storage.TryWrite(workId, () => _store.Write(path, file, TypeInfo));
    }

    private static int Order(WorkVectorRow left, WorkVectorRow right)
    {
        int byChapter = string.CompareOrdinal(left.Chapter, right.Chapter);

        return byChapter != 0 ? byChapter : left.Position.CompareTo(right.Position);
    }

    private object Gate(string workId)
    {
        return _storage.Gate(workId);
    }
}
