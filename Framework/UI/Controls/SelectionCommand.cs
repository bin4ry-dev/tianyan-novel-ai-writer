using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace TY.Framework.UI.Controls;

public static class SelectionCommand
{
    private static readonly DependencyProperty InteractionProperty = DependencyProperty.RegisterAttached(
        "Interaction",
        typeof(bool),
        typeof(SelectionCommand),
        new PropertyMetadata(false));

    private static readonly DependencyProperty OriginalSelectionProperty = DependencyProperty.RegisterAttached(
        "OriginalSelection",
        typeof(object),
        typeof(SelectionCommand),
        new PropertyMetadata(null));

    private static readonly DependencyProperty SelectionChangedProperty = DependencyProperty.RegisterAttached(
        "SelectionChanged",
        typeof(bool),
        typeof(SelectionCommand),
        new PropertyMetadata(false));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command",
        typeof(ICommand),
        typeof(SelectionCommand),
        new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty ParameterProperty = DependencyProperty.RegisterAttached(
        "Parameter",
        typeof(object),
        typeof(SelectionCommand),
        new PropertyMetadata(null));

    public static ICommand? GetCommand(DependencyObject target)
    {
        return target.GetValue(CommandProperty) as ICommand;
    }

    public static void SetCommand(DependencyObject target, ICommand? value)
    {
        target.SetValue(CommandProperty, value);
    }

    public static object? GetParameter(DependencyObject target)
    {
        return target.GetValue(ParameterProperty);
    }

    public static void SetParameter(DependencyObject target, object? value)
    {
        target.SetValue(ParameterProperty, value);
    }

    private static void OnCommandChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not ComboBox combo)
        {
            return;
        }

        combo.DropDownOpened -= OnDropDownOpened;
        combo.DropDownClosed -= OnDropDownClosed;
        combo.PreviewKeyDown -= OnInteraction;
        combo.PreviewMouseWheel -= OnInteraction;
        combo.SelectionChanged -= OnSelectionChanged;
        Clear(combo);

        if (args.NewValue is ICommand)
        {
            combo.DropDownOpened += OnDropDownOpened;
            combo.DropDownClosed += OnDropDownClosed;
            combo.PreviewKeyDown += OnInteraction;
            combo.PreviewMouseWheel += OnInteraction;
            combo.SelectionChanged += OnSelectionChanged;
        }
    }

    private static void OnDropDownOpened(object? sender, EventArgs args)
    {
        if (sender is ComboBox combo)
        {
            Begin(combo);
        }
    }

    private static void OnDropDownClosed(object? sender, EventArgs args)
    {
        if (sender is ComboBox combo)
        {
            if ((bool)combo.GetValue(SelectionChangedProperty))
            {
                Apply(combo);
            }
            else
            {
                Clear(combo);
            }
        }
    }

    private static void OnInteraction(object sender, RoutedEventArgs args)
    {
        ComboBox combo = (ComboBox)sender;

        if (args is KeyEventArgs key && !IsSelectionKey(key.Key))
        {
            return;
        }

        if (!combo.IsDropDownOpen)
        {
            Begin(combo);
            combo.Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() =>
                {
                    if (!(bool)combo.GetValue(SelectionChangedProperty) && !combo.IsDropDownOpen)
                    {
                        Clear(combo);
                    }
                }));
        }
    }

    private static void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        ComboBox combo = (ComboBox)sender;

        if (args.AddedItems.Count == 0
            || !(bool)combo.GetValue(InteractionProperty))
        {
            return;
        }

        if (combo.IsDropDownOpen)
        {
            combo.SetValue(SelectionChangedProperty, true);

            return;
        }

        Apply(combo);
    }

    private static void Begin(ComboBox combo)
    {
        combo.SetValue(InteractionProperty, true);
        combo.SetValue(OriginalSelectionProperty, combo.SelectedItem);
        combo.SetValue(SelectionChangedProperty, false);
    }

    private static void Apply(ComboBox combo)
    {
        object? original = combo.GetValue(OriginalSelectionProperty);

        if (Equals(original, combo.SelectedItem))
        {
            Clear(combo);

            return;
        }

        Clear(combo);
        combo.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateSource();
        combo.GetBindingExpression(Selector.SelectedItemProperty)?.UpdateSource();

        ICommand? command = GetCommand(combo);
        object? parameter = GetParameter(combo);

        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }
    }

    private static bool IsSelectionKey(Key key)
    {
        return key is Key.Up or Key.Down or Key.Left or Key.Right
            or Key.Home or Key.End or Key.PageUp or Key.PageDown
            or Key.Enter or Key.Space;
    }

    private static void Clear(ComboBox combo)
    {
        combo.SetValue(InteractionProperty, false);
        combo.SetValue(OriginalSelectionProperty, null);
        combo.SetValue(SelectionChangedProperty, false);
    }
}
