namespace TY.Framework.Common.Contracts;

public interface ITray
{
    bool IsWindowInForeground { get; }

    bool ShowBubble(NotificationLevel level, string title, string message, bool sound);
}
