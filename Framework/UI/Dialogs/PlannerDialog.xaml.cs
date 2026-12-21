using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TY.Framework.UI.Dialogs;

public partial class PlannerDialog : Window
{
    private readonly PlannerRequest _request;

    private readonly IPlannerShape _shape;

    private readonly Dictionary<string, int> _edited = new(StringComparer.Ordinal);

    private bool _shaping;

    private bool _validRow = true;

    public PlannerDialog(PlannerRequest request, IPlannerShape shape)
    {
        _request = request;
        _shape = shape;

        InitializeComponent();

        DataContext = request;

        Loaded += OnLoaded;
    }

    public PlannerAnswer? Answer { get; private set; }

    private string ChoiceKey => ChoiceBox.SelectedValue as string ?? _request.ChoiceKey;

    private int Value => Whole(ValueBox.Text) ?? 0;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_request.Value <= 0)
        {
            ValueBox.Text = string.Empty;
        }

        ValueBox.Focus();
        ValueBox.SelectAll();

        foreach ((string key, int value) in _request.InitialEdits)
        {
            _edited[key] = value;
        }

        Shape();
    }

    private void OnChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        Shape();
    }

    private void OnValueChanged(object sender, TextChangedEventArgs e)
    {
        Shape();
    }

    private void OnRowChanged(object sender, RoutedEventArgs e)
    {
        if (!_shaping && sender is TextBox box && box.Tag is PlannerRow)
        {
            Commit(box);
        }
    }

    private void OnConfirmKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox { Tag: PlannerRow } box)
        {
            e.Handled = true;

            if (Commit(box))
            {
                Settle(true);
            }
        }
    }

    private bool Commit(TextBox box)
    {
        if (box.Tag is not PlannerRow row)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(box.Text))
        {
            _validRow = true;

            if (row.Primary)
            {
                ValueBox.Text = string.Empty;
            }
            else
            {
                _edited.Remove(row.Key);
            }

            return Shape();
        }

        int? parsed = Whole(box.Text);
        _validRow = parsed is not null;

        if (!_validRow)
        {
            PlanButton.IsEnabled = false;
            StepButton.IsEnabled = false;

            return false;
        }

        int value = parsed!.Value;

        if (row.Primary)
        {
            ValueBox.Text = value.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            _edited[row.Key] = value;
        }

        return Shape();
    }

    private bool Shape()
    {
        if (_shaping || ValueBox is null || GroupList is null || PlanButton is null || StepButton is null)
        {
            return false;
        }

        _shaping = true;

        try
        {
            PlannerShaped shaped = _shape.Shape(ChoiceKey, Value, _edited);
            GroupList.ItemsSource = shaped.Groups;
            WarningText.Text = shaped.Warning;
            WarningText.Visibility = shaped.Warning.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            PlanButton.IsEnabled = shaped.Feasible && _validRow;
            StepButton.IsEnabled = shaped.Feasible && _validRow;

            return shaped.Feasible && _validRow;
        }
        finally
        {
            _shaping = false;
        }
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnPlan(object sender, RoutedEventArgs e)
    {
        Settle(true);
    }

    private void OnStep(object sender, RoutedEventArgs e)
    {
        Settle(false);
    }

    private void Settle(bool planned)
    {
        if (Keyboard.FocusedElement is TextBox { Tag: PlannerRow } box && !Commit(box))
        {
            return;
        }

        if (!Shape())
        {
            return;
        }

        Answer = new PlannerAnswer(
            ChoiceKey,
            Value,
            planned)
        {
            Edited = new Dictionary<string, int>(_edited, StringComparer.Ordinal)
        };

        DialogResult = true;
    }

    private static int? Whole(string text)
    {
        return int.TryParse(
            text.Trim(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int value) && value >= 0
                ? value
                : null;
    }
}
