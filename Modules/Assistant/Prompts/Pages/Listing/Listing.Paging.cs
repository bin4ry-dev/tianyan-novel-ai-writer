using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.UI.Collections;

namespace TY.Modules.Assistant.Prompts;

public sealed partial class PromptPaging : ObservableObject
{
    private readonly PromptsSession _session;

    private int _seen = -1;

    public PromptPaging(PromptsSession session)
    {
        _session = session;

        View.PropertyChanged += OnViewChanged;
    }

    public PagedView<PromptItem> View { get; } = new(item => item.Title + " " + item.Badges);

    public IReadOnlyList<PromptCategory> Categories { get; } = PromptCategories.All;

    public string Title => PromptsText.SectionListSet(IsOwned ? PromptsText.LabelUser : PromptsText.LabelBuiltIn);

    public string SwitchAction => PromptsText.ButtonSwitchTo(IsOwned ? PromptsText.LabelBuiltIn : PromptsText.LabelUser);

    public string Hint
    {
        get
        {
            if (View.All.Count == 0)
            {
                return IsOwned ? PromptsText.ListNoneUser : PromptsText.ListNoneBuiltIn;
            }

            return View.IsEmpty ? CollectionsText.NoMatch : string.Empty;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(SwitchAction))]
    private bool _isOwned;

    [ObservableProperty]
    private PromptCategory _selectedCategory = PromptCategories.All[0];

    public void Refresh()
    {
        _seen = _session.Revision;

        string category = SelectedCategory.Key;

        View.Reset((IsOwned ? _session.Owned : _session.BuiltIns)
            .Where(item => PromptCategories.Of(item.Record.Scope) == category));

        OnPropertyChanged(nameof(Hint));
    }

    public void RefreshIfStale()
    {
        if (_seen != _session.Revision)
        {
            Refresh();
        }
    }

    partial void OnIsOwnedChanged(bool value)
    {
        Refresh();
    }

    partial void OnSelectedCategoryChanged(PromptCategory value)
    {
        Refresh();
    }

    private void OnViewChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(Hint));
    }
}
