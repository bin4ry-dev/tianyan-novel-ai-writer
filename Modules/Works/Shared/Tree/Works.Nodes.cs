using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public abstract partial class WorkTreeNode : TreeNode
{
    protected WorkTreeNode(string title, string iconKey)
    {
        _title = title;
        IconKey = iconKey;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private string _title;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    private WorkPolishState _polish;

    public string IconKey { get; }

    public virtual string Label => Title;

    public abstract string NodeKey { get; }

    protected void Adopt(IEnumerable<ITreeNode> children)
    {
        SetChildren(children);
    }
}

public sealed class WorkNode : WorkTreeNode
{
    private readonly Func<WorkNode, CancellationToken, Task<IReadOnlyList<ITreeNode>>> _build;

    private readonly Func<WorkNode, bool>? _activate;

    private bool _loaded;

    private bool _expanded;

    public WorkNode(
        WorkItem item,
        Func<WorkNode, CancellationToken, Task<IReadOnlyList<ITreeNode>>> build,
        Func<WorkNode, bool>? activate = null)
        : base(item.Title, IconKeys.Library)
    {
        Id = item.Id;
        Orphaned = item.Orphaned;
        _build = build;
        _activate = activate;
    }

    public string Id { get; }

    public bool Orphaned { get; }

    public override string NodeKey => Id;

    public override bool HasChildren => true;

    public override bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (value && _activate is not null && !_activate(this))
            {
                return;
            }

            _expanded = value;
        }
    }

    public override async Task EnsureChildrenAsync(CancellationToken token)
    {
        if (_loaded)
        {
            return;
        }

        Adopt(await _build(this, token));

        _loaded = true;
    }

    public void Reset()
    {
        Adopt([]);

        _loaded = false;
    }
}

public sealed class WorkBranchNode : WorkTreeNode
{
    public WorkBranchNode(WorkBranchRow branch, IEnumerable<ITreeNode> children)
        : base(branch.Name, IconKeys.Config)
    {
        Key = branch.Key;

        Adopt(children);
    }

    public string Key { get; }

    public override string NodeKey => Key;
}

public sealed class WorkSessionNode : WorkTreeNode
{
    public WorkSessionNode(string workId, ConversationRow row)
        : base(row.Title, IconKeys.Assistant)
    {
        WorkId = workId;
        SessionKey = row.Id;
    }

    public string WorkId { get; }

    public string SessionKey { get; }

    public override bool HasChildren => false;

    public override string NodeKey => string.Concat(WorkId, "|", SessionKey);
}

public sealed class WorkDomainNode : WorkTreeNode
{
    private readonly bool _structural;

    public WorkDomainNode(
        string workId,
        WorkDomainRow domain,
        IEnumerable<ITreeNode> children,
        bool structural = false)
        : base(domain.Name, domain.IconKey)
    {
        WorkId = workId;
        Key = domain.Key;
        _structural = structural;

        Adopt(children);
    }

    public string WorkId { get; }

    public string Key { get; }

    public override bool HasChildren => _structural || base.HasChildren;

    public override string NodeKey => string.Concat(WorkId, "|", Key);
}

public static class WorkLedgerLeaves
{
    public const string Package = "Package";

    public const string Preview = "Preview";

    public const string Tracking = "Tracking";

    public const string Audit = "Audit";

    public static IReadOnlyList<string> Keys { get; } = [Package, Preview, Tracking, Audit];

    public static string Name(string leafKey)
    {
        return leafKey switch
        {
            Package => WorksText.LeafPackage,
            Preview => WorksText.LeafPreview,
            Audit => WorksText.LeafAudit,
            _ => WorksLedgerText.LeafTracking
        };
    }

    public static string Icon(string leafKey)
    {
        return leafKey switch
        {
            Package => IconKeys.Grid,
            Preview => IconKeys.Page,
            Audit => IconKeys.Lens,
            _ => IconKeys.File
        };
    }
}

public sealed class WorkLedgerNode : WorkTreeNode
{
    public WorkLedgerNode(string workId, IEnumerable<ITreeNode> children)
        : base(WorksText.LeafConfig, IconKeys.Config)
    {
        WorkId = workId;

        Adopt(children);
    }

    public string WorkId { get; }

    public override bool HasChildren => true;

    public override string NodeKey => string.Concat(WorkId, "|Ledger");
}

public sealed class WorkLedgerLeafNode : WorkTreeNode
{
    public WorkLedgerLeafNode(string workId, string leafKey)
        : base(WorkLedgerLeaves.Name(leafKey), WorkLedgerLeaves.Icon(leafKey))
    {
        WorkId = workId;
        LeafKey = leafKey;
    }

    public string WorkId { get; }

    public string LeafKey { get; }

    public override bool HasChildren => false;

    public override string NodeKey => string.Concat(WorkId, "|Ledger|", LeafKey);
}

public sealed class WorkCategoryNode : WorkTreeNode
{
    public WorkCategoryNode(
        string workId,
        string domainKey,
        WorkCategoryRow category,
        IEnumerable<ITreeNode> children)
        : base(category.Name, IconKeys.File)
    {
        WorkId = workId;
        DomainKey = domainKey;
        Key = category.Key;

        Adopt(children);
    }

    public string WorkId { get; }

    public string DomainKey { get; }

    public string Key { get; }

    public override bool HasChildren => true;

    public override string NodeKey => string.Concat(WorkId, "|", DomainKey, "|", Key);
}

public sealed class WorkEntryNode : WorkTreeNode
{
    private string? _label;
    private string? _labelTitle;
    private CultureInfo? _labelCulture;
    private CultureInfo? _labelUiCulture;

    public WorkEntryNode(string workId, string domainKey, WorkIndexEntry entry)
        : this(workId, domainKey, entry, [])
    {
    }

    public WorkEntryNode(string workId, string domainKey, WorkIndexEntry entry, IEnumerable<ITreeNode> children)
        : base(entry.Title, WorkDomains.Find(domainKey)?.IconKey ?? IconKeys.File)
    {
        WorkId = workId;
        DomainKey = domainKey;
        Id = entry.Id;
        ParentId = entry.ParentId;
        CategoryKey = entry.CategoryKey;
        Words = entry.Words;
        Number = domainKey switch
        {
            WorkDomains.ChapterKey => WorkChapterNumbers.Of(entry),
            WorkDomains.VolumeKey => WorkFrame.Volume(entry.Id),
            WorkDomains.BlueprintKey => WorkIdentity.ChapterNumber(entry.ChapterId),
            _ => 0
        };

        if (domainKey == WorkDomains.ChapterKey)
        {
            Polish = entry.Polish?.State ?? WorkPolishState.None;

            if (entry.Words > 0)
            {
                Detail = WorksText.SummaryWords(entry.Words);
            }
        }

        Adopt(children);
    }

    public string WorkId { get; }

    public string DomainKey { get; }

    public string Id { get; }

    public string? ParentId { get; }

    public string? CategoryKey { get; }

    public int Words { get; }

    public int Number { get; }

    public override string Label
    {
        get
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            CultureInfo uiCulture = CultureInfo.CurrentUICulture;

            if (_label is null
                || _labelTitle != Title
                || !culture.IsReadOnly
                || !uiCulture.IsReadOnly
                || !ReferenceEquals(culture, _labelCulture)
                || !ReferenceEquals(uiCulture, _labelUiCulture))
            {
                _label = DomainKey == WorkDomains.VolumeKey
                    ? WorkVolumeLabel.Compose(Number, Title)
                    : WorkChapterLabel.Compose(Id, Number, Title);
                _labelTitle = Title;
                _labelCulture = culture;
                _labelUiCulture = uiCulture;
            }

            return _label;
        }
    }

    public override string NodeKey => string.Concat(WorkId, "|", DomainKey, "|", Id);
}

public static class WorkVolumeLabel
{
    public static string Compose(int number, string title)
    {
        string label = WorksText.DefaultVolumeName(number);
        return number <= 0 ? title : title.Length == 0 || title == label ? label : WorksText.LabelVolume(number, title);
    }
}

public static class WorkChapterLabel
{
    public static int Number(string chapterId, int projected)
    {
        return projected > 0 ? projected : WorkIdentity.ChapterNumber(chapterId);
    }

    public static string Compose(string chapterId, int number, string title)
    {
        if (number <= 0)
        {
            return title;
        }

        string numbered = WorksText.DefaultChapterName(number);

        return title.Length == 0 || title == numbered || Placeholder(chapterId, title)
            ? numbered
            : WorksText.LabelChapter(number, title);
    }

    private static bool Placeholder(string chapterId, string title)
    {
        int own = WorkIdentity.ChapterNumber(chapterId);

        return own > 0 && title == WorksText.DefaultChapterName(own);
    }
}
