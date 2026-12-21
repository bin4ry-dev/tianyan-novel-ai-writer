using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace TY.Modules.Works;

public sealed record WorkStaleRef(string DomainKey, string EntryId, string Title);

public sealed class WorkRevisions
{
    private readonly WorkStorage _storage;

    private readonly WorkRemovals _removals;

    public WorkRevisions(WorkStorage storage, WorkRemovals removals)
    {
        _storage = storage;
        _removals = removals;
    }

    public int MarkDownstream(string workId, string domainKey, string entryId, CancellationToken token = default)
    {
        if (entryId.Length == 0 || WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return 0;
        }

        HashSet<(string Domain, string Entry)> shaken = new() { (domainKey, entryId) };
        HashSet<(string Domain, string Entry)> expanded = new() { (domainKey, entryId) };
        Queue<(string Domain, string Entry)> queue = new();

        queue.Enqueue((domainKey, entryId));

        Dictionary<string, HashSet<string>> pending = new(StringComparer.Ordinal);
        Dictionary<(string Domain, string Entry), IReadOnlyDictionary<string, JsonElement>> readings = [];
        int marked = 0;

        try
        {
            while (queue.Count > 0)
            {
                token.ThrowIfCancellationRequested();

                (string domain, string entry) = queue.Dequeue();

                foreach (WorkReferrer referrer in _removals.Referrers(workId, domain, entry, readings, token))
                {
                    token.ThrowIfCancellationRequested();

                    (string Domain, string Entry) next = (referrer.DomainKey, referrer.EntryId);

                    if (shaken.Add(next))
                    {
                        if (!pending.TryGetValue(next.Domain, out HashSet<string>? ids))
                        {
                            ids = new HashSet<string>(StringComparer.Ordinal);
                            pending[next.Domain] = ids;
                        }

                        ids.Add(next.Entry);
                    }

                    if (!WorkFields.Mutual(referrer.DomainKey, domain) && expanded.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }
        }
        finally
        {
            foreach ((string domain, HashSet<string> ids) in pending)
            {
                int changed = 0;

                if (_storage.Update(workId, domain, entries =>
                {
                    foreach (WorkIndexEntry entry in entries)
                    {
                        if (!entry.Shaky && ids.Contains(entry.Id))
                        {
                            entry.Shaky = true;
                            changed++;
                        }
                    }

                    return changed > 0;
                }))
                {
                    marked += changed;
                }
            }
        }

        return marked;
    }

    public bool Shake(string workId, string domainKey, string entryId)
    {
        return Set(workId, domainKey, entryId, true);
    }

    public bool Settle(string workId, string domainKey, string entryId)
    {
        return Set(workId, domainKey, entryId, false);
    }

    public IReadOnlyList<WorkStaleRef> Pending(string workId)
    {
        List<WorkStaleRef> pending = [];

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            foreach (WorkIndexEntry entry in _storage.Entries(workId, domain.Key))
            {
                if (entry.Shaky)
                {
                    pending.Add(new WorkStaleRef(
                        domain.Key,
                        entry.Id,
                        entry.Title.Length > 0 ? entry.Title : entry.Id));
                }
            }
        }

        return pending;
    }

    private bool Set(string workId, string domainKey, string entryId, bool shaky)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return false;
        }

        return _storage.Update(workId, domainKey, entries =>
        {
            WorkIndexEntry? row = entries.FirstOrDefault(entry =>
                string.Equals(entry.Id, entryId, System.StringComparison.Ordinal));

            if (row is null || row.Shaky == shaky)
            {
                return false;
            }

            row.Shaky = shaky;

            return true;
        });
    }
}
