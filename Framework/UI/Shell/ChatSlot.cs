using System;

namespace TY.Framework.UI.Shell;

public sealed class ChatSlot
{
    private readonly Func<object>? _pageFactory;

    private object? _page;

    public ChatSlot(Func<object> pageFactory)
    {
        _pageFactory = pageFactory;
    }

    private ChatSlot()
    {
    }

    public static ChatSlot Empty { get; } = new();

    public bool IsFilled => _pageFactory is not null;

    public object? Page => _page ??= _pageFactory?.Invoke();
}
