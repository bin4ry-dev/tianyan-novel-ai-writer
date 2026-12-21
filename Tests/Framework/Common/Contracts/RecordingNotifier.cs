using System;
using System.Collections.Generic;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Framework.Common.Contracts;

public sealed record NotificationEntry(NotificationLevel Level, string Title, string Message, Action? OnClick);

public sealed class RecordingNotifier : INotifier
{
    public List<NotificationEntry> Shown { get; } = new();

    public void Show(NotificationLevel level, string title, string message, Action? onClick = null)
    {
        Shown.Add(new NotificationEntry(level, title, message, onClick));
    }
}
