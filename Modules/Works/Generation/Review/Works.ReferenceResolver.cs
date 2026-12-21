using System;
using System.Collections.Generic;

namespace TY.Modules.Works;

public enum WorkReferenceKind
{
    Identifier,
    Named,
    Bracketed,
    Placeholder,
    Batch,
    Contained,
    Packed,
    DomainMismatch,
    Ambiguous,
    Prose
}

public sealed record WorkReferenceVerdict(WorkReferenceKind Kind)
{
    public string Id { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public bool Resolved => Kind
        is WorkReferenceKind.Identifier
        or WorkReferenceKind.Named
        or WorkReferenceKind.Bracketed
        or WorkReferenceKind.Placeholder
        or WorkReferenceKind.Batch;

    public bool Rewritable => Kind
        is WorkReferenceKind.Named
        or WorkReferenceKind.Bracketed;

    public static WorkReferenceVerdict Prose { get; } = new(WorkReferenceKind.Prose);
}

public sealed class WorkReferenceResolver
{
    public const int ContainedTitleChars = 4;

    private static readonly char[] Openers = ['（', '('];

    private static readonly char[] Closers = ['）', ')'];

    private static readonly char[] Splitters = ['、', '；', ';', '，', ','];

    private readonly WorkStorage _storage;

    private readonly Dictionary<(string Work, string Domain), Lookup>? _lookups;

    public WorkReferenceResolver(WorkStorage storage)
    {
        _storage = storage;
    }

    private WorkReferenceResolver(WorkStorage storage, Dictionary<(string Work, string Domain), Lookup> lookups)
    {
        _storage = storage;
        _lookups = lookups;
    }

    public WorkReferenceResolver ForBatch()
    {
        return new WorkReferenceResolver(_storage, []);
    }

    public WorkReferenceVerdict Resolve(
        string workId,
        string targetDomainKey,
        string value,
        bool self,
        IReadOnlySet<string>? batch = null)
    {
        if (_lookups is null)
        {
            return ForBatch().Resolve(workId, targetDomainKey, value, self, batch);
        }

        string text = value.Trim();

        if (text.Length == 0 || WorkDomains.Find(targetDomainKey) is not { HasIndex: true })
        {
            return WorkReferenceVerdict.Prose;
        }

        if (self && Placeheld(text))
        {
            return new WorkReferenceVerdict(WorkReferenceKind.Placeholder) { Id = text };
        }

        if (Whole(workId, targetDomainKey, text) is { } whole)
        {
            return whole;
        }

        if (self && batch is not null && batch.Contains(text))
        {
            return new WorkReferenceVerdict(WorkReferenceKind.Batch) { Id = text };
        }

        if (Foreign(workId, targetDomainKey, text) is { } foreign)
        {
            return foreign;
        }

        if (Packed(workId, targetDomainKey, text, self, batch) is { } packed)
        {
            return packed;
        }

        return Contained(workId, targetDomainKey, text, self, batch) ?? WorkReferenceVerdict.Prose;
    }

    public string? Canonical(string workId, string targetDomainKey, string value)
    {
        string text = value.Trim();

        if (text.Length == 0 || WorkDomains.Find(targetDomainKey) is not { HasIndex: true })
        {
            return null;
        }

        WorkReferenceVerdict verdict = Whole(workId, targetDomainKey, text) ?? WorkReferenceVerdict.Prose;

        return verdict.Kind == WorkReferenceKind.Identifier || verdict.Rewritable ? verdict.Id : null;
    }

    private WorkReferenceVerdict? Whole(string workId, string targetDomainKey, string text)
    {
        Lookup lookup = Load(workId, targetDomainKey);

        if (lookup.Ids.Contains(text))
        {
            return new WorkReferenceVerdict(WorkReferenceKind.Identifier) { Id = text };
        }

        if (lookup.Named.TryGetValue(text, out string? named))
        {
            return named is { Length: > 0 }
                ? new WorkReferenceVerdict(WorkReferenceKind.Named) { Id = named }
                : new WorkReferenceVerdict(WorkReferenceKind.Ambiguous) { Detail = text };
        }

        foreach (string candidate in Shapes(text))
        {
            if (lookup.Ids.Contains(candidate))
            {
                return new WorkReferenceVerdict(WorkReferenceKind.Bracketed) { Id = candidate };
            }

            if (lookup.Named.TryGetValue(candidate, out string? shaped))
            {
                return shaped is { Length: > 0 }
                    ? new WorkReferenceVerdict(WorkReferenceKind.Bracketed) { Id = shaped }
                    : new WorkReferenceVerdict(WorkReferenceKind.Ambiguous) { Detail = candidate };
            }
        }

        return null;
    }

    private WorkReferenceVerdict? Foreign(string workId, string targetDomainKey, string text)
    {
        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            if (string.Equals(domain.Key, targetDomainKey, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string found in Identifiers(text, domain.Key))
            {
                if (Load(workId, domain.Key).Ids.Contains(found))
                {
                    return new WorkReferenceVerdict(WorkReferenceKind.DomainMismatch)
                    {
                        Id = found,
                        Detail = domain.Name
                    };
                }
            }
        }

        return null;
    }

    private WorkReferenceVerdict? Contained(
        string workId,
        string targetDomainKey,
        string text,
        bool self,
        IReadOnlySet<string>? batch)
    {
        foreach (string found in Identifiers(text, targetDomainKey))
        {
            if (Load(workId, targetDomainKey).Ids.Contains(found))
            {
                return new WorkReferenceVerdict(WorkReferenceKind.Contained) { Id = found, Detail = found };
            }
        }

        string? hit = null;

        foreach (string title in Titles(workId, targetDomainKey, self, batch))
        {
            if (title.Length < ContainedTitleChars || !text.Contains(title, StringComparison.Ordinal))
            {
                continue;
            }

            if (hit is null || title.Length > hit.Length)
            {
                hit = title;
            }
        }

        if (hit is null)
        {
            return null;
        }

        Lookup lookup = Load(workId, targetDomainKey);

        if (!lookup.Named.TryGetValue(hit, out string? id))
        {
            return new WorkReferenceVerdict(WorkReferenceKind.Contained)
            {
                Detail = hit
            };
        }

        return id is null
            ? new WorkReferenceVerdict(WorkReferenceKind.Ambiguous) { Detail = hit }
            : new WorkReferenceVerdict(WorkReferenceKind.Contained)
            {
                Id = id,
                Detail = hit
            };
    }

    private WorkReferenceVerdict? Packed(
        string workId,
        string targetDomainKey,
        string text,
        bool self,
        IReadOnlySet<string>? batch)
    {
        string[] pieces = text.Split(Splitters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (pieces.Length < 2)
        {
            return null;
        }

        List<string> resolved = [];

        foreach (string piece in pieces)
        {
            if (self && Placeheld(piece))
            {
                resolved.Add(piece);

                continue;
            }

            if (Whole(workId, targetDomainKey, piece) is { } verdict && verdict.Resolved)
            {
                resolved.Add(verdict.Id);

                continue;
            }

            if (self && batch is not null && batch.Contains(piece))
            {
                resolved.Add(piece);

                continue;
            }

            return null;
        }

        return new WorkReferenceVerdict(WorkReferenceKind.Packed)
        {
            Detail = WorkAllocation.Count(resolved.Count)
        };
    }

    private IEnumerable<string> Titles(
        string workId,
        string targetDomainKey,
        bool self,
        IReadOnlySet<string>? batch)
    {
        foreach (string title in Load(workId, targetDomainKey).Named.Keys)
        {
            yield return title;
        }

        if (!self || batch is null)
        {
            yield break;
        }

        foreach (string title in batch)
        {
            yield return title;
        }
    }

    private static IEnumerable<string> Shapes(string text)
    {
        int open = text.IndexOfAny(Openers);
        int close = text.LastIndexOfAny(Closers);

        if (open <= 0 || close != text.Length - 1)
        {
            yield break;
        }

        yield return text[..open].Trim();

        if (close > open + 1)
        {
            yield return text[(open + 1)..close].Trim();
        }
    }

    private static IEnumerable<string> Identifiers(string text, string prefix)
    {
        int shortest = prefix.Length + 1 + WorkIdentity.NumberWidth;
        int from = 0;

        while (from + shortest <= text.Length)
        {
            int at = text.IndexOf(prefix, from, StringComparison.Ordinal);

            if (at < 0 || at + shortest > text.Length)
            {
                break;
            }

            int end = at + prefix.Length + 1;

            while (end < text.Length && end - at - prefix.Length - 1 < WorkIdentity.MaxNumberWidth && char.IsAsciiDigit(text[end]))
            {
                end++;
            }

            string candidate = text[at..end];

            if (WorkIdentity.IsValid(candidate, prefix))
            {
                yield return candidate;
            }

            from = at + 1;
        }
    }

    private static bool Placeheld(string text)
    {
        if (text.Length < 2 || text[0] != WorkPlaceholders.Marker)
        {
            return false;
        }

        for (int index = 1; index < text.Length; index++)
        {
            if (!char.IsAsciiDigit(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    private Lookup Load(string workId, string targetDomainKey)
    {
        if (_lookups?.TryGetValue((workId, targetDomainKey), out Lookup? cached) == true)
        {
            return cached;
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        Dictionary<string, string?> named = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, targetDomainKey))
        {
            ids.Add(entry.Id);

            if (entry.Title is { Length: > 0 } title)
            {
                named[title] = named.ContainsKey(title) ? null : entry.Id;
            }
        }

        Lookup lookup = new(ids, named);

        _lookups?.Add((workId, targetDomainKey), lookup);

        return lookup;
    }

    private sealed record Lookup(HashSet<string> Ids, Dictionary<string, string?> Named);
}
