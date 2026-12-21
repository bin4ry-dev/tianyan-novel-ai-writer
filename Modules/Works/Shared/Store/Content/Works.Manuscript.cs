using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSerializable(typeof(WorkManuscriptProjection))]
internal sealed partial class WorkManuscriptJson : JsonSerializerContext
{
}

public sealed record WorkManuscriptProjection(string Identity, string Hash, WorkLedgerStanding Standing, bool Unpolish);

public sealed class WorkManuscript
{
    public const string TempSuffix = ".tmp";

    public const string BackupSuffix = ".bak";

    private static readonly UTF8Encoding Encoding = new(false);

    private static readonly JsonTypeInfo<WorkManuscriptProjection> ProjectionType =
        WorkManuscriptJson.Default.WorkManuscriptProjection;

    private readonly IJsonStore _store;

    private readonly WorkStorage _storage;

    private readonly WorkLayout _layout;

    private readonly TimeProvider _clock;

    private readonly ILogger<WorkManuscript> _logger;

    private readonly WorkPositions _positions;

    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.OrdinalIgnoreCase);

    public WorkManuscript(WorkStorage storage, TimeProvider clock, WorkPositions positions, ILogger<WorkManuscript> logger, IJsonStore store)
    {
        _store = store;
        _positions = positions;
        _storage = storage;
        _layout = storage.Layout;
        _clock = clock;
        _logger = logger;
    }

    public static int Words(string body)
    {
        int words = 0;

        for (int index = 0; index < body.Length; index++)
        {
            char letter = body[index];

            if (char.IsWhiteSpace(letter) || char.IsLowSurrogate(letter))
            {
                continue;
            }

            words++;
        }

        return words;
    }

    public static int Occurrences(string body, string name)
    {
        if (body.Length == 0 || name.Length == 0)
        {
            return 0;
        }

        int counted = 0;
        int from = 0;

        while (from <= body.Length - name.Length)
        {
            int found = body.IndexOf(name, from, StringComparison.Ordinal);

            if (found < 0)
            {
                break;
            }

            counted++;
            from = found + name.Length;
        }

        return counted;
    }

    public async Task<string> ReadAsync(string workId, string chapterId, CancellationToken token = default)
    {
        return await Task.Run(() => Load(workId, chapterId), token);
    }

    public string Read(string workId, string chapterId)
    {
        return Load(workId, chapterId);
    }

    public bool Has(string workId, string chapterId)
    {
        string path = _layout.ManuscriptFile(workId, chapterId);

        return Sized(path) || Sized(path + BackupSuffix);
    }

    public IReadOnlySet<string> Written(string workId)
    {
        HashSet<string> written = new(StringComparer.OrdinalIgnoreCase);
        DirectoryInfo directory = new(_layout.ManuscriptDirectory(workId));

        if (!directory.Exists)
        {
            return written;
        }

        foreach (FileInfo file in directory.EnumerateFiles())
        {
            if (Chapter(file.Name) is { } chapterId && file.Length > 0)
            {
                written.Add(chapterId);
            }
        }

        return written;
    }

    private static string? Chapter(string name)
    {
        string trimmed = name.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase)
            ? name[..^BackupSuffix.Length]
            : name;

        return trimmed.EndsWith(WorkLayout.ManuscriptExtension, StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^WorkLayout.ManuscriptExtension.Length]
            : null;
    }

    public async Task<bool> TryWriteAsync(
        string workId,
        string chapterId,
        string body,
        CancellationToken token = default,
        bool unpolish = false,
        string? expectedFrame = null)
    {
        return await Task.Run(() => Store(workId, chapterId, body, unpolish, expectedFrame), token);
    }

    public string? Identity(string workId, string chapterId) => _storage.Entries(workId, WorkDomains.ChapterKey)
        .FirstOrDefault(chapter => chapter.Id == chapterId)?.IdentityStamp;

    public bool TryWrite(string workId, string chapterId, string body, string? expectedIdentity = null)
    {
        return Store(workId, chapterId, body, expectedIdentity: expectedIdentity);
    }

    public void Remove(string workId, string chapterId)
    {
        string path = _layout.ManuscriptFile(workId, chapterId);

        lock (Gate(path))
        {
            Discard(path);
            Discard(path + BackupSuffix);
            Discard(path + TempSuffix);
            _store.Delete(_layout.ManuscriptProjectionFile(workId, chapterId));
        }
    }

    private string Load(string workId, string chapterId)
    {
        string path = _layout.ManuscriptFile(workId, chapterId);

        lock (Gate(path))
        {
            return Text(path) ?? Text(path + BackupSuffix) ?? string.Empty;
        }
    }

    private bool Store(string workId, string chapterId, string body, bool unpolish = false, string? expectedFrame = null, string? expectedIdentity = null)
    {
        bool unpolished = false;
        bool admitted = _storage.TryWrite(workId, () =>
        {
            WorkIndexEntry? chapter = _storage.Entries(workId, WorkDomains.ChapterKey).FirstOrDefault(row => row.Id == chapterId);

            if (chapter is null
                || !_positions.Valid(workId, WorkDomains.ChapterKey, chapter)
                || (expectedIdentity is not null && chapter.IdentityStamp != expectedIdentity)
                || (expectedFrame is not null && !_positions.Matches(workId, expectedFrame)))
            {
                _logger.LogWarning("正文对应的卷章结构无效或生成期间已变化，未写入：{WorkId} {ChapterId}", workId, chapterId);

                return false;
            }

            string current = Load(workId, chapterId);
            string projectionPath = _layout.ManuscriptProjectionFile(workId, chapterId);

            if (_store.Read(projectionPath, ProjectionType) is { } pending)
            {
                if (pending.Identity == chapter.IdentityStamp && pending.Hash == Hash(current))
                {
                    Project(workId, chapterId, current, pending.Standing, pending.Unpolish, out unpolished);
                    chapter = _storage.Entries(workId, WorkDomains.ChapterKey).First(row => row.Id == chapterId);
                }

                _store.Delete(projectionPath);
            }

            if (string.Equals(current, body, StringComparison.Ordinal))
            {
                return true;
            }

            WorkLedgerStanding standing = chapter.Standing == WorkLedgerStanding.Booked
                ? WorkLedgerStanding.Stale
                : WorkLedgerStanding.Pending;
            _store.Write(projectionPath, new WorkManuscriptProjection(
                chapter.IdentityStamp,
                Hash(body),
                standing,
                unpolish), ProjectionType);

            if (!Write(workId, chapterId, body))
            {
                _store.Delete(projectionPath);

                return false;
            }

            Project(workId, chapterId, body, standing, unpolish, out bool cleared);
            unpolished |= cleared;
            _store.Delete(projectionPath);

            return true;
        }, out bool stored);

        if (unpolished)
        {
            Marked?.Invoke(workId);
        }

        return admitted && stored;
    }

    private static string Hash(string body) => Convert.ToHexString(SHA256.HashData(Encoding.GetBytes(body)));

    private bool Project(string workId, string chapterId, string body, WorkLedgerStanding standing, bool unpolish, out bool unpolished)
    {
        int words = Words(body);
        bool cleared = false;

        bool changed = _storage.Mutate(workId, WorkDomains.ChapterKey, entries =>
        {
            WorkIndexEntry? row = entries.FirstOrDefault(entry => entry.Id == chapterId);

            if (row is null)
            {
                _logger.LogWarning("正文写下去了，但索引里没有这一章：{ChapterId}", chapterId);

                return false;
            }

            cleared = unpolish && row.Polish is not null;
            row.Words = words;
            row.Standing = standing;

            if (cleared)
            {
                row.Polish = null;
            }

            return true;
        });

        unpolished = changed && cleared;

        return changed;
    }

    public WorkLedgerStanding Standing(string workId, string chapterId)
    {
        return _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId)
            ?.Standing ?? WorkLedgerStanding.None;
    }

    public event Action<string>? Marked;

    public bool Mark(string workId, string chapterId, WorkLedgerStanding standing)
    {
        bool changed = _storage.Mutate(workId, WorkDomains.ChapterKey, entries =>
        {
            WorkIndexEntry? row = entries.FirstOrDefault(entry => entry.Id == chapterId);

            if (row is null || row.Standing == standing)
            {
                return false;
            }

            row.Standing = standing;

            return true;
        });

        Marked?.Invoke(workId);

        return changed;
    }

    public bool Shake(string workId, string chapterId)
    {
        return _storage.Mutate(workId, WorkDomains.ChapterKey, entries =>
        {
            WorkIndexEntry? row = entries.FirstOrDefault(entry => entry.Id == chapterId);

            if (row is null || row.Shaky)
            {
                return false;
            }

            row.Shaky = true;

            return true;
        });
    }

    public WorkPolishMark? Polish(string workId, string chapterId)
    {
        return _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId)
            ?.Polish;
    }

    public bool Polishing(string workId, string chapterId, int before)
    {
        DateTimeOffset at = _clock.GetUtcNow();

        return Stamp(workId, chapterId, _ => new WorkPolishMark
        {
            State = WorkPolishState.Running,
            At = at,
            Before = before
        });
    }

    public bool Judged(
        string workId,
        string chapterId,
        WorkPolishState state,
        int after,
        IReadOnlyList<WorkPolishIssue> issues)
    {
        return Stamp(workId, chapterId, mark =>
        {
            WorkPolishMark judged = mark?.Copy() ?? new WorkPolishMark { At = _clock.GetUtcNow() };

            judged.State = state;
            judged.After = after;
            judged.Issues = [.. issues];

            return judged;
        });
    }

    public bool Unpolish(string workId, string chapterId)
    {
        if (Polish(workId, chapterId) is null)
        {
            return false;
        }

        return Stamp(workId, chapterId, _ => null);
    }

    private bool Stamp(string workId, string chapterId, Func<WorkPolishMark?, WorkPolishMark?> change)
    {
        bool changed = _storage.Mutate(workId, WorkDomains.ChapterKey, entries =>
        {
            WorkIndexEntry? row = entries.FirstOrDefault(entry => entry.Id == chapterId);

            if (row is null)
            {
                return false;
            }

            row.Polish = change(row.Polish);

            return true;
        });

        if (changed)
        {
            Marked?.Invoke(workId);
        }

        return changed;
    }

    public IReadOnlyList<string> Shaky(string workId)
    {
        return
        [
            .. _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .Where(entry => entry.Shaky)
                .Select(entry => entry.Id)
        ];
    }

    public IReadOnlyList<string> Unbooked(string workId)
    {
        return
        [
            .. _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .Where(entry => entry.Standing is WorkLedgerStanding.Pending
                    or WorkLedgerStanding.Failed
                    or WorkLedgerStanding.Stale)
                .Select(entry => entry.Id)
        ];
    }

    public bool Adopt(string workId, string chapterId, string volumeId)
    {
        if (!WorkIdentity.IsValid(chapterId, WorkDomains.ChapterKey)
            || !WorkIdentity.IsValid(volumeId, WorkDomains.VolumeKey))
        {
            return false;
        }

        string body = Load(workId, chapterId);

        if (body.Length == 0)
        {
            return false;
        }

        return _storage.TryWrite(workId, () => _storage.Mutate(workId, WorkDomains.ChapterKey, (entries, numbering) =>
        {
            int number = WorkIdentity.ChapterNumber(chapterId);
            WorkVolumePlan? row = _positions.Frame(workId).Volumes.FirstOrDefault(item => WorkFrame.Contains(item, number));
            string owner = row is null ? string.Empty : WorkIdentity.Compose(WorkDomains.VolumeKey, row.Number);

            if (row is null
                || WorkChapterNumbers.Taken(entries).Contains(number)
                || !_storage.Entries(workId, WorkDomains.VolumeKey).Any(volume => volume.Id == owner))
            {
                _logger.LogWarning("索引外正文找不到合法的未占用卷章位置：{WorkId} {ChapterId}", workId, chapterId);

                return false;
            }

            numbering.Reserve(WorkDomains.ChapterKey, chapterId);

            entries.Add(new WorkIndexEntry
            {
                Id = chapterId,
                IdentityStamp = Guid.NewGuid().ToString("N"),
                Title = WorksText.DefaultChapterName(number),
                Number = number,
                Order = number - 1,
                ParentId = owner,
                Words = Words(body),
                Standing = WorkLedgerStanding.Pending
            });

            _logger.LogInformation("给索引外的正文补了一行索引：{ChapterId} 挂在 {VolumeId}", chapterId, owner);

            return true;
        }), out bool adopted) && adopted;
    }

    public IReadOnlyList<string> Loose(string workId)
    {
        string directory = _layout.ManuscriptDirectory(workId);

        if (!Directory.Exists(directory))
        {
            return [];
        }

        HashSet<string> known = new(
            _storage.Entries(workId, WorkDomains.ChapterKey).Select(entry => entry.Id),
            StringComparer.Ordinal);

        List<string> loose = [];

        foreach (string path in Directory.EnumerateFiles(directory))
        {
            string name = Path.GetFileNameWithoutExtension(path);

            if (WorkIdentity.IsValid(name, WorkDomains.ChapterKey) && !known.Contains(name))
            {
                loose.Add(name);
            }
        }

        loose.Sort(StringComparer.Ordinal);

        return loose;
    }

    private bool Write(string workId, string chapterId, string body)
    {
        string path = _layout.ManuscriptFile(workId, chapterId);

        lock (Gate(path))
        {
            string temporary = path + TempSuffix;
            string previous = path + BackupSuffix;

            try
            {
                Directory.CreateDirectory(_layout.ManuscriptDirectory(workId));

                using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    using StreamWriter writer = new(stream, Encoding);

                    writer.Write(body);
                    writer.Flush();

                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    File.Replace(temporary, path, previous, true);
                }
                else
                {
                    File.Move(temporary, path);
                }

                return true;
            }
            catch (IOException failure)
            {
                _logger.LogWarning(failure, "正文没能写进去：{WorkId} {ChapterId}", workId, chapterId);

                Discard(temporary);

                return false;
            }
            catch (UnauthorizedAccessException failure)
            {
                _logger.LogWarning(failure, "正文没有写权限：{WorkId} {ChapterId}", workId, chapterId);

                Discard(temporary);

                return false;
            }
        }
    }

    private void Discard(string temporary)
    {
        try
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        catch (IOException failure)
        {
            _logger.LogWarning(failure, "半截的临时文件没能删掉：{Path}", temporary);
        }
    }

    private static string? Text(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return File.ReadAllText(path, Encoding);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool Sized(string path)
    {
        FileInfo file = new(path);

        return file.Exists && file.Length > 0;
    }

    private object Gate(string path)
    {
        return _gates.GetOrAdd(Path.GetFullPath(path), _ => new object());
    }
}
