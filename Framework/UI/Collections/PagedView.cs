using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TY.Framework.UI.Collections;

public interface IPagedView
{
    IEnumerable Page { get; }

    int PageSize { get; }

    int PageNumber { get; }

    int PageCount { get; }

    int Total { get; }

    int Columns { get; }

    bool IsTwoColumns { get; }

    string Summary { get; }

    ICommand PreviousCommand { get; }

    ICommand NextCommand { get; }

    ICommand ToggleLayoutCommand { get; }
}

public sealed partial class PagedView<T> : ObservableObject, IPagedView
    where T : class
{
    public const int DefaultPageSize = 10;

    public const int SingleColumnPageSize = 5;

    public const int RowsPerPage = 5;

    private readonly Func<T, string> _text;

    private readonly List<T> _all = [];

    private readonly List<string> _haystacks = [];

    private readonly List<T> _matched = [];

    private readonly List<T> _slice = [];

    private int _pageIndex;

    public PagedView(Func<T, string> text)
    {
        _text = text;
    }

    public ObservableCollection<T> Page { get; } = [];

    public IReadOnlyList<T> All => _all;

    public IReadOnlyList<T> Matched => _matched;

    public int PageSize => IsTwoColumns ? DefaultPageSize : SingleColumnPageSize;

    public int Total => _matched.Count;

    public int PageCount => Total == 0 ? 1 : ((Total - 1) / PageSize) + 1;

    public int PageNumber => _pageIndex + 1;

    public bool HasPrevious => _pageIndex > 0;

    public bool HasNext => _pageIndex + 1 < PageCount;

    public bool IsEmpty => Total == 0;

    public string Summary => CollectionsText.PageSummary(PageNumber, PageCount, Total);

    public int PageIndex
    {
        get => _pageIndex;
        set
        {
            _pageIndex = value;

            Rebuild();
        }
    }

    public int Columns => IsTwoColumns ? 2 : 1;

    ICommand IPagedView.PreviousCommand => PreviousCommand;

    IEnumerable IPagedView.Page => Page;

    ICommand IPagedView.NextCommand => NextCommand;

    ICommand IPagedView.ToggleLayoutCommand => ToggleLayoutCommand;

    [ObservableProperty]
    private string _filter = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Columns))]
    [NotifyPropertyChangedFor(nameof(PageSize))]
    private bool _isTwoColumns = true;

    public void Reset(IEnumerable<T> items)
    {
        _all.Clear();
        _all.AddRange(items);

        Project();

        _pageIndex = 0;

        Rebuild();
    }

    public void Refresh()
    {
        Project();

        Rebuild();
    }

    [RelayCommand(CanExecute = nameof(HasPrevious))]
    private void Previous()
    {
        PageIndex = _pageIndex - 1;
    }

    [RelayCommand(CanExecute = nameof(HasNext))]
    private void Next()
    {
        PageIndex = _pageIndex + 1;
    }

    [RelayCommand]
    private void ToggleLayout()
    {
        IsTwoColumns = !IsTwoColumns;
    }

    partial void OnFilterChanged(string value)
    {
        _pageIndex = 0;

        Rebuild();
    }

    partial void OnIsTwoColumnsChanged(bool value)
    {
        int previousPageSize = value ? SingleColumnPageSize : DefaultPageSize;
        int first = _pageIndex * previousPageSize;

        _pageIndex = first / PageSize;

        Rebuild();
    }

    private void Project()
    {
        _haystacks.Clear();

        foreach (T item in _all)
        {
            _haystacks.Add(_text(item));
        }
    }

    private void Rebuild()
    {
        string needle = Filter.Trim();

        _matched.Clear();

        for (int index = 0; index < _all.Count; index++)
        {
            if (needle.Length == 0
                || _haystacks[index].Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                _matched.Add(_all[index]);
            }
        }

        _pageIndex = Math.Clamp(_pageIndex, 0, PageCount - 1);

        _slice.Clear();

        int start = _pageIndex * PageSize;
        int stop = Math.Min(start + PageSize, _matched.Count);

        for (int index = start; index < stop; index++)
        {
            _slice.Add(_matched[index]);
        }

        Sync();

        OnPropertyChanged(nameof(PageIndex));
        OnPropertyChanged(nameof(PageNumber));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(HasPrevious));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Summary));

        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
    }

    private void Sync()
    {
        for (int index = 0; index < _slice.Count; index++)
        {
            if (index >= Page.Count)
            {
                Page.Add(_slice[index]);

                continue;
            }

            if (!ReferenceEquals(Page[index], _slice[index]))
            {
                Page[index] = _slice[index];
            }
        }

        while (Page.Count > _slice.Count)
        {
            Page.RemoveAt(Page.Count - 1);
        }
    }
}
