using System.Collections.Generic;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.General.Windowing;

namespace TY.Tests.Framework.General.Windowing;

public sealed class RecordingTray : IWindowTray
{
    public List<(NotificationLevel Level, string Title, string Message)> Bubbles { get; } = new();

    public List<bool> Sounds { get; } = new();

    public bool IsWindowInForeground { get; set; } = true;

    public bool IsVisible { get; set; } = true;

    public bool HidesOnClose { get; set; }

    public bool HidesOnMinimize { get; set; }

    public bool CanShowBubble { get; set; } = true;

    public bool ShowBubble(NotificationLevel level, string title, string message, bool sound)
    {
        if (!CanShowBubble || !IsVisible)
        {
            return false;
        }

        Bubbles.Add((level, title, message));
        Sounds.Add(sound);

        return true;
    }
}
