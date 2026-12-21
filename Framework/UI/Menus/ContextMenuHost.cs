using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TY.Framework.UI.Controls;

namespace TY.Framework.UI.Menus;

public static class ContextMenuHost
{
    public static readonly DependencyProperty EntriesProperty = DependencyProperty.RegisterAttached(
        "Entries",
        typeof(IEnumerable<MenuEntry>),
        typeof(ContextMenuHost),
        new PropertyMetadata(null, OnEntriesChanged));

    public static readonly DependencyProperty SelectsOnRightClickProperty = DependencyProperty.RegisterAttached(
        "SelectsOnRightClick",
        typeof(bool),
        typeof(ContextMenuHost),
        new PropertyMetadata(false, OnSelectsOnRightClickChanged));

    public static void SetEntries(DependencyObject element, IEnumerable<MenuEntry>? value)
    {
        element.SetValue(EntriesProperty, value);
    }

    public static IEnumerable<MenuEntry>? GetEntries(DependencyObject element)
    {
        return (IEnumerable<MenuEntry>?)element.GetValue(EntriesProperty);
    }

    public static void SetSelectsOnRightClick(DependencyObject element, bool value)
    {
        element.SetValue(SelectsOnRightClickProperty, value);
    }

    public static bool GetSelectsOnRightClick(DependencyObject element)
    {
        return (bool)element.GetValue(SelectsOnRightClickProperty);
    }

    public static ContextMenu? Build(IEnumerable<MenuEntry>? entries)
    {
        if (entries is null)
        {
            return null;
        }

        ContextMenu menu = new();

        foreach (MenuEntry entry in entries)
        {
            menu.Items.Add(entry.IsDivider ? new Separator() : Item(entry));
        }

        return menu.Items.Count > 0 ? menu : null;
    }

    public static ListBoxItem? Row(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ListBoxItem row)
            {
                return row;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return null;
    }

    private static MenuItem Item(MenuEntry entry)
    {
        MenuItem item = new()
        {
            Header = entry.Title,
            Command = entry.Command,
            CommandParameter = entry.Parameter,
            IsChecked = entry.IsChecked,
            IsEnabled = entry.IsEnabled
        };

        if (entry.Detail.Length > 0)
        {
            item.InputGestureText = entry.Detail;
        }

        if (entry.IconKey.Length > 0)
        {
            item.Icon = new AppIcon { IconKey = entry.IconKey, Width = 14, Height = 14 };
        }

        foreach (MenuEntry child in entry.Children)
        {
            item.Items.Add(child.IsDivider ? new Separator() : Item(child));
        }

        return item;
    }

    private static void OnEntriesChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            element.ContextMenu = Build(args.NewValue as IEnumerable<MenuEntry>);
        }
    }

    private static void OnSelectsOnRightClickChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        element.PreviewMouseRightButtonDown -= OnRightButtonDown;

        if (args.NewValue is true)
        {
            element.PreviewMouseRightButtonDown += OnRightButtonDown;
        }
    }

    private static void OnRightButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (Row(args.OriginalSource as DependencyObject) is { } row)
        {
            row.IsSelected = true;
        }
    }
}
