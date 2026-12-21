using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.UI.Chat;

public sealed class ChatActionBar : Control
{
    private TextBlock? _moment;

    private DateTimeOffset? _started;

    public ChatActionBar()
    {
        Loaded += (_, _) => Show();
        IsVisibleChanged += (_, args) =>
        {
            if (IsLoaded && args.NewValue is true)
            {
                Show();
            }
        };
    }

    private void Show()
    {
        if (Visibility == Visibility.Visible && Template is null && TryFindResource("ChatActionBarTemplate") is ControlTemplate template)
        {
            Template = template;
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Template is not null || DataContext is not ChatBubble bubble)
        {
            return base.MeasureOverride(constraint);
        }

        _moment ??= new TextBlock();

        if (_started != bubble.Started)
        {
            _started = bubble.Started;
            _moment.Text = (string)new ChatMomentConverter().Convert(bubble.Started, typeof(string), null, CultureInfo.CurrentCulture);
        }

        _moment.FontFamily = FontFamily;
        _moment.FontStyle = FontStyle;
        _moment.FontWeight = FontWeight;
        _moment.FontStretch = FontStretch;
        _moment.FlowDirection = FlowDirection;
        _moment.Language = Language;
        _moment.FontSize = TryFindResource("AppFontSizeSmall") is double size ? size : FontSize;
        _moment.Measure(constraint);

        double buttons = (bubble.CanCopy ? 20 : 0) + (bubble.CanDelete ? 20 : 0);

        return new Size(_moment.DesiredSize.Width + 8 + buttons, Math.Max(_moment.DesiredSize.Height, buttons > 0 ? 16 : 0));
    }
}
