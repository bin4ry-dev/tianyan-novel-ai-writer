using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentApprovalTests
{
    [Fact]
    public void WithoutAStoreAPermanentApprovalStillHoldsForTheWholeConversation()
    {
        AgentApproval approval = new();

        approval.Remember();

        Assert.True(approval.Allows(isDomain: true));
        Assert.True(approval.Allows(isDomain: false));
    }

    [Fact]
    public void WithAStoreThePermanentApprovalLivesOnlyInTheStoreSoClearingItTakesEffect()
    {
        RecordingApprovalStore store = new();
        AgentApproval approval = new(store);

        approval.Remember();

        Assert.True(store.Permanent);
        Assert.Equal(1, store.Remembered);
        Assert.False(approval.Allows(isDomain: true));

        store.Forget();

        Assert.False(store.Permanent);
        Assert.False(approval.Allows(isDomain: true));
    }

    [Fact]
    public void ClearingThePermanentApprovalLeavesTheConversationsOwnChoicesAlone()
    {
        RecordingApprovalStore store = new();
        AgentApproval approval = new(store) { Global = true };

        approval.Remember();
        store.Forget();

        Assert.True(approval.Allows(isDomain: true));
        Assert.True(approval.Allows(isDomain: false));
    }
}
