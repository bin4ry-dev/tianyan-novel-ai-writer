using System.Collections.Generic;
using System.Windows.Input;
using TY.Framework.UI.Controls;

namespace TY.Framework.UI.Menus;

public sealed record MenuEntry(string Title, string IconKey, ICommand? Command, object? Parameter)
{
    public static readonly MenuEntry Divider = new(string.Empty, string.Empty, null, null);

    public MenuEntry(string title, ICommand command)
        : this(title, string.Empty, command, null)
    {
    }

    public MenuEntry(string title, ICommand command, object? parameter)
        : this(title, string.Empty, command, parameter)
    {
    }

    public bool IsDivider => ReferenceEquals(this, Divider);

    public IReadOnlyList<MenuEntry> Children { get; init; } = [];

    public bool IsChecked { get; init; }

    public bool IsExpanded { get; init; } = true;

    public bool IsEnabled { get; init; } = true;

    public string Detail { get; init; } = string.Empty;

    public bool IsHeader => Children.Count > 0;
}

public static class MenuChoices
{
    public static MenuEntry Nested<T>(
        string title,
        IReadOnlyList<Choice<T>> choices,
        Choice<T> chosen,
        ICommand pick,
        bool enabled = true)
    {
        return new MenuEntry(title, string.Empty, null, null)
        {
            Detail = chosen.Name,
            IsEnabled = enabled,
            Children = [.. Rows(choices, chosen, pick)]
        };
    }

    public static MenuEntry Switch(
        string title,
        Choice<bool?> chosen,
        ICommand pick,
        bool enabled = true)
    {
        return new MenuEntry(title, string.Empty, pick, true)
        {
            IsChecked = chosen.Value == true,
            IsEnabled = enabled,
            Detail = chosen.Name
        };
    }

    private static IEnumerable<MenuEntry> Rows<T>(
        IReadOnlyList<Choice<T>> choices,
        Choice<T> chosen,
        ICommand pick)
    {
        foreach (Choice<T> choice in choices)
        {
            yield return new MenuEntry(choice.Name, string.Empty, pick, choice)
            {
                IsChecked = ReferenceEquals(choice, chosen)
            };
        }
    }
}

public static class MenuEntries
{
    public static MenuEntry Refresh(ICommand command)
    {
        return new MenuEntry(MenuText.Refresh, command);
    }

    public static MenuEntry CollapseAll(ICommand command)
    {
        return new MenuEntry(MenuText.CollapseAll, command);
    }

    public static IReadOnlyList<MenuEntry> Standard(ICommand collapseAll, ICommand refresh)
    {
        return [CollapseAll(collapseAll), Refresh(refresh)];
    }

    public static IReadOnlyList<MenuEntry> Compose(
        IEnumerable<MenuEntry> own,
        IEnumerable<MenuEntry> standard)
    {
        List<MenuEntry> composed = [.. own];

        if (composed.Count > 0)
        {
            composed.Add(MenuEntry.Divider);
        }

        composed.AddRange(standard);

        return composed;
    }
}
