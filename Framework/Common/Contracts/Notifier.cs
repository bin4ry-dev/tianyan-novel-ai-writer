using System;

namespace TY.Framework.Common.Contracts;

public enum NotificationLevel
{
    Information,
    Success,
    Warning,
    Error
}

public interface INotifier
{
    void Show(NotificationLevel level, string title, string message, Action? onClick = null);
}
