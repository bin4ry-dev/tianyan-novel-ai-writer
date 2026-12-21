using global::TY.Framework.UI.Shell;

namespace TY.Tests.Framework.UI.Shell;

public sealed class RecordingCloseGuard : ICloseGuard
{
    public int Asked { get; private set; }

    public bool Allows { get; set; } = true;

    public bool AllowsClose()
    {
        Asked++;

        return Allows;
    }
}
