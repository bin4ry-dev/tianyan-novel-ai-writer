using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TY.Modules.Works;

public sealed class WorkLayout
{
    public const string FeaturePath = "Works";

    public const string ContentFolderName = "Content";

    public const string ManuscriptFolderName = "Manuscript";

    public const string ConversationFolderName = "Conversation";

    public const string LedgerFolderName = "Ledger";

    public const string PackageFolderName = "Package";

    public const string IndexFolderName = "Index";

    public const string SourceFolderName = "Source";

    public const string SourceChaptersFolderName = "Chapters";

    public const string SourceCatalogFileName = "Catalog.json";

    public const string ChunksPrefix = "Chunks-";

    public const string EntitiesPrefix = "Entities-";

    public const string ChaptersFileName = "Chapters.json";

    public const string SummariesFolderName = "Summaries";

    public const string MilestonesFolderName = "Milestones";

    public const string ArchivesFolderName = "Archives";

    public const string AuditsFolderName = "Audits";

    public const string IssuesFolderName = "Issues";

    public const string WalFolderName = "Wal";

    public const string EntitiesFileName = "Entities.json";

    public const string WalFileName = "Pending.json";

    public const string AuditPrefix = "Audit-";

    public const string CheckpointFolderName = "Checkpoints";

    public const string TranscriptFolderName = "Transcripts";

    public const string WorkFileName = "Work.json";

    public const string ErasureFileName = "Erasures.json";

    public const string WatermarkFileName = "Watermarks.json";

    public const string ScaleFileName = "Scale.json";

    public const string IndexFileName = "Index.json";

    public const string ManuscriptExtension = ".txt";

    public const string EntryExtension = ".json";

    private const char ScopeSeparator = '-';

    private readonly Func<string> _resolve;

    private readonly Func<string> _resolveCache;

    private string? _projectsRoot;

    private string? _cacheRoot;

    public WorkLayout(Func<string> projectsRoot, Func<string> cacheRoot)
    {
        _resolve = projectsRoot;
        _resolveCache = cacheRoot;
    }

    public string ProjectsRoot => _projectsRoot ??= _resolve();

    public string CacheRoot => _cacheRoot ??= _resolveCache();

    public string WorkDirectory(string workId)
    {
        Guard(workId, WorkIdentity.WorkPrefix);

        return Path.Combine(ProjectsRoot, workId);
    }

    public string WorkFile(string workId)
    {
        return Path.Combine(WorkDirectory(workId), WorkFileName);
    }

    public string ErasureFile(string workId)
    {
        return Path.Combine(WorkDirectory(workId), ErasureFileName);
    }

    public string WatermarkFile(string workId)
    {
        return Path.Combine(WorkDirectory(workId), WatermarkFileName);
    }

    public string ScaleFile(string workId)
    {
        return Path.Combine(WorkDirectory(workId), ScaleFileName);
    }

    public string ContentDirectory(string workId)
    {
        return Path.Combine(WorkDirectory(workId), ContentFolderName);
    }

    public string DomainDirectory(string workId, string domainKey)
    {
        GuardDomain(domainKey);

        return Path.Combine(ContentDirectory(workId), domainKey);
    }

    public string DomainIndexFile(string workId, string domainKey)
    {
        return Path.Combine(DomainDirectory(workId, domainKey), IndexFileName);
    }

    public string EntryFile(string workId, string domainKey, string entryId)
    {
        Guard(entryId, domainKey);

        return Path.Combine(DomainDirectory(workId, domainKey), entryId + EntryExtension);
    }

    public string ManuscriptDirectory(string workId)
    {
        return Path.Combine(ContentDirectory(workId), ManuscriptFolderName);
    }

    public string ManuscriptFile(string workId, string chapterId)
    {
        Guard(chapterId, WorkDomains.ChapterKey);

        return Path.Combine(ManuscriptDirectory(workId), chapterId + ManuscriptExtension);
    }

    public string ManuscriptProjectionFile(string workId, string chapterId)
    {
        return ManuscriptFile(workId, chapterId) + ".projection.json";
    }

    public string ConversationDirectory(string workId)
    {
        return Path.Combine(WorkDirectory(workId), ConversationFolderName);
    }

    public string ConversationIndexFile(string workId)
    {
        return Path.Combine(ConversationDirectory(workId), IndexFileName);
    }

    public string SessionFile(string workId, string sessionKey, string? scopeId = null)
    {
        return Path.Combine(
            ConversationDirectory(workId),
            GuardSession(sessionKey, scopeId) + EntryExtension);
    }

    public string CheckpointDirectory(string workId)
    {
        return Path.Combine(ConversationDirectory(workId), CheckpointFolderName);
    }

    public string TranscriptDirectory(string workId)
    {
        return Path.Combine(ConversationDirectory(workId), TranscriptFolderName);
    }

    public string TranscriptFile(string workId, string sessionKey, string? scopeId = null)
    {
        return Path.Combine(
            TranscriptDirectory(workId),
            GuardSession(sessionKey, scopeId) + EntryExtension);
    }

    public IReadOnlyList<string> AllTranscriptFiles(string workId)
    {
        string directory = TranscriptDirectory(workId);

        if (!Directory.Exists(directory))
        {
            return [];
        }

        return
        [
            .. Directory
                .EnumerateFiles(directory, "*" + EntryExtension)
                .Where(path => Transcribed(Path.GetFileNameWithoutExtension(path)))
        ];
    }

    private static bool Transcribed(string name)
    {
        if (WorkIdentity.IsValid(name, WorkDomains.ConversationKey))
        {
            return true;
        }

        int split = name.IndexOf(ScopeSeparator);

        if (split <= 0)
        {
            return Session(name);
        }

        return Session(name[..split]) && WorkIdentity.IsValid(name[(split + 1)..], WorkDomains.VolumeKey);
    }

    private static bool Session(string sessionKey)
    {
        return sessionKey != WorkDomains.ConversationKey && WorkDomains.Find(sessionKey) is not null;
    }

    public IReadOnlyList<string> AllSessionFiles(string workId)
    {
        string directory = ConversationDirectory(workId);

        if (!Directory.Exists(directory))
        {
            return [];
        }

        return
        [
            .. Directory.EnumerateFiles(directory)
                .Where(path => IsSessionFile(Path.GetFileName(path)))
        ];
    }

    private static bool IsSessionFile(string fileName)
    {
        if (string.Equals(fileName, IndexFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string core = fileName.EndsWith(WorkSessions.BrokenSuffix, StringComparison.Ordinal)
            ? fileName[..^WorkSessions.BrokenSuffix.Length]
            : fileName;

        return core.EndsWith(EntryExtension, StringComparison.OrdinalIgnoreCase);
    }

    public string PackageDirectory(string workId)
    {
        Guard(workId, WorkIdentity.WorkPrefix);

        return Path.Combine(CacheRoot, PackageFolderName, workId);
    }

    public string IndexDirectory(string workId)
    {
        Guard(workId, WorkIdentity.WorkPrefix);

        return Path.Combine(CacheRoot, IndexFolderName, workId);
    }

    public string ChunkVectorFile(string workId, string volumeId)
    {
        Guard(volumeId, WorkDomains.VolumeKey);

        return Path.Combine(IndexDirectory(workId), ChunksPrefix + volumeId + EntryExtension);
    }

    public string ChapterVectorFile(string workId)
    {
        return Path.Combine(IndexDirectory(workId), ChaptersFileName);
    }

    public string EntityVectorFile(string workId, string domainKey)
    {
        GuardDomain(domainKey);

        return Path.Combine(IndexDirectory(workId), EntitiesPrefix + domainKey + EntryExtension);
    }

    public string SourceDirectory(string workId)
    {
        Guard(workId, WorkIdentity.WorkPrefix);

        return Path.Combine(CacheRoot, SourceFolderName, workId);
    }

    public string SourceCatalogFile(string workId)
    {
        return Path.Combine(SourceDirectory(workId), SourceCatalogFileName);
    }

    public string SourceChapterFile(string workId, int ordinal)
    {
        if (ordinal <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal), ordinal, "抽样章节序号必须为正");
        }

        return Path.Combine(
            SourceDirectory(workId),
            SourceChaptersFolderName,
            ordinal.ToString("D4", CultureInfo.InvariantCulture) + ManuscriptExtension);
    }

    public IReadOnlyList<string> CachedDirectories(string workId)
    {
        Guard(workId, WorkIdentity.WorkPrefix);

        if (!Directory.Exists(CacheRoot))
        {
            return [];
        }

        List<string> found = [];

        foreach (string bucket in Directory.EnumerateDirectories(CacheRoot))
        {
            foreach (string directory in Directory.EnumerateDirectories(bucket))
            {
                string name = Path.GetFileName(directory);

                if (name.Equals(workId, StringComparison.Ordinal)
                    || name.StartsWith(workId + ".", StringComparison.Ordinal))
                {
                    found.Add(directory);
                }
            }
        }

        found.Sort(StringComparer.Ordinal);

        return found;
    }

    public string LedgerDirectory(string workId)
    {
        return Path.Combine(WorkDirectory(workId), LedgerFolderName);
    }

    public string EntitiesFile(string workId)
    {
        return Path.Combine(LedgerDirectory(workId), EntitiesFileName);
    }

    public string WalFile(string workId)
    {
        return Path.Combine(LedgerDirectory(workId), WalFolderName, WalFileName);
    }

    public string AuditDirectory(string workId)
    {
        return Path.Combine(LedgerDirectory(workId), AuditsFolderName);
    }

    public string AuditFile(string workId, string stamp)
    {
        GuardStamp(stamp);

        return Path.Combine(AuditDirectory(workId), AuditPrefix + stamp + EntryExtension);
    }

    public string ShardFile(string workId, string partitionKey, string volumeId)
    {
        GuardPartition(partitionKey);
        Guard(volumeId, WorkDomains.VolumeKey);

        return Path.Combine(
            LedgerDirectory(workId),
            string.Concat(partitionKey, ScopeSeparator, volumeId) + EntryExtension);
    }

    public string SummaryFile(string workId, string volumeId)
    {
        return VolumeFile(workId, SummariesFolderName, volumeId);
    }

    public string MilestoneFile(string workId, string volumeId)
    {
        return VolumeFile(workId, MilestonesFolderName, volumeId);
    }

    public string ArchiveFile(string workId, string volumeId)
    {
        return VolumeFile(workId, ArchivesFolderName, volumeId);
    }

    public string IssueFile(string workId, string volumeId)
    {
        return VolumeFile(workId, IssuesFolderName, volumeId);
    }

    private string VolumeFile(string workId, string folderName, string volumeId)
    {
        Guard(volumeId, WorkDomains.VolumeKey);

        return Path.Combine(LedgerDirectory(workId), folderName, volumeId + EntryExtension);
    }

    private static void GuardPartition(string partitionKey)
    {
        if (!WorkLedger.Declares(partitionKey))
        {
            throw new ArgumentException($"不是账本分区键：{partitionKey}", nameof(partitionKey));
        }
    }

    private static void GuardStamp(string stamp)
    {
        if (stamp.Length is < 8 or > 32 || stamp.Any(letter => !char.IsAsciiDigit(letter) && letter != '-'))
        {
            throw new ArgumentException($"不是合法的巡检时刻：{stamp}", nameof(stamp));
        }
    }

    private static string GuardSession(string sessionKey, string? scopeId)
    {
        bool scoped = !string.IsNullOrEmpty(scopeId);

        if (WorkIdentity.IsValid(sessionKey, WorkDomains.ConversationKey))
        {
            if (scoped)
            {
                throw new ArgumentException($"主对话不接受卷标识：{scopeId}", nameof(scopeId));
            }

            return sessionKey;
        }

        if (WorkDomains.Find(sessionKey) is null || sessionKey == WorkDomains.ConversationKey)
        {
            throw new ArgumentException($"不是合法的会话键：{sessionKey}", nameof(sessionKey));
        }

        if (!scoped)
        {
            return sessionKey;
        }

        if (sessionKey != WorkDomains.ChapterKey && sessionKey != WorkDomains.BlueprintKey)
        {
            throw new ArgumentException($"这个域的会话不按卷分：{sessionKey}", nameof(sessionKey));
        }

        Guard(scopeId, WorkDomains.VolumeKey);

        return string.Concat(sessionKey, ScopeSeparator, scopeId);
    }

    private static void GuardDomain(string domainKey)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            throw new ArgumentException($"这个域不落条目，没有内容目录：{domainKey}", nameof(domainKey));
        }
    }

    private static void Guard(string? id, string prefix)
    {
        if (!WorkIdentity.IsValid(id, prefix))
        {
            throw new ArgumentException($"标识不合法：{id}", nameof(id));
        }
    }
}
