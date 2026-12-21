using System;
using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.UI.Controls;

public class FormFlowPanel : Panel
{
    private const double Epsilon = 0.001;

    public static readonly DependencyProperty FractionProperty =
        DependencyProperty.RegisterAttached(
            "Fraction",
            typeof(double),
            typeof(FormFlowPanel),
            new FrameworkPropertyMetadata(
                1.0,
                FrameworkPropertyMetadataOptions.AffectsParentMeasure
                    | FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static readonly DependencyProperty ColumnSpacingProperty =
        DependencyProperty.Register(
            nameof(ColumnSpacing),
            typeof(double),
            typeof(FormFlowPanel),
            new FrameworkPropertyMetadata(
                0.0,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty RowSpacingProperty =
        DependencyProperty.Register(
            nameof(RowSpacing),
            typeof(double),
            typeof(FormFlowPanel),
            new FrameworkPropertyMetadata(
                0.0,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    public static double GetFraction(DependencyObject element)
    {
        return (double)element.GetValue(FractionProperty);
    }

    public static void SetFraction(DependencyObject element, double value)
    {
        element.SetValue(FractionProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width;

        if (double.IsInfinity(width) || width <= 0)
        {
            double stacked = 0;
            double widest = 0;

            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widest = Math.Max(widest, child.DesiredSize.Width);
                stacked += child.DesiredSize.Height + RowSpacing;
            }

            return new Size(widest, Math.Max(0, stacked - RowSpacing));
        }

        return new Size(width, Layout(width, arrange: false));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, arrange: true);

        return finalSize;
    }

    private double Layout(double width, bool arrange)
    {
        UIElementCollection children = InternalChildren;
        double y = 0;
        int index = 0;

        while (index < children.Count)
        {
            int start = index;
            double sum = 0;

            while (index < children.Count)
            {
                double fraction = Fraction(children[index]);

                if (index > start && sum + fraction > 1 + Epsilon)
                {
                    break;
                }

                sum += fraction;
                index++;
            }

            int count = index - start;
            double gaps = (count - 1) * ColumnSpacing;
            double usable = Math.Max(0, width - gaps);
            double denom = sum > 0 ? sum : 1;
            double rowHeight = 0;

            for (int offset = 0; offset < count; offset++)
            {
                UIElement child = children[start + offset];
                double slot = Fraction(child) / denom * usable;

                child.Measure(new Size(slot, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            if (arrange)
            {
                double x = 0;

                for (int offset = 0; offset < count; offset++)
                {
                    UIElement child = children[start + offset];
                    double slot = Fraction(child) / denom * usable;

                    child.Arrange(new Rect(x, y, slot, rowHeight));
                    x += slot + ColumnSpacing;
                }
            }

            y += rowHeight + RowSpacing;
        }

        return Math.Max(0, y - RowSpacing);
    }

    private static double Fraction(UIElement child)
    {
        return Math.Clamp(GetFraction(child), Epsilon, 1.0);
    }
}
