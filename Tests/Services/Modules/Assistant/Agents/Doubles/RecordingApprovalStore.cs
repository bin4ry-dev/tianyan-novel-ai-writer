using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class RecordingApprovalStore : IAgentApprovalStore
{
    public bool Permanent { get; private set; }

    public int Remembered { get; private set; }

    public void Remember()
    {
        Permanent = true;
        Remembered++;
    }

    public void Forget()
    {
        Permanent = false;
    }
}
