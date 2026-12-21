using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Icons;

namespace TY.Modules.Works;

public sealed class ConversationCards
{
    private readonly WorkNavigator _navigator;

    private readonly WorkStorage? _storage;

    private readonly WorkManuscript? _manuscript;

    private Func<string, string, CancellationToken, Task>? _polish;

    private Func<IReadOnlyList<string>, CancellationToken, Task>? _polishAll;

    public ConversationCards(WorkNavigator navigator, WorkStorage? storage = null, WorkManuscript? manuscript = null)
    {
        _navigator = navigator;
        _storage = storage;
        _manuscript = manuscript;
    }

    public void OnPolish(Func<string, string, CancellationToken, Task> run)
    {
        _polish = run;
    }

    public void OnPolishAll(Func<IReadOnlyList<string>, CancellationToken, Task> run)
    {
        _polishAll = run;
    }

    public ChatEntry Card(string workId, AgentEntryRef row)
    {
        bool polishable = _polish is not null && row.DomainKey == WorkDomains.ManuscriptKey;

        return new ChatEntry(
            row.DomainKey,
            row.EntryId,
            row.Title,
            IconKeys.File,
            (entry, token) => _navigator.RevealAsync(workId, entry.DomainKey, entry.EntryId, entry.Title, token),
            polishable ? WorksText.ActionPolishChapter : string.Empty,
            polishable ? (entry, token) => _polish!(workId, entry.EntryId, token) : null);
    }

    public string BatchLabel(string domainKey)
    {
        return Batchable(domainKey) ? WorksText.ActionPolishEveryChapter : string.Empty;
    }

    public Func<ChatBubble, CancellationToken, Task>? Batch(string domainKey)
    {
        if (!Batchable(domainKey))
        {
            return null;
        }

        return (bubble, token) => _polishAll!([.. bubble.Entries.Select(entry => entry.EntryId)], token);
    }

    private bool Batchable(string domainKey)
    {
        return _polishAll is not null && domainKey == WorkDomains.ManuscriptKey;
    }

    public IReadOnlyList<AgentEntryRef> Entries(string workId, string domainKey)
    {
        if (_storage is null)
        {
            return [];
        }

        bool prose = WorkDomains.WritesProse(domainKey);

        if (prose && _manuscript is null)
        {
            return [];
        }

        string carrier = WorkDomains.Find(domainKey) is { HasIndex: false, ParentKey: { } parent } ? parent : domainKey;

        return
        [
            .. _storage.Entries(workId, carrier)
                .Where(entry => Carries(workId, domainKey, prose, entry))
                .Select(entry => new AgentEntryRef(domainKey, entry.Id, entry.Title))
        ];
    }

    private bool Carries(string workId, string domainKey, bool prose, WorkIndexEntry entry)
    {
        if (!prose)
        {
            return true;
        }

        if (!_manuscript!.Has(workId, entry.Id))
        {
            return false;
        }

        return domainKey != WorkDomains.PolishKey || entry.Polish?.State == WorkPolishState.Polished;
    }
}
