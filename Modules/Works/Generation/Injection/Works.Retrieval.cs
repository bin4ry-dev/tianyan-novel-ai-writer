using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Modules.Works;

public sealed record WorkRecallQuota(int Foreshadowing, int Character, int General, int Sightings)
{
    public static WorkRecallQuota Table { get; } = new(
        WorkLedgerThresholds.RecallForeshadowChapters,
        WorkLedgerThresholds.RecallCharacterChapters,
        WorkLedgerThresholds.RecallGeneralChapters,
        WorkLedgerThresholds.FirstSightEntries);

    public int Total => Foreshadowing + Character + General;

    public bool Idle => Total + Sightings <= 0;
}

public sealed record WorkRecallQuery
{
    public string Chapter { get; init; } = string.Empty;

    public IReadOnlyList<string> Foreshadowings { get; init; } = [];

    public IReadOnlyList<string> Characters { get; init; } = [];

    public string Plan { get; init; } = string.Empty;

    public WorkRecallQuota Quota { get; init; } = WorkRecallQuota.Table;
}

public sealed record WorkRecallResult(IReadOnlyList<string> Recall, IReadOnlyList<string> Sightings)
{
    public static WorkRecallResult Empty { get; } = new([], []);
}

public sealed class WorkRetrieval
{
    private enum Band
    {
        Foreshadowing,
        Character,
        General
    }

    private readonly WorkStorage _storage;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkVectors _vectors;

    private readonly WorkManuscript _manuscript;

    private readonly IWorkEmbeddings _embeddings;

    public WorkRetrieval(
        WorkStorage storage,
        WorkLedgerStore ledger,
        WorkVectors vectors,
        WorkManuscript manuscript,
        IWorkEmbeddings embeddings)
    {
        _storage = storage;
        _ledger = ledger;
        _vectors = vectors;
        _manuscript = manuscript;
        _embeddings = embeddings;
    }

    public async Task<WorkRecallResult> ReapAsync(
        string workId,
        WorkRecallQuery query,
        CancellationToken token = default)
    {
        if (query.Quota.Idle || query.Chapter.Length == 0)
        {
            return WorkRecallResult.Empty;
        }

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = _ledger.Trail(workId);
        IReadOnlyDictionary<string, string> names = _ledger.Naming(workId);
        Dictionary<string, IReadOnlyList<WorkChunk>> split = new(StringComparer.Ordinal);

        Dictionary<Band, IReadOnlyList<string>> asked = new()
        {
            [Band.Foreshadowing] = query.Foreshadowings,
            [Band.Character] = query.Characters,
            [Band.General] = []
        };

        Dictionary<string, double> fused = new(StringComparer.Ordinal);
        Dictionary<string, Band> bands = new(StringComparer.Ordinal);
        Dictionary<string, int> spots = new(StringComparer.Ordinal);

        string previous = Ahead(workId, query.Chapter);

        bool Barred(string chapter)
        {
            return string.CompareOrdinal(chapter, query.Chapter) >= 0
                || (previous.Length > 0 && string.Equals(chapter, previous, StringComparison.Ordinal));
        }

        foreach ((Band band, IReadOnlyList<string> ids) in asked)
        {
            token.ThrowIfCancellationRequested();

            IReadOnlyList<string> hit = Named(trail, ids, Barred, Quota(query.Quota, band) * 3);

            Fuse(fused, bands, band, hit);
        }

        string[] words = Words(names, query);
        IReadOnlyList<string> candidates = [.. fused.Keys];

        foreach ((Band band, IReadOnlyList<string> ids) in asked)
        {
            token.ThrowIfCancellationRequested();

            float[] vector = await AskAsync(band, ids, names, query, token);

            if (vector.Length == 0)
            {
                continue;
            }

            IReadOnlyList<WorkVectorHit> coarse = _vectors.Chapters(
                workId,
                vector,
                WorkLedgerThresholds.CoarseChapters);

            HashSet<string> reach = new(
                coarse.Select(hit => hit.Chapter).Where(chapter => !Barred(chapter)),
                StringComparer.Ordinal);

            if (reach.Count == 0)
            {
                continue;
            }

            IReadOnlyList<WorkVectorHit> fine = _vectors.Chunks(
                workId,
                vector,
                reach,
                Quota(query.Quota, band) * 3);

            Fuse(fused, bands, band, [.. fine.Select(hit => hit.Chapter)]);

            foreach (WorkVectorHit hit in fine)
            {
                spots.TryAdd(hit.Chapter, hit.Position);
            }

            candidates = [.. candidates.Union(reach, StringComparer.Ordinal)];
        }

        Dictionary<string, int> placed = Scored(workId, candidates, words, fused, bands, split, token);

        foreach ((string chapter, int position) in placed)
        {
            spots[chapter] = position;
        }

        List<string> recall = [];

        foreach (string chapter in Picked(fused, bands, query.Quota))
        {
            token.ThrowIfCancellationRequested();

            if (Excerpt(workId, chapter, spots.TryGetValue(chapter, out int spot) ? spot : 0, split) is { Length: > 0 } text)
            {
                recall.Add(string.Concat(chapter, " ", text));
            }
        }

        return new WorkRecallResult(recall, await SightedAsync(workId, query, names, trail, split, token));
    }

    private IReadOnlyList<WorkChunk> Chunked(
        string workId,
        string chapter,
        Dictionary<string, IReadOnlyList<WorkChunk>> split)
    {
        if (split.TryGetValue(chapter, out IReadOnlyList<WorkChunk>? chunks))
        {
            return chunks;
        }

        string prose = _manuscript.Read(workId, chapter);

        chunks = prose.Length == 0 ? [] : WorkVectors.Split(chapter, prose);
        split[chapter] = chunks;

        return chunks;
    }

    private Dictionary<string, int> Scored(
        string workId,
        IReadOnlyList<string> candidates,
        string[] words,
        Dictionary<string, double> fused,
        Dictionary<string, Band> bands,
        Dictionary<string, IReadOnlyList<WorkChunk>> split,
        CancellationToken token)
    {
        Dictionary<string, int> placed = new(StringComparer.Ordinal);

        if (words.Length == 0 || candidates.Count == 0)
        {
            return placed;
        }

        List<(string Chapter, double Score, int Position)> ranked = [];

        foreach (string chapter in candidates)
        {
            token.ThrowIfCancellationRequested();

            IReadOnlyList<WorkChunk> chunks = Chunked(workId, chapter, split);

            if (chunks.Count == 0)
            {
                continue;
            }

            double best = 0;
            int spot = 0;

            foreach (WorkChunk chunk in chunks)
            {
                double score = Weigh(chunk.Text, words);

                if (score > best)
                {
                    best = score;
                    spot = chunk.Position;
                }
            }

            if (best <= 0)
            {
                continue;
            }

            ranked.Add((chapter, best, spot));
            placed[chapter] = spot;
        }

        ranked.Sort((left, right) => right.Score.CompareTo(left.Score));

        Fuse(fused, bands, Band.General, [.. ranked.Select(row => row.Chapter)]);

        return placed;
    }

    private static double Weigh(string body, string[] words)
    {
        double score = 0;
        double length = 1.0 - Bias + (Bias * body.Length / WorkLedgerThresholds.ChunkChars);

        foreach (string word in words)
        {
            int found = Occurrences(body, word);

            if (found == 0)
            {
                continue;
            }

            score += found * (Saturation + 1) / (found + (Saturation * length));
        }

        return score;
    }

    private const double Saturation = 1.5;

    private const double Bias = 0.75;

    private static int Occurrences(string body, string word)
    {
        int found = 0;
        int index = 0;

        while ((index = body.IndexOf(word, index, StringComparison.Ordinal)) >= 0)
        {
            found++;
            index += word.Length;
        }

        return found;
    }

    private async Task<float[]> AskAsync(
        Band band,
        IReadOnlyList<string> ids,
        IReadOnlyDictionary<string, string> names,
        WorkRecallQuery query,
        CancellationToken token)
    {
        if (!_embeddings.Stamp.IsKnown || Quota(query.Quota, band) <= 0)
        {
            return [];
        }

        string text = band == Band.General
            ? query.Plan
            : string.Join(
                " ",
                ids.Select(id => names.TryGetValue(id, out string? name) ? name : string.Empty)
                    .Where(name => name.Length > 0));

        if (text.Length == 0)
        {
            return [];
        }

        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync(
            [text],
            WorkEmbeddingKind.Query,
            token);

        return encoded.Count == 0 ? [] : encoded[0];
    }

    private async Task<IReadOnlyList<string>> SightedAsync(
        string workId,
        WorkRecallQuery query,
        IReadOnlyDictionary<string, string> names,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail,
        Dictionary<string, IReadOnlyList<WorkChunk>> split,
        CancellationToken token)
    {
        if (query.Quota.Sightings <= 0)
        {
            return [];
        }

        List<string> sighted = [];

        foreach (string id in query.Characters
            .Concat(query.Foreshadowings)
            .Distinct(StringComparer.Ordinal)
            .Take(query.Quota.Sightings))
        {
            token.ThrowIfCancellationRequested();

            if (First(trail, id) is not { Length: > 0 } chapter
                || string.CompareOrdinal(chapter, query.Chapter) >= 0)
            {
                continue;
            }

            string name = names.TryGetValue(id, out string? found) ? found : id;
            int spot = await SpotAsync(workId, chapter, name, token);

            if (Excerpt(workId, chapter, spot, split) is { Length: > 0 } text)
            {
                sighted.Add(string.Concat(name, " ", chapter, " ", text));
            }
        }

        return sighted;
    }

    private async Task<int> SpotAsync(string workId, string chapter, string name, CancellationToken token)
    {
        if (!_embeddings.Stamp.IsKnown || name.Length == 0)
        {
            return 0;
        }

        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync([name], WorkEmbeddingKind.Query, token);

        if (encoded.Count == 0 || encoded[0].Length == 0)
        {
            return 0;
        }

        IReadOnlyList<WorkVectorHit> found = _vectors.Chunks(
            workId,
            encoded[0],
            new HashSet<string>(StringComparer.Ordinal) { chapter },
            1);

        return found.Count == 0 ? 0 : found[0].Position;
    }

    private static string? First(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail,
        string entityId)
    {
        string? first = null;

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> rows) in trail)
        {
            foreach (WorkLedgerEntry row in rows)
            {
                if (!Mentions(row, partitionKey, entityId))
                {
                    continue;
                }

                if (first is null || string.CompareOrdinal(row.Chapter, first) < 0)
                {
                    first = row.Chapter;
                }

                break;
            }
        }

        return first;
    }

    private static bool Mentions(WorkLedgerEntry row, string partitionKey, string entityId)
    {
        IReadOnlyList<WorkLedgerField> fields = WorkLedger.References(partitionKey);

        for (int index = 0; index < fields.Count; index++)
        {
            if (Carries(row, fields[index].Key, entityId))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Carries(WorkLedgerEntry row, string fieldKey, string entityId)
    {
        if (!row.Fields.TryGetValue(fieldKey, out System.Text.Json.JsonElement value))
        {
            return false;
        }

        if (value.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return string.Equals(value.GetString(), entityId, StringComparison.Ordinal);
        }

        if (value.ValueKind != System.Text.Json.JsonValueKind.Array)
        {
            return false;
        }

        foreach (System.Text.Json.JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == System.Text.Json.JsonValueKind.String
                && string.Equals(item.GetString(), entityId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> Named(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail,
        IReadOnlyList<string> ids,
        Func<string, bool> barred,
        int topK)
    {
        if (ids.Count == 0 || topK <= 0)
        {
            return [];
        }

        Dictionary<string, int> counted = new(StringComparer.Ordinal);

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> rows) in trail)
        {
            foreach (WorkLedgerEntry row in rows)
            {
                if (row.Chapter.Length == 0 || barred(row.Chapter))
                {
                    continue;
                }

                foreach (string id in ids)
                {
                    if (Mentions(row, partitionKey, id))
                    {
                        counted[row.Chapter] = counted.GetValueOrDefault(row.Chapter) + 1;
                    }
                }
            }
        }

        return
        [
            .. counted
                .OrderByDescending(pair => pair.Value)
                .ThenByDescending(pair => pair.Key, StringComparer.Ordinal)
                .Take(topK)
                .Select(pair => pair.Key)
        ];
    }

    private static void Fuse(
        Dictionary<string, double> fused,
        Dictionary<string, Band> bands,
        Band band,
        IReadOnlyList<string> ranked)
    {
        for (int rank = 0; rank < ranked.Count; rank++)
        {
            string chapter = ranked[rank];

            fused[chapter] = fused.GetValueOrDefault(chapter)
                + (1.0 / (WorkLedgerThresholds.RrfConstant + rank + 1));

            if (band != Band.General || !bands.ContainsKey(chapter))
            {
                bands.TryAdd(chapter, band);
            }
        }
    }

    private static IReadOnlyList<string> Picked(
        Dictionary<string, double> fused,
        Dictionary<string, Band> bands,
        WorkRecallQuota quota)
    {
        Dictionary<Band, int> left = new()
        {
            [Band.Foreshadowing] = quota.Foreshadowing,
            [Band.Character] = quota.Character,
            [Band.General] = quota.General
        };

        List<string> picked = [];

        foreach ((string chapter, double _) in fused.OrderByDescending(pair => pair.Value))
        {
            Band band = bands.TryGetValue(chapter, out Band found) ? found : Band.General;

            if (left[band] <= 0)
            {
                continue;
            }

            left[band]--;
            picked.Add(chapter);

            if (left.Values.Sum() <= 0)
            {
                break;
            }
        }

        return picked;
    }

    private string Excerpt(
        string workId,
        string chapter,
        int position,
        Dictionary<string, IReadOnlyList<WorkChunk>> split)
    {
        IReadOnlyList<WorkChunk> chunks = Chunked(workId, chapter, split);

        if (chunks.Count == 0)
        {
            return string.Empty;
        }

        WorkChunk kept = chunks.FirstOrDefault(chunk => chunk.Position == position) ?? chunks[0];

        return WorkLedgerThresholds.RecallExcerpt > 0
            ? WorkMemory.Cut(kept.Text, WorkLedgerThresholds.RecallExcerpt)
            : kept.Text;
    }

    private string Ahead(string workId, string chapterId)
    {
        return _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .Select(entry => entry.Id)
            .Where(id => string.CompareOrdinal(id, chapterId) < 0)
            .OrderByDescending(id => id, StringComparer.Ordinal)
            .FirstOrDefault() ?? string.Empty;
    }

    private static string[] Words(IReadOnlyDictionary<string, string> names, WorkRecallQuery query)
    {
        return
        [
            .. query.Characters
                .Concat(query.Foreshadowings)
                .Select(id => names.TryGetValue(id, out string? name) ? name : string.Empty)
                .Where(name => name.Length > 1)
                .Distinct(StringComparer.Ordinal)
        ];
    }

    private static int Quota(WorkRecallQuota quota, Band band)
    {
        return band switch
        {
            Band.Foreshadowing => quota.Foreshadowing,
            Band.Character => quota.Character,
            _ => quota.General
        };
    }
}
