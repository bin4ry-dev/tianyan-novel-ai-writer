using System;

namespace TY.Framework.UI.Shell;

public sealed class StatusSlot
{
    private readonly Func<object>? _contentFactory;

    private object? _content;

    public StatusSlot(int order, Func<object> contentFactory)
    {
        Order = order;
        _contentFactory = contentFactory;
    }

    private StatusSlot()
    {
    }

    public static StatusSlot Empty { get; } = new();

    public int Order { get; }

    public bool IsFilled => _contentFactory is not null;

    public object? Content => _content ??= _contentFactory?.Invoke();
}
