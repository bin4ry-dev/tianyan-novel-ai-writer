using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Documents;
using TY.Framework.UI.Menus;
using TY.Framework.UI.Trees;

namespace TY.Framework.UI.Navigation;

public partial class NavigationPanelViewModel : ObservableObject
{
    private readonly DocumentTabHost _documents;

    private readonly ILogger<NavigationPanelViewModel> _logger;

    private IReadOnlyList<MenuEntry>? _menu;

    public NavigationPanelViewModel(
        string title,
        IEnumerable<NavigationLeaf> leaves,
        DocumentTabHost documents,
        ILogger<NavigationPanelViewModel> logger)
        : this(title, leaves, [], documents, logger)
    {
    }

    public NavigationPanelViewModel(
        string title,
        IEnumerable<NavigationLeaf> leaves,
        IEnumerable<NavigationGroup> businesses,
        DocumentTabHost documents,
        ILogger<NavigationPanelViewModel> logger)
    {
        Title = title;
        _groups = NavigationGroups.Populate(leaves, businesses);
        _documents = documents;
        _logger = logger;
    }

    public string Title { get; }

    public IReadOnlyList<ITreeNode> Roots => Groups.Count == 1
        ? Groups[0].Children
        : [.. Groups];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Roots))]
    private IReadOnlyList<NavigationGroup> _groups;

    [ObservableProperty]
    private ITreeNode? _selectedNode;

    public IReadOnlyList<MenuEntry> Menu =>
        _menu ??= [MenuEntries.CollapseAll(CollapseAllCommand)];

    partial void OnSelectedNodeChanged(ITreeNode? value)
    {
        if (value is NavigationLeaf leaf)
        {
            Open(leaf);
        }
    }

    [RelayCommand]
    private void Activate(ITreeNode node)
    {
        if (node is NavigationLeaf leaf)
        {
            Open(leaf);
        }
    }

    [RelayCommand]
    private void Open(NavigationLeaf leaf)
    {
        string id = leaf.GroupKey + ":" + leaf.Title;

        if (_documents.ActiveTab?.Id == id)
        {
            return;
        }

        _logger.LogInformation("打开业务 {Business}", leaf.Title);

        _documents.Open(id, leaf.Title, leaf.Page, leaf.GuideFactory);
    }

    [RelayCommand]
    private void CollapseAll()
    {
        foreach (NavigationGroup group in Groups)
        {
            group.IsExpanded = false;

            foreach (ITreeNode child in group.Children)
            {
                child.IsExpanded = false;
            }
        }

        Groups = [.. Groups];
    }
}
