using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Documents;
using TY.Framework.UI.Guides;
using TY.Framework.UI.Navigation;

namespace TY.Framework.UI.Shell;

public partial class ShellViewModel : ObservableObject
{
    private readonly ICloseGuard _closeGuard;

    private readonly IGuide _guide;

    private readonly ILogger<ShellViewModel> _logger;

    public ShellViewModel(
        IEnumerable<NavigationItem> items,
        IEnumerable<ChatSlot> chat,
        IEnumerable<StatusSlot> status,
        DocumentTabHost documents,
        ShellStateStore state,
        ICloseGuard closeGuard,
        IGuide guide,
        ILogger<ShellViewModel> logger)
    {
        _closeGuard = closeGuard;
        _guide = guide;
        _logger = logger;
        Items = items.OrderBy(item => item.Order).ToList();
        Chat = chat.FirstOrDefault() ?? ChatSlot.Empty;
        Status = status.Where(slot => slot.IsFilled).OrderBy(slot => slot.Order).ToList();
        Documents = documents;

        documents.PropertyChanged += OnDocumentsChanged;

        ShellState stored = state.Current;

        _isLeftBarExpanded = stored.IsLeftBarExpanded;
        SelectedItem = Items.FirstOrDefault(item => item.Title == stored.SelectedEntry) ?? Items.FirstOrDefault();
    }

    public bool RequestClose()
    {
        bool allowed = _closeGuard.AllowsClose();

        if (!allowed)
        {
            _logger.LogInformation("用户取消了关闭");
        }

        return allowed;
    }

    public IReadOnlyList<NavigationItem> Items { get; }

    public ChatSlot Chat { get; }

    public IReadOnlyList<StatusSlot> Status { get; }

    public DocumentTabHost Documents { get; }

    public bool HasGuide => Documents.ActiveTab?.HasGuide == true;

    [ObservableProperty]
    private NavigationItem? _selectedItem;

    [ObservableProperty]
    private bool _isLeftBarExpanded = true;

    [RelayCommand(CanExecute = nameof(HasGuide))]
    private void ShowGuide()
    {
        if (Documents.ActiveTab?.Guide() is { IsEmpty: false } topic)
        {
            _guide.Show(topic);
        }
    }

    private void OnDocumentsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DocumentTabHost.ActiveTab))
        {
            return;
        }

        OnPropertyChanged(nameof(HasGuide));

        ShowGuideCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedItemChanged(NavigationItem? value)
    {
        if (value is null)
        {
            return;
        }

        _logger.LogInformation("切换导航入口 {Entry}", value.Title);
    }

    partial void OnIsLeftBarExpandedChanged(bool value)
    {
        _logger.LogDebug("左侧栏 {State}", value ? "展开" : "折叠");
    }
}
