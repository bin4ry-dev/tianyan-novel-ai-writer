using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.Common.Helpers.Tokens;

namespace TY.Framework.UI.Chat;

public sealed partial class UsageMeter : ObservableObject
{
    public const int IdleMilliseconds = 300;

    public const int WarnPercent = 80;

    private readonly ITokenCounter _counter;

    private readonly TimeProvider _clock;

    private DateTimeOffset _estimated;

    private long _measured;

    private int _drafted;

    public UsageMeter(ITokenCounter counter, TimeProvider clock)
    {
        _counter = counter;
        _clock = clock;
        _estimated = clock.GetUtcNow();
    }

    public int Estimates { get; private set; }

    public bool IsWarning => Budget > 0 && Used * 100 >= (long)Budget * WarnPercent;

    public string Display => Budget > 0 ? Short(Used) + " / " + Short(Budget) : Short(Used);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    [NotifyPropertyChangedFor(nameof(IsWarning))]
    private long _used;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    [NotifyPropertyChangedFor(nameof(IsWarning))]
    private int _budget;

    [ObservableProperty]
    private bool _isCompacted;

    public void Draft(string text)
    {
        DateTimeOffset now = _clock.GetUtcNow();

        if (Estimates > 0 && (now - _estimated).TotalMilliseconds < IdleMilliseconds)
        {
            return;
        }

        _estimated = now;
        _drafted = _counter.Estimate(text);

        Estimates++;

        Publish();
    }

    public void Measure(long used, int budget)
    {
        if (budget > 0)
        {
            Budget = budget;
        }

        if (Budget > 0 && _measured >= Budget && used < _measured)
        {
            IsCompacted = true;
        }

        _measured = used;
        _drafted = 0;

        Publish();
    }

    public void Reset()
    {
        _measured = 0;
        _drafted = 0;
        Estimates = 0;
        IsCompacted = false;
        Budget = 0;
        Used = 0;
    }

    public static string Short(long value)
    {
        return value >= 1000
            ? (value / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "K"
            : value.ToString(CultureInfo.InvariantCulture);
    }

    private void Publish()
    {
        Used = _measured + _drafted;
    }
}
