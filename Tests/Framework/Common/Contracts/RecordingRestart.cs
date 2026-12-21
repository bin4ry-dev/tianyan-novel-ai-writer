using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Framework.Common.Contracts;

public sealed class RecordingRestart : IAppRestart
{
    public bool CanRestart { get; init; } = true;

    public int Requests { get; private set; }

    public void Request()
    {
        Requests++;
    }
}
