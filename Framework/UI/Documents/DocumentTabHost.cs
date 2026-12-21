using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Guides;
using TY.Framework.UI.Menus;

namespace TY.Framework.UI.Documents;

public partial class DocumentTab : ObservableObject
{
    private readonly Func<GuideTopic>? _guide;

    private GuideTopic? _topic;

    public DocumentTab(string id, string title, object content, Func<GuideTopic>? guide = null)
    {
        Id = id;
        Content = content;
        Title = title;
        _guide = guide;
    }

    public string Id { get; }

    public object Content { get; }

    public bool HasGuide => Guide() is { IsEmpty: false };

    public GuideTopic? Guide()
    {
        return _guide is null ? null : _topic ??= _guide();
    }

    public bool IsHome => Id == DocumentTabHost.HomeId;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _isPinned;
}

public partial class DocumentTabHost : ObservableObject
{
    public const int MaxOpenDocuments = 5;

    public const string HomeId = "Home";

    private readonly List<DocumentTab> _accessOrder = new();

    private readonly ObservableCollection<DocumentTab> _tabs = new();

    private readonly ILogger<DocumentTabHost> _logger;

    private readonly DocumentTab _home;

    private IReadOnlyList<MenuEntry>? _menu;

    public DocumentTabHost(ILogger<DocumentTabHost> logger, Func<object> homeContentFactory)
    {
        _logger = logger;
        _home = new DocumentTab(HomeId, DocumentsText.HomeTab, homeContentFactory());

        Tabs = new ReadOnlyObservableCollection<DocumentTab>(_tabs);

        ShowHome();
    }

    public ReadOnlyObservableCollection<DocumentTab> Tabs { get; }

    public DocumentTab Home => _home;

    public event Action<DocumentTab?>? Flushing;

    public IReadOnlyList<MenuEntry> Menu =>
        _menu ??=
        [
            new MenuEntry(DocumentsText.MenuClose, CloseActiveCommand),
            new MenuEntry(DocumentsText.MenuCloseOthers, CloseOthersCommand),
            new MenuEntry(DocumentsText.MenuCloseAll, CloseAllCommand)
        ];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CloseActiveCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseOthersCommand))]
    private DocumentTab? _activeTab;

    public DocumentTab Open(string id, string title, object content, Func<GuideTopic>? guide = null)
    {
        if (id == HomeId)
        {
            ShowHome();

            return _home;
        }

        DocumentTab? existing = _tabs.FirstOrDefault(tab => tab.Id == id);

        if (existing is not null)
        {
            Activate(existing);

            return existing;
        }

        HideHome();

        if (_tabs.Count >= MaxOpenDocuments)
        {
            EvictLeastRecentlyUsed();
        }

        DocumentTab opened = new(id, title, content, guide);
        _tabs.Add(opened);
        Activate(opened);

        CloseOthersCommand.NotifyCanExecuteChanged();

        _logger.LogDebug("打开内容标签，当前 {Count} 个", _tabs.Count);

        return opened;
    }

    public void Activate(DocumentTab tab)
    {
        if (!_tabs.Contains(tab))
        {
            return;
        }

        _accessOrder.Remove(tab);
        _accessOrder.Add(tab);

        ActiveTab = tab;
    }

    public void Close(DocumentTab tab)
    {
        if (!_tabs.Remove(tab))
        {
            return;
        }

        Flushing?.Invoke(tab);

        _accessOrder.Remove(tab);

        if (ReferenceEquals(ActiveTab, tab))
        {
            ActiveTab = _accessOrder.LastOrDefault();
        }

        _logger.LogDebug("关闭内容标签，剩余 {Count} 个", _tabs.Count);

        if (_tabs.Count == 0)
        {
            ShowHome();
        }
    }

    public void Flush()
    {
        Flushing?.Invoke(null);
    }

    [RelayCommand]
    public void CloseAll()
    {
        DocumentTab[] closing = [.. _tabs.Where(tab => !tab.IsHome)];

        _tabs.Clear();
        _accessOrder.Clear();

        foreach (DocumentTab tab in closing)
        {
            Flushing?.Invoke(tab);
        }

        ShowHome();

        _logger.LogDebug("关闭全部内容标签，共 {Count} 个", closing.Length);
    }

    [RelayCommand(CanExecute = nameof(CanCloseActive))]
    private void CloseActive()
    {
        if (ActiveTab is { IsHome: false } tab)
        {
            Close(tab);
        }
    }

    private bool CanCloseActive()
    {
        return ActiveTab is { IsHome: false };
    }

    [RelayCommand]
    private void CloseTab(DocumentTab? tab)
    {
        if (tab is { IsHome: false })
        {
            Close(tab);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCloseOthers))]
    private void CloseOthers()
    {
        if (ActiveTab is not { IsHome: false } kept)
        {
            return;
        }

        foreach (DocumentTab tab in _tabs.Where(tab => !ReferenceEquals(tab, kept)).ToList())
        {
            _tabs.Remove(tab);
            _accessOrder.Remove(tab);

            if (!tab.IsHome)
            {
                Flushing?.Invoke(tab);
            }
        }

        Activate(kept);

        CloseOthersCommand.NotifyCanExecuteChanged();

        _logger.LogDebug("只留下一个内容标签");
    }

    private bool CanCloseOthers()
    {
        return ActiveTab is { IsHome: false } && _tabs.Count > 1;
    }

    private void ShowHome()
    {
        if (!_tabs.Contains(_home))
        {
            _tabs.Insert(0, _home);
        }

        Activate(_home);

        _logger.LogDebug("回到主页标签");
    }

    private void HideHome()
    {
        _tabs.Remove(_home);
        _accessOrder.Remove(_home);
    }

    private void EvictLeastRecentlyUsed()
    {
        DocumentTab? victim = _accessOrder.FirstOrDefault(tab => !tab.IsPinned);

        if (victim is null)
        {
            return;
        }

        Close(victim);
    }
}
