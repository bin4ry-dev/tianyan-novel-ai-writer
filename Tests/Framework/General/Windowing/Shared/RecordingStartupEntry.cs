using global::TY.Framework.General.Windowing;

namespace TY.Tests.Framework.General.Windowing;

public sealed class RecordingStartupEntry : IStartupEntry
{
    public List<bool> Requested { get; } = new();

    public int Reads { get; private set; }

    public bool CanChange { get; set; } = true;

    public bool IsEnabled { get; set; }

    public bool IsCurrent { get; set; } = true;

    public bool Fails { get; set; }

    public StartupEntryState Read()
    {
        Reads++;

        return new StartupEntryState(CanChange, IsEnabled, IsCurrent);
    }

    public bool TrySet(bool enabled)
    {
        Requested.Add(enabled);

        if (Fails)
        {
            return false;
        }

        IsEnabled = enabled;
        IsCurrent = true;

        return true;
    }
}
