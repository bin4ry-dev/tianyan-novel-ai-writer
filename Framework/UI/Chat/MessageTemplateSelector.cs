using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace TY.Framework.UI.Chat;

public sealed class MessageTemplateSelector : DataTemplateSelector
{
    public const string UserKey = "ChatUserTemplate";

    public const string AssistantKey = "ChatAssistantTemplate";

    public const string FoldedKey = "ChatFoldedTemplate";

    public const string DomainKey = "ChatDomainTemplate";

    public const string ApprovalKey = "ChatApprovalTemplate";

    public const string ProgressKey = "ChatProgressTemplate";

    public const string IssueKey = "ChatIssueTemplate";

    public const string SkeletonKey = "ChatSkeletonTemplate";

    public const string ThinkingKey = "ChatThinkingTemplate";

    public const string DictionaryPath = "Framework/UI/Chat/Messages/MessageTemplates.xaml";

    public static ResourceDictionary Templates()
    {
        string assembly = typeof(MessageTemplateSelector).Assembly.GetName().Name ?? string.Empty;

        return new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/{DictionaryPath}")
        };
    }

    public static string KeyFor(ChatBubbleKind kind)
    {
        return kind switch
        {
            ChatBubbleKind.User => UserKey,
            ChatBubbleKind.Assistant => AssistantKey,
            ChatBubbleKind.Reasoning => ThinkingKey,
            ChatBubbleKind.Domain => DomainKey,
            ChatBubbleKind.Approval => ApprovalKey,
            ChatBubbleKind.Progress => ProgressKey,
            ChatBubbleKind.Issue => IssueKey,
            ChatBubbleKind.Skeleton => SkeletonKey,
            _ => FoldedKey
        };
    }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not ChatBubble bubble || container is not FrameworkElement element)
        {
            return null;
        }

        return element.TryFindResource(KeyFor(bubble.Kind)) as DataTemplate;
    }
}

public sealed class TextFilledConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class ChatInsetConverter : IValueConverter
{
    public double Wide { get; set; } = 40;

    public double Narrow { get; set; } = 8;

    public double Threshold { get; set; } = 480;

    public bool Left { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double width = value is double measured ? measured : 0;
        double inset = width > 0 && width < Threshold ? Narrow : Wide;

        return Left ? new Thickness(inset, 4, 0, 4) : new Thickness(0, 4, inset, 11);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}

public sealed class ChatStatusInsetConverter : IValueConverter
{
    public Thickness Idle { get; set; } = new(10, 10, 10, 18);

    public Thickness Raised { get; set; } = new(10, 10, 10, 46);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.IsNullOrEmpty(value as string) ? Idle : Raised;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}

public sealed class ChatExpandNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true ? ChatText.AccessExpanded : ChatText.AccessCollapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}

public sealed class ChatMomentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTimeOffset moment || moment == default)
        {
            return string.Empty;
        }

        return moment.ToLocalTime().ToString("MMM d, yyyy, h:mm tt", CultureInfo.InvariantCulture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class UsageArcConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        double used = Number(values, 0);
        double budget = Number(values, 1);
        double total = parameter is string text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : 0;

        double fraction = budget > 0 ? Math.Clamp(used / budget, 0, 1) : 0;

        return new DoubleCollection { fraction * total, total };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    private static double Number(object[] values, int index)
    {
        return index < values.Length && values[index] is IConvertible convertible
            ? convertible.ToDouble(CultureInfo.InvariantCulture)
            : 0;
    }
}
