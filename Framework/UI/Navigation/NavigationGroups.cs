using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Trees;

namespace TY.Framework.UI.Navigation;

public sealed class NavigationGroup : ITreeNode
{
    private readonly List<ITreeNode> _children;

    public NavigationGroup(string key, string title, string iconKey, int order)
        : this(key, title, iconKey, order, string.Empty, [])
    {
    }

    public NavigationGroup(
        string key,
        string title,
        string iconKey,
        int order,
        string parentKey,
        IEnumerable<ITreeNode> children)
    {
        Key = key;
        Title = title;
        IconKey = iconKey;
        Order = order;
        ParentKey = parentKey;
        _children = [.. children];
    }

    public string Key { get; }

    public string Title { get; }

    public string IconKey { get; }

    public int Order { get; }

    public string ParentKey { get; }

    public IReadOnlyList<ITreeNode> Children => _children;

    public bool HasChildren => _children.Count > 0;

    public bool IsExpanded { get; set; }

    public IEnumerable<NavigationLeaf> Pages => _children.OfType<NavigationLeaf>();

    public NavigationGroup With(IEnumerable<ITreeNode> children)
    {
        return new NavigationGroup(Key, Title, IconKey, Order, ParentKey, children);
    }

    public Task EnsureChildrenAsync(CancellationToken token)
    {
        return Task.CompletedTask;
    }
}

public static class NavigationGroups
{
    public const string Appearance = "Appearance";

    public const string General = "General";

    public const string Data = "Data";

    public const string Platform = "Platform";

    public const string Assistant = "Assistant";

    public static IReadOnlyList<NavigationGroup> All { get; } =
    [
        new NavigationGroup(Appearance, NavigationText.GroupAppearance, IconKeys.Appearance, 100),
        new NavigationGroup(General, NavigationText.GroupGeneral, IconKeys.Config, 200),
        new NavigationGroup(Data, NavigationText.GroupData, IconKeys.File, 250),
        new NavigationGroup(Platform, NavigationText.GroupPlatform, IconKeys.Settings, 300),
        new NavigationGroup(Assistant, NavigationText.GroupAssistant, IconKeys.Assistant, 400)
    ];

    public static NavigationGroup? Find(string key)
    {
        return All.FirstOrDefault(group => group.Key == key);
    }

    public static NavigationGroup ForBusiness(
        string key,
        string title,
        string iconKey,
        int order,
        string parentKey,
        IEnumerable<NavigationLeaf> pages)
    {
        return new NavigationGroup(key, title, iconKey, order, parentKey, pages.OrderBy(page => page.Order));
    }

    public static IReadOnlyList<NavigationGroup> Populate(IEnumerable<NavigationLeaf> leaves)
    {
        return Populate(leaves, []);
    }

    public static IReadOnlyList<NavigationGroup> Populate(
        IEnumerable<NavigationLeaf> leaves,
        IEnumerable<NavigationGroup> businesses)
    {
        Dictionary<string, List<(int Order, ITreeNode Node)>> byGroup = [];

        foreach (NavigationLeaf leaf in leaves)
        {
            Bucket(byGroup, leaf.GroupKey).Add((leaf.Order, leaf));
        }

        foreach (NavigationGroup business in businesses)
        {
            Bucket(byGroup, business.ParentKey).Add((business.Order, business));
        }

        return All
            .Where(group => byGroup.ContainsKey(group.Key))
            .OrderBy(group => group.Order)
            .Select(group => group.With(byGroup[group.Key]
                .OrderBy(entry => entry.Order)
                .Select(entry => entry.Node)))
            .ToList();
    }

    private static List<(int Order, ITreeNode Node)> Bucket(
        Dictionary<string, List<(int Order, ITreeNode Node)>> byGroup,
        string groupKey)
    {
        if (!byGroup.TryGetValue(groupKey, out List<(int Order, ITreeNode Node)>? bucket))
        {
            bucket = [];
            byGroup[groupKey] = bucket;
        }

        return bucket;
    }
}
