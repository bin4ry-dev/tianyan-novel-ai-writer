using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Notification.Core;
using Notification.Wpf.Constants;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Controls;

namespace TY.Framework.General.Notifications;

public static class NotificationLevels
{
    internal sealed record Appearance(
        NotificationLevel Level,
        string Name,
        string AccentKey,
        NotificationType Type,
        Action<Brush> PaintIcon);

    internal static IReadOnlyList<Appearance> Table { get; } =
    [
        new Appearance(
            NotificationLevel.Information,
            NotificationsText.LevelInformation,
            "ShellAccentBrush",
            NotificationType.Information,
            brush => NotificationConstants.InformationIconColor = brush),
        new Appearance(
            NotificationLevel.Success,
            NotificationsText.LevelSuccess,
            "IconOkBrush",
            NotificationType.Success,
            brush => NotificationConstants.SuccessIconColor = brush),
        new Appearance(
            NotificationLevel.Warning,
            NotificationsText.LevelWarning,
            "IconWarnBrush",
            NotificationType.Warning,
            brush => NotificationConstants.WarningIconColor = brush),
        new Appearance(
            NotificationLevel.Error,
            NotificationsText.LevelError,
            "ShellDangerBrush",
            NotificationType.Error,
            brush => NotificationConstants.ErrorIconColor = brush)
    ];

    public static IReadOnlyList<Choice<NotificationLevel>> Choices { get; } =
        [.. Table.Select(appearance => new Choice<NotificationLevel>(appearance.Name, appearance.Level))];

    public static IReadOnlyList<string> AccentKeys { get; } =
        [.. Table.Select(appearance => appearance.AccentKey)];

    public static string Describe(NotificationLevel level)
    {
        return Find(level).Name;
    }

    internal static Appearance Find(NotificationLevel level)
    {
        return level switch
        {
            NotificationLevel.Success => Table[1],
            NotificationLevel.Warning => Table[2],
            NotificationLevel.Error => Table[3],
            _ => Table[0]
        };
    }
}

public sealed class NotificationService : INotifier
{
    public const string SurfaceKey = "ShellPopupBrush";

    public const string ForegroundKey = "ShellForegroundBrush";

    public const double SurfaceCornerRadius = 8;

    private readonly INotificationService _notifications;

    private readonly INotificationConfiguration _configuration;

    private readonly ITray _tray;

    private readonly NotificationHistory _history;

    private readonly TimeProvider _clock;

    private NotificationOptions _options = new();

    private (NotificationLevel Level, string Title, string Message, DateTimeOffset Moment)? _last;

    private readonly NotificationOptionsStore _store;

    private readonly Dispatcher? _home;

    public NotificationService(
        INotificationService notifications,
        INotificationConfiguration configuration,
        NotificationOptionsStore store,
        NotificationHistory history,
        ITray tray,
        TimeProvider clock)
    {
        _notifications = notifications;
        _configuration = configuration;
        _store = store;
        _history = history;
        _tray = tray;
        _clock = clock;
        _home = Dispatcher.FromThread(Thread.CurrentThread);

        NotificationConstants.Bind(configuration);
    }

    public void ApplyStored()
    {
        Apply(_store.Current);
    }

    public async Task ResetAsync()
    {
        NotificationOptions defaults = new();

        await _store.SaveAsync(defaults);

        Apply(defaults);
    }

    public void Apply(NotificationOptions options)
    {
        _options = options;

        _configuration.MessagePosition = Locate(options.Placement);
        _configuration.DefaultExpirationTime = TimeSpan.FromSeconds(options.DurationSeconds);
        _configuration.MaxOverlayWindowCount = (uint)options.VisibleCount;

        NotificationConstants.KeepNotificationVisibleOnMouseOver = options.KeepVisibleOnHover;
        NotificationConstants.NotificationCornerRadius = new CornerRadius(SurfaceCornerRadius);
    }

    public void Show(NotificationLevel level, string title, string message, Action? onClick = null)
    {
        Dispatcher? owner = Application.Current?.Dispatcher ?? _home;

        if (owner is not null && !owner.CheckAccess())
        {
            owner.BeginInvoke(() => Present(level, title, message, onClick));

            return;
        }

        Present(level, title, message, onClick);
    }

    private void Present(NotificationLevel level, string title, string message, Action? onClick)
    {
        if (!_options.Enabled)
        {
            return;
        }

        _history.Add(level, title, message);

        DateTimeOffset moment = _clock.GetLocalNow();

        if (!_options.Allows(level, TimeOnly.FromTimeSpan(moment.TimeOfDay)))
        {
            return;
        }

        if (Repeats(level, title, message, moment))
        {
            return;
        }

        _last = (level, title, message, moment);

        if (!_tray.IsWindowInForeground && _tray.ShowBubble(level, title, message, _options.Sound))
        {
            return;
        }

        if (_options.Sound)
        {
            Chime(level);
        }

        ResourceDictionary? resources = Application.Current?.Resources;

        Paint(resources);

        NotificationLevels.Appearance appearance = NotificationLevels.Find(level);

        _notifications.Show(new NotificationRequest
        {
            Title = title,
            Message = message,
            Type = appearance.Type,
            BackgroundColor = Tint(resources, SurfaceKey),
            ForegroundColor = Tint(resources, ForegroundKey),
            IconColor = Tint(resources, appearance.AccentKey),
            GroupKey = title,
            OnClick = onClick,
            CloseOnClick = true,
            ShowCloseButton = true
        });
    }

    private bool Repeats(NotificationLevel level, string title, string message, DateTimeOffset moment)
    {
        if (_last is not { } previous)
        {
            return false;
        }

        return previous.Level == level
            && previous.Title == title
            && previous.Message == message
            && moment - previous.Moment < TimeSpan.FromSeconds(_options.DurationSeconds);
    }

    private static void Chime(NotificationLevel level)
    {
        SystemSound sound = level switch
        {
            NotificationLevel.Warning => SystemSounds.Exclamation,
            NotificationLevel.Error => SystemSounds.Hand,
            _ => SystemSounds.Asterisk
        };

        sound.Play();
    }

    public void Clear()
    {
        _notifications.DismissAll();
    }

    public static void Paint(ResourceDictionary? resources)
    {
        if (resources is null)
        {
            return;
        }

        if (resources[SurfaceKey] is Brush surface)
        {
            NotificationConstants.DefaultBackgroundColor = surface;
            NotificationConstants.InformationBackgroundColor = surface;
            NotificationConstants.SuccessBackgroundColor = surface;
            NotificationConstants.WarningBackgroundColor = surface;
            NotificationConstants.ErrorBackgroundColor = surface;
        }

        if (resources[ForegroundKey] is Brush foreground)
        {
            NotificationConstants.DefaultForegroundColor = foreground;
        }

        foreach (NotificationLevels.Appearance appearance in NotificationLevels.Table)
        {
            if (resources[appearance.AccentKey] is Brush accent)
            {
                appearance.PaintIcon(accent);
            }
        }
    }

    public static NotificationColor? Tint(ResourceDictionary? resources, string key)
    {
        if (resources?[key] is not SolidColorBrush brush)
        {
            return null;
        }

        Color color = brush.Color;

        return NotificationColor.FromArgb(color.A, color.R, color.G, color.B);
    }

    private static NotificationPosition Locate(NotificationPlacement placement)
    {
        return placement switch
        {
            NotificationPlacement.BottomLeft => NotificationPosition.BottomLeft,
            NotificationPlacement.BottomCenter => NotificationPosition.BottomCenter,
            NotificationPlacement.TopRight => NotificationPosition.TopRight,
            NotificationPlacement.TopLeft => NotificationPosition.TopLeft,
            NotificationPlacement.TopCenter => NotificationPosition.TopCenter,
            _ => NotificationPosition.BottomRight
        };
    }
}
