using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Text;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSwitchTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheFirstActivationNeedsNoConfirmationAndTheCurrentWorkIsANoOp()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        Assert.Equal(WorkSwitchOutcome.Switched, workSwitch.Request(work.Id, work.Title));
        Assert.Equal(WorkSwitchOutcome.Current, workSwitch.Request(work.Id, work.Title));
        Assert.Empty(fixture.Confirm.Asked);
        Assert.Equal(work.Id, fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public async Task SwitchingAwayAsksOnceAndDecliningKeepsTheActiveWork()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        workSwitch.Request(first.Id, first.Title);
        fixture.Confirm.Answer = false;

        Assert.Equal(WorkSwitchOutcome.Declined, workSwitch.Request(second.Id, second.Title));
        Assert.Equal(first.Id, fixture.Scope.ActiveWorkId);

        fixture.Confirm.Answer = true;

        Assert.Equal(WorkSwitchOutcome.Switched, workSwitch.Request(second.Id, second.Title));
        Assert.Equal(second.Id, fixture.Scope.ActiveWorkId);
        Assert.Equal(2, fixture.Confirm.Asked.Count);
        Assert.All(fixture.Confirm.Asked, asked => Assert.Equal(FormText.Cancel, asked.CancelLabel));
    }

    [Fact]
    public async Task AHeldWorkCannotBeLeftUntilTheLastHoldIsReleased()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        workSwitch.Request(first.Id, first.Title);

        IDisposable outer = fixture.Scope.Hold(first.Id);
        IDisposable inner = fixture.Scope.Hold(first.Id);

        Assert.Equal(WorkSwitchOutcome.Blocked, workSwitch.Request(second.Id, second.Title));
        Assert.Equal(WorkSwitchOutcome.Blocked, workSwitch.Adopt(second.Id, second.Title));
        Assert.False(workSwitch.Releasable(first.Id, first.Title));

        inner.Dispose();
        inner.Dispose();

        Assert.True(fixture.Scope.Holds(first.Id));

        outer.Dispose();

        Assert.False(fixture.Scope.Holds(first.Id));
        Assert.True(workSwitch.Releasable(first.Id, first.Title));
        Assert.All(fixture.Confirm.Asked, asked =>
        {
            Assert.Equal(WorksText.StatusWorkBusyTitle, asked.Title);
            Assert.False(asked.ShowsCancelButton);
        });

        Assert.Equal(WorkSwitchOutcome.Switched, workSwitch.Request(second.Id, second.Title));
    }

    [Fact]
    public async Task AdoptingANewWorkSkipsTheQuestionButStillHonoursABusyWork()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        workSwitch.Request(first.Id, first.Title);

        Assert.Equal(WorkSwitchOutcome.Switched, workSwitch.Adopt(second.Id, second.Title));
        Assert.Empty(fixture.Confirm.Asked);
        Assert.Equal(second.Id, fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public void AFolderWithoutItsInformationFileIsNeverActivated()
    {
        using WorksFixture fixture = new();
        Directory.CreateDirectory(fixture.Layout.ConversationDirectory("Work-0003"));
        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        Assert.Equal(WorkSwitchOutcome.Blocked, workSwitch.Request("Work-0003", "残留"));
        Assert.Equal(WorkSwitchOutcome.Blocked, workSwitch.Adopt("Work-0003", "残留"));
        Assert.Null(fixture.Scope.ActiveWorkId);
        Assert.All(fixture.Confirm.Asked, asked => Assert.Equal(WorksText.StatusWorkOrphanedTitle, asked.Title));
    }

    [Fact]
    public async Task AWorkBeingDeletedCannotBeActivatedAgainUntilItIsReinstated()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        fixture.Scope.Retire(work.Id);

        Assert.Equal(WorkSwitchOutcome.Blocked, workSwitch.Request(work.Id, work.Title));
        Assert.Null(fixture.Scope.ActiveWorkId);

        fixture.Scope.Reinstate(work.Id);

        Assert.Equal(WorkSwitchOutcome.Switched, workSwitch.Request(work.Id, work.Title));
    }

    [Fact]
    public async Task RetiringTheActiveWorkClearsItAndTellsEveryListenerOnce()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        fixture.Scope.Activate(work.Id, work.Title);
        int told = 0;

        using IDisposable ticket = fixture.Scope.OnRetired(retired =>
        {
            Assert.Equal(work.Id, retired);
            told++;
        });

        fixture.Scope.Retire(work.Id);

        Assert.Null(fixture.Scope.ActiveWorkId);
        Assert.True(fixture.Scope.IsRetiring(work.Id));
        Assert.Equal(1, told);
    }
}
