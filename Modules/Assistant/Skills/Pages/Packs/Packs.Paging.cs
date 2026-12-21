using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.UI.Collections;

namespace TY.Modules.Assistant.Skills;

public sealed partial class SkillPaging : ObservableObject
{
    private readonly SkillsSession _session;

    private int _seen = -1;

    public SkillPaging(SkillsSession session)
    {
        _session = session;

        View.PropertyChanged += OnViewChanged;
    }

    public PagedView<SkillItem> View { get; } = new(item => item.Title + " " + item.Badges);

    public IReadOnlyList<SkillCategory> Categories { get; } = SkillCategories.All;

    public string Title => SkillsText.SectionListSet(IsOwned ? SkillsText.LabelUser : SkillsText.LabelBuiltIn);

    public string SwitchAction => SkillsText.ButtonSwitchTo(IsOwned ? SkillsText.LabelBuiltIn : SkillsText.LabelUser);

    public string Hint
    {
        get
        {
            if (View.All.Count == 0)
            {
                return IsOwned ? SkillsText.ListNoneUser : SkillsText.ListNoneBuiltIn;
            }

            return View.IsEmpty ? CollectionsText.NoMatch : string.Empty;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(SwitchAction))]
    private bool _isOwned;

    [ObservableProperty]
    private SkillCategory _selectedCategory = SkillCategories.All[0];

    public void Refresh()
    {
        _seen = _session.Revision;

        string category = SelectedCategory.Key;

        View.Reset((IsOwned ? _session.Owned : _session.BuiltIns)
            .Where(item => SkillCategories.Of(item.Pack.PromptScope) == category));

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

    partial void OnSelectedCategoryChanged(SkillCategory value)
    {
        Refresh();
    }

    private void OnViewChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(Hint));
    }
}
