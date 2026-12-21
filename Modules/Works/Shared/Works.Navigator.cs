using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Modules.Works;

public sealed record WorkLocation(string WorkId, WorkTreeMode Mode, string DomainKey, string EntryId);

public sealed class WorkNavigator
{
    private readonly SheetPages _sheets;

    private readonly ProsePages _prose;

    private readonly List<Action<WorkLocation>> _locators = [];

    public WorkNavigator(SheetPages sheets, ProsePages prose)
    {
        _sheets = sheets;
        _prose = prose;
    }

    public async Task RevealAsync(
        string workId,
        string domainKey,
        string entryId,
        string title,
        CancellationToken token = default)
    {
        if (WorkDomains.WritesProse(domainKey))
        {
            await _prose.OpenAsync(workId, entryId, title, token);

            Locate(new WorkLocation(workId, WorkTreeMode.Manuscript, WorkDomains.ChapterKey, entryId));

            return;
        }

        await _sheets.OpenAsync(workId, domainKey, entryId, title, token);

        Locate(new WorkLocation(workId, WorkTreeMode.Concept, domainKey, entryId));
    }

    public IDisposable OnLocated(Action<WorkLocation> listener)
    {
        lock (_locators)
        {
            _locators.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_locators)
            {
                _locators.Remove(listener);
            }
        });
    }

    private void Locate(WorkLocation location)
    {
        Action<WorkLocation>[] listeners;

        lock (_locators)
        {
            listeners = [.. _locators];
        }

        foreach (Action<WorkLocation> listener in listeners)
        {
            listener(location);
        }
    }

    private sealed class Ticket : IDisposable
    {
        private readonly Action _leave;

        private bool _left;

        public Ticket(Action leave)
        {
            _leave = leave;
        }

        public void Dispose()
        {
            if (_left)
            {
                return;
            }

            _left = true;

            _leave();
        }
    }
}
