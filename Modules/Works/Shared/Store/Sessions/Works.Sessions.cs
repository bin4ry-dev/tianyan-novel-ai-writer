using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SessionRecord))]
[JsonSerializable(typeof(ConversationIndex))]
[JsonSerializable(typeof(ConversationRecord))]
internal sealed partial class ConversationJson : JsonSerializerContext
{
}

public sealed class SessionRecord
{
    public JsonElement State { get; set; }
}

public sealed class ConversationDraftReference
{
    public string DomainKey { get; set; } = string.Empty;

    public string EntryId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
}

public sealed class ConversationRow
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public DateTimeOffset SpokeAt { get; set; }

    public int Turns { get; set; }

    public string ProviderKey { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;
}

public sealed class ConversationIndex
{
    public int NextNumber { get; set; } = 1;

    public List<ConversationRow> Rows { get; set; } = [];
}

public sealed record ConversationSnapshot(ConversationRecord Record, ConversationFormat Format)
{
    public static ConversationSnapshot Blank()
    {
        return new ConversationSnapshot(new ConversationRecord(), ConversationFormat.Current);
    }
}

public sealed class WorkSessions
{
    public const string BrokenSuffix = ".broken";

    private readonly List<Action<string>> _listeners = [];

    private static readonly JsonTypeInfo<SessionRecord> SessionTypeInfo =
        JsonTypeInfoFactory.Readable<SessionRecord>(ConversationJson.Default);

    private static readonly JsonTypeInfo<ConversationIndex> IndexTypeInfo =
        JsonTypeInfoFactory.Readable<ConversationIndex>(ConversationJson.Default);

    private static readonly JsonTypeInfo<ConversationRecord> RecordTypeInfo =
        JsonTypeInfoFactory.Readable<ConversationRecord>(ConversationJson.Default);

    private readonly WorkStorage _storage;

    private readonly WorkLayout _layout;

    private readonly IJsonStore _store;

    private readonly TimeProvider _clock;

    private readonly ConcurrentDictionary<string, ConversationIndex> _indexes =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.OrdinalIgnoreCase);

    public WorkSessions(WorkStorage storage, IJsonStore store, TimeProvider clock)
    {
        _storage = storage;
        _layout = storage.Layout;
        _store = store;
        _clock = clock;

        storage.OnForget((Action)Forget);
        storage.OnForget((Action<string>)Forget);
    }

    public async Task<JsonElement?> ReadAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Load(workId, sessionKey, scopeId), token);
    }

    public async Task WriteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        JsonElement state,
        CancellationToken token = default)
    {
        string path = _layout.SessionFile(workId, sessionKey, scopeId);

        await Task.Run(
            () =>
            {
                _storage.TryWrite(workId, () => _store.Write(path, new SessionRecord { State = state }, SessionTypeInfo));
            },
            token);
    }

    public async Task DeleteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token = default)
    {
        string path = _layout.SessionFile(workId, sessionKey, scopeId);

        await Task.Run(() => _storage.TryWrite(workId, () => _store.Delete(path)), token);
    }

    public async Task<bool> SetAsideAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token = default)
    {
        string path = _layout.SessionFile(workId, sessionKey, scopeId);

        return await Task.Run(
            () => _storage.TryWrite(workId, () => SetAside(path), out bool moved) && moved,
            token);
    }

    public async Task DeleteAllAsync(string workId, CancellationToken token = default)
    {
        await Task.Run(
            () =>
            {
                _storage.TryWrite(workId, () =>
                {
                    foreach (string path in _layout.AllSessionFiles(workId))
                    {
                        _store.Delete(path);
                    }
                });
            },
            token);
    }

    public ConversationSnapshot Snapshot(string workId, string sessionKey, string? scopeId = null)
    {
        if (!Transcribed(sessionKey, scopeId))
        {
            return ConversationSnapshot.Blank();
        }

        ConversationRecord? stored = _store.Read(
            _layout.TranscriptFile(workId, sessionKey, scopeId),
            RecordTypeInfo);

        return stored is null
            ? ConversationSnapshot.Blank()
            : new ConversationSnapshot(stored, stored.Format());
    }

    public async Task<ConversationSnapshot> SnapshotAsync(
        string workId,
        string sessionKey,
        string? scopeId = null,
        CancellationToken token = default)
    {
        return await Task.Run(() => Snapshot(workId, sessionKey, scopeId), token);
    }

    public ConversationRecord Transcript(string workId, string sessionKey, string? scopeId = null)
    {
        return Snapshot(workId, sessionKey, scopeId).Record;
    }

    public bool SaveTranscript(
        string workId,
        string sessionKey,
        ConversationRecord record,
        string? scopeId = null)
    {
        if (!Transcribed(sessionKey, scopeId))
        {
            return false;
        }

        lock (Gate(workId))
        {
            ConversationRecord? stored = _store.Read(
                _layout.TranscriptFile(workId, sessionKey, scopeId),
                RecordTypeInfo);

            if (stored is not null)
            {
                if (stored.Format() == ConversationFormat.Ahead)
                {
                    return false;
                }

                record.Draft = stored.Draft;
                record.DraftReferences = [.. stored.DraftReferences.Select(Copy)];
            }

            record.TrimToLimit();

            return Stamped(workId, sessionKey, record, scopeId);
        }
    }

    public bool SaveTranscriptDraft(
        string workId,
        string sessionKey,
        string draft,
        IReadOnlyList<ConversationDraftReference> references)
    {
        return WriteDraft(workId, sessionKey, draft, references, false) == DraftWrite.Saved;
    }

    public bool TrySaveTranscriptDraft(
        string workId,
        string sessionKey,
        string draft,
        IReadOnlyList<ConversationDraftReference> references)
    {
        return WriteDraft(workId, sessionKey, draft, references, true) is DraftWrite.Saved or DraftWrite.Unchanged;
    }

    private DraftWrite WriteDraft(
        string workId,
        string sessionKey,
        string draft,
        IReadOnlyList<ConversationDraftReference> references,
        bool existing)
    {
        if (!WorkIdentity.IsValid(sessionKey, WorkDomains.ConversationKey))
        {
            return DraftWrite.Refused;
        }

        lock (Gate(workId))
        {
            if (existing && !File.Exists(_layout.WorkFile(workId)))
            {
                return draft.Length == 0 && references.Count == 0 ? DraftWrite.Unchanged : DraftWrite.Refused;
            }

            if (_storage.ReadRecord(workId) is null)
            {
                return DraftWrite.Refused;
            }

            if (existing && !LoadIndex(workId).Rows.Any(row => row.Id == sessionKey))
            {
                return DraftWrite.Unchanged;
            }

            ConversationRecord record = _store.Read(_layout.TranscriptFile(workId, sessionKey), RecordTypeInfo)
                ?? new ConversationRecord();

            if (record.Format() == ConversationFormat.Ahead)
            {
                return DraftWrite.Refused;
            }

            if (string.Equals(record.Draft, draft, StringComparison.Ordinal)
                && Same(record.DraftReferences, references))
            {
                return DraftWrite.Unchanged;
            }

            record.Draft = draft;
            record.DraftReferences = [.. references.Select(Copy)];

            return Stamped(workId, sessionKey, record) ? DraftWrite.Saved : DraftWrite.Refused;
        }
    }

    private enum DraftWrite
    {
        Refused,
        Unchanged,
        Saved
    }

    public async Task<bool> SaveTranscriptAsync(
        string workId,
        string sessionKey,
        ConversationRecord record,
        string? scopeId = null,
        CancellationToken token = default)
    {
        return await Task.Run(() => SaveTranscript(workId, sessionKey, record, scopeId), token);
    }

    public async Task<bool> ForgetTranscriptAsync(
        string workId,
        string sessionKey,
        string messageId,
        bool includeReply,
        CancellationToken token = default)
    {
        if (!WorkIdentity.IsValid(sessionKey, WorkDomains.ConversationKey))
        {
            return false;
        }

        return await Task.Run(
            () =>
            {
                lock (Gate(workId))
                {
                    ConversationRecord? record = _store.Read(
                        _layout.TranscriptFile(workId, sessionKey),
                        RecordTypeInfo);

                    if (record is null
                        || record.Format() == ConversationFormat.Ahead
                        || !record.Forget(messageId, includeReply))
                    {
                        return false;
                    }

                    return Stamped(workId, sessionKey, record);
                }
            },
            token);
    }

    private bool Stamped(
        string workId,
        string sessionKey,
        ConversationRecord record,
        string? scopeId = null)
    {
        record.Version = ConversationRecord.FormatVersion;

        return _storage.TryWrite(
            workId,
            () => _store.Write(_layout.TranscriptFile(workId, sessionKey, scopeId), record, RecordTypeInfo));
    }

    private static bool Transcribed(string sessionKey, string? scopeId)
    {
        if (WorkIdentity.IsValid(sessionKey, WorkDomains.ConversationKey))
        {
            return string.IsNullOrEmpty(scopeId);
        }

        if (sessionKey == WorkDomains.ConversationKey || WorkDomains.Find(sessionKey) is null)
        {
            return false;
        }

        if (string.IsNullOrEmpty(scopeId))
        {
            return true;
        }

        return (sessionKey == WorkDomains.ChapterKey || sessionKey == WorkDomains.BlueprintKey)
            && WorkIdentity.IsValid(scopeId, WorkDomains.VolumeKey);
    }

    public async Task DeleteTranscriptAsync(
        string workId,
        string sessionKey,
        string? scopeId = null,
        CancellationToken token = default)
    {
        await Task.Run(() => DeleteTranscript(workId, sessionKey, scopeId), token);
    }

    public void DeleteTranscript(string workId, string sessionKey, string? scopeId = null)
    {
        if (Transcribed(sessionKey, scopeId))
        {
            _storage.TryWrite(workId, () => _store.Delete(_layout.TranscriptFile(workId, sessionKey, scopeId)));
        }
    }

    public async Task DeleteTranscriptsAsync(string workId, CancellationToken token = default)
    {
        await Task.Run(
            () =>
            {
                _storage.TryWrite(workId, () =>
                {
                    foreach (string path in _layout.AllTranscriptFiles(workId))
                    {
                        _store.Delete(path);
                    }
                });
            },
            token);
    }

    public IDisposable OnLost(Action<string> handler)
    {
        lock (_listeners)
        {
            _listeners.Add(handler);
        }

        return new Ticket(() =>
        {
            lock (_listeners)
            {
                _listeners.Remove(handler);
            }
        });
    }

    public void Lost(string sessionKey)
    {
        Action<string>[] listeners;

        lock (_listeners)
        {
            listeners = [.. _listeners];
        }

        foreach (Action<string> listener in listeners)
        {
            listener(sessionKey);
        }
    }

    private bool SetAside(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            File.Move(path, path + BrokenSuffix, true);
            _store.Delete(path);

            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public IReadOnlyList<ConversationRow> Rows(string workId)
    {
        if (_indexes.TryGetValue(workId, out ConversationIndex? cached))
        {
            return cached.Rows;
        }

        lock (Gate(workId))
        {
            return LoadIndex(workId).Rows;
        }
    }

    public async Task<IReadOnlyList<ConversationRow>> RowsAsync(string workId, CancellationToken token = default)
    {
        return _indexes.TryGetValue(workId, out ConversationIndex? cached)
            ? cached.Rows
            : await Task.Run(() => Rows(workId), token);
    }

    public async Task<ConversationRow> CreateAsync(
        string workId,
        string title,
        string providerKey,
        string modelId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Mutate(workId, index =>
        {
            ConversationRow created = new()
            {
                Id = WorkIdentity.Compose(WorkDomains.ConversationKey, index.NextNumber),
                Title = title.Trim(),
                SpokeAt = _clock.GetUtcNow(),
                ProviderKey = providerKey,
                ModelId = modelId
            };

            index.NextNumber++;
            index.Rows.Add(created);

            return created;
        }), token);
    }

    public async Task<bool> RenameAsync(
        string workId,
        string conversationId,
        string title,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        return await Task.Run(() => Mutate(workId, index =>
        {
            ConversationRow? target = index.Rows.FirstOrDefault(row => row.Id == conversationId);

            if (target is null)
            {
                return false;
            }

            target.Title = title.Trim();

            return true;
        }), token);
    }

    public async Task<bool> RemoveAsync(
        string workId,
        string conversationId,
        CancellationToken token = default)
    {
        bool removed = await Task.Run(
            () => Mutate(workId, index => index.Rows.RemoveAll(row => row.Id == conversationId) > 0),
            token);

        if (removed)
        {
            await DeleteAsync(workId, conversationId, null, token);

            await Task.Run(() => DeleteTranscript(workId, conversationId), token);
        }

        return removed;
    }

    public async Task<bool> TouchAsync(
        string workId,
        string conversationId,
        int turns,
        string providerKey,
        string modelId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Mutate(workId, index =>
        {
            ConversationRow? target = index.Rows.FirstOrDefault(row => row.Id == conversationId);

            if (target is null)
            {
                return false;
            }

            target.SpokeAt = _clock.GetUtcNow();
            target.Turns = turns;

            if (providerKey.Length > 0)
            {
                target.ProviderKey = providerKey;
                target.ModelId = modelId;
            }

            return true;
        }), token);
    }

    public async Task<bool> ClearEveryTurnAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => Mutate(workId, index =>
        {
            bool touched = false;

            foreach (ConversationRow row in index.Rows)
            {
                if (row.Turns == 0)
                {
                    continue;
                }

                row.Turns = 0;
                touched = true;
            }

            return touched;
        }), token);
    }

    private static bool Same(
        IReadOnlyList<ConversationDraftReference> left,
        IReadOnlyList<ConversationDraftReference> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (!string.Equals(left[index].DomainKey, right[index].DomainKey, StringComparison.Ordinal)
                || !string.Equals(left[index].EntryId, right[index].EntryId, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public async Task<bool> ChooseAsync(
        string workId,
        string conversationId,
        string providerKey,
        string modelId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Mutate(workId, index =>
        {
            ConversationRow? target = index.Rows.FirstOrDefault(row => row.Id == conversationId);

            if (target is null || (target.ProviderKey == providerKey && target.ModelId == modelId))
            {
                return false;
            }

            target.ProviderKey = providerKey;
            target.ModelId = modelId;

            return true;
        }), token);
    }

    public void Forget()
    {
        _indexes.Clear();
    }

    public void Forget(string workId)
    {
        lock (Gate(workId))
        {
            _indexes.TryRemove(workId, out _);
        }
    }

    private JsonElement? Load(string workId, string sessionKey, string? scopeId)
    {
        SessionRecord? record = _store.Read(_layout.SessionFile(workId, sessionKey, scopeId), SessionTypeInfo);

        if (record is null || record.State.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        return record.State;
    }

    private T Mutate<T>(string workId, Func<ConversationIndex, T> change)
    {
        lock (Gate(workId))
        {
            ConversationIndex index = LoadIndex(workId);

            ConversationIndex draft = new()
            {
                NextNumber = index.NextNumber,
                Rows = [.. index.Rows.Select(Copy)]
            };

            T result = change(draft);

            if (Same(index, draft)
                && Matches(_layout.ConversationIndexFile(workId), draft, IndexTypeInfo))
            {
                return result;
            }

            if (!_storage.TryWrite(workId, () => _store.Write(_layout.ConversationIndexFile(workId), draft, IndexTypeInfo)))
            {
                return result;
            }

            _indexes[workId] = draft;

            return result;
        }
    }

    private static bool Matches<T>(string path, T value, JsonTypeInfo<T> typeInfo)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        byte[] expected = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);

        try
        {
            using FileStream stream = File.OpenRead(path);

            if (stream.Length != expected.Length)
            {
                return false;
            }

            Span<byte> buffer = stackalloc byte[4096];
            int offset = 0;

            while (offset < expected.Length)
            {
                int read = stream.Read(buffer[..Math.Min(buffer.Length, expected.Length - offset)]);

                if (read == 0 || !buffer[..read].SequenceEqual(expected.AsSpan(offset, read)))
                {
                    return false;
                }

                offset += read;
            }

            return stream.ReadByte() == -1;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Same(ConversationIndex left, ConversationIndex right)
    {
        if (left.NextNumber != right.NextNumber || left.Rows.Count != right.Rows.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Rows.Count; index++)
        {
            ConversationRow before = left.Rows[index];
            ConversationRow after = right.Rows[index];

            if (before.Id != after.Id
                || before.Title != after.Title
                || !before.SpokeAt.EqualsExact(after.SpokeAt)
                || before.Turns != after.Turns
                || before.ProviderKey != after.ProviderKey
                || before.ModelId != after.ModelId)
            {
                return false;
            }
        }

        return true;
    }

    private ConversationIndex LoadIndex(string workId)
    {
        if (_indexes.TryGetValue(workId, out ConversationIndex? cached))
        {
            return cached;
        }

        ConversationIndex loaded = Normalize(_store.Read(_layout.ConversationIndexFile(workId), IndexTypeInfo));

        _indexes[workId] = loaded;

        return loaded;
    }

    private object Gate(string workId)
    {
        return _gates.GetOrAdd(workId, _ => new object());
    }

    private static ConversationIndex Normalize(ConversationIndex? index)
    {
        if (index is null)
        {
            return new ConversationIndex();
        }

        index.Rows.RemoveAll(row => !WorkIdentity.IsValid(row.Id, WorkDomains.ConversationKey));

        int highest = index.Rows.Count == 0
            ? 0
            : index.Rows.Max(row => WorkIdentity.TryParse(row.Id, WorkDomains.ConversationKey, out int number)
                ? number
                : 0);

        if (index.NextNumber <= highest)
        {
            index.NextNumber = highest + 1;
        }

        return index;
    }

    private static ConversationDraftReference Copy(ConversationDraftReference reference)
    {
        return new ConversationDraftReference
        {
            DomainKey = reference.DomainKey,
            EntryId = reference.EntryId,
            Title = reference.Title
        };
    }

    private static ConversationRow Copy(ConversationRow row)
    {
        return new ConversationRow
        {
            Id = row.Id,
            Title = row.Title,
            SpokeAt = row.SpokeAt,
            Turns = row.Turns,
            ProviderKey = row.ProviderKey,
            ModelId = row.ModelId
        };
    }

    private sealed class Ticket : IDisposable
    {
        private readonly Action _remove;

        private bool _removed;

        public Ticket(Action remove)
        {
            _remove = remove;
        }

        public void Dispose()
        {
            if (_removed)
            {
                return;
            }

            _removed = true;

            _remove();
        }
    }
}
