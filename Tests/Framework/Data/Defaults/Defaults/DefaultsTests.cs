using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Data.Defaults;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Framework.Data.Defaults;

public class DefaultsScopeTests
{
    [Fact]
    public async Task AScopeKeepsItsKeyAndNameAndCallsTheDelegateOnce()
    {
        int calls = 0;

        DefaultsScope scope = new("Platform\\Logging", "日志", () =>
        {
            calls++;

            return Task.CompletedTask;
        });

        Assert.Equal("Platform\\Logging", scope.Key);
        Assert.Equal("日志", scope.DisplayName);
        Assert.Equal(0, calls);

        await scope.ResetAsync();

        Assert.Equal(1, calls);
    }
}

public class DefaultsServiceTests
{
    [Fact]
    public async Task OnlyTheSelectedScopesAreReset()
    {
        List<string> reset = [];

        DefaultsService service = Create(reset, "一", "二", "三");

        DefaultsResult result = await service.ResetAsync(Keys("一", "三"), CancellationToken.None);

        Assert.Equal(["一", "三"], reset);
        Assert.Equal(2, result.Reset);
        Assert.Equal(0, result.Failed);
    }

    [Fact]
    public async Task SelectingNothingResetsNothing()
    {
        List<string> reset = [];

        DefaultsResult result = await Create(reset, "一", "二").ResetAsync(Keys(), CancellationToken.None);

        Assert.Empty(reset);
        Assert.Equal(0, result.Reset);
    }

    [Fact]
    public async Task AnUnknownKeyIsIgnoredInsteadOfFailing()
    {
        List<string> reset = [];

        DefaultsResult result = await Create(reset, "一").ResetAsync(Keys("根本不存在的范围"), CancellationToken.None);

        Assert.Empty(reset);
        Assert.Equal(0, result.Reset);
        Assert.Equal(0, result.Failed);
    }

    [Fact]
    public async Task AFailingScopeIsCountedAndTheRestStillRun()
    {
        List<string> reset = [];

        DefaultsService service = new(
            [
                Scope("一", reset),
                new DefaultsScope("二", "二", () => throw new IOException("测试用写盘失败")),
                Scope("三", reset)
            ],
            NullLogger<DefaultsService>.Instance);

        DefaultsResult result = await service.ResetAsync(Keys("一", "二", "三"), CancellationToken.None);

        Assert.Equal(["一", "三"], reset);
        Assert.Equal(2, result.Reset);
        Assert.Equal(1, result.Failed);
        Assert.Equal(DefaultsText.StatusResetWithFailures(2, 1), result.Describe());
    }

    [Fact]
    public async Task CancellationStopsBeforeTheNextScope()
    {
        List<string> reset = [];
        using CancellationTokenSource cancellation = new();

        DefaultsService service = new(
            [
                new DefaultsScope("一", "一", () =>
                {
                    reset.Add("一");
                    cancellation.Cancel();

                    return Task.CompletedTask;
                }),
                Scope("二", reset)
            ],
            NullLogger<DefaultsService>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ResetAsync(Keys("一", "二"), cancellation.Token));

        Assert.Equal(["一"], reset);
    }

    [Fact]
    public void ASuccessfulRunAndAPartialRunReadDifferently()
    {
        Assert.Equal(DefaultsText.StatusReset(3), new DefaultsResult(3, 0).Describe());
        Assert.NotEqual(new DefaultsResult(3, 0).Describe(), new DefaultsResult(3, 1).Describe());
    }

    private static DefaultsService Create(List<string> reset, params string[] keys)
    {
        return new DefaultsService([.. keys.Select(key => Scope(key, reset))], NullLogger<DefaultsService>.Instance);
    }

    private static DefaultsScope Scope(string key, List<string> reset)
    {
        return new DefaultsScope(key, key, () =>
        {
            reset.Add(key);

            return Task.CompletedTask;
        });
    }

    private static IReadOnlySet<string> Keys(params string[] keys)
    {
        return keys.ToHashSet();
    }
}

public class DefaultsViewModelTests
{
    private readonly RecordingConfirm _confirm = new();

    private readonly RecordingNotifier _notifier = new();

    private readonly RecordingRestart _restart = new();

    private readonly RecordingPurge _purge = new();

    private readonly List<string> _reset = [];

    [Fact]
    public void ThePageStartsInResetModeWithNothingSelected()
    {
        DefaultsViewModel viewModel = Create();

        Assert.False(viewModel.IsCleanup);
        Assert.Equal(DefaultsText.SectionReset, viewModel.SectionTitle);
        Assert.Equal(DefaultsText.ButtonToCleanup, viewModel.SwitchAction);
        Assert.Equal(DefaultsText.ButtonReset, viewModel.ActionText);

        Assert.Equal(["外观", "日志"], viewModel.ScopesView.All.Select(choice => choice.Name).ToArray());
        Assert.Equal(2, viewModel.ScopesView.Total);
        Assert.All(viewModel.ScopesView.All, choice => Assert.False(choice.IsSelected));
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void PickingSelectAllTicksEverythingAndSelectNoneClearsIt()
    {
        DefaultsViewModel viewModel = Create();

        viewModel.SelectedBulk = viewModel.BulkChoices[1];

        Assert.Equal(2, viewModel.SelectedCount);
        Assert.True(viewModel.ApplyCommand.CanExecute(null));

        viewModel.SelectedBulk = viewModel.BulkChoices[0];

        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task NothingHappensUntilTheConfirmationIsAccepted()
    {
        _confirm.Answer = false;

        DefaultsViewModel viewModel = Create();

        viewModel.SelectedBulk = viewModel.BulkChoices[1];

        await viewModel.ApplyCommand.ExecuteAsync(null);

        Assert.Single(_confirm.Asked);
        Assert.Empty(_reset);
        Assert.Empty(_notifier.Shown);
        Assert.Equal(DefaultsText.StatusCanceled, viewModel.Status);
    }

    [Fact]
    public async Task AcceptingResetsOnlyWhatIsTickedAndSaysSo()
    {
        DefaultsViewModel viewModel = Create();

        viewModel.ScopesView.All[1].IsSelected = true;

        await viewModel.ApplyCommand.ExecuteAsync(null);

        Assert.Contains("1", Assert.Single(_confirm.Asked).Message);
        Assert.Equal(["Platform\\Logging"], _reset);
        Assert.Equal(DefaultsText.StatusReset(1), viewModel.Status);

        Assert.Equal(NotificationLevel.Success, Assert.Single(_notifier.Shown).Level);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public void SwitchingToCleanupSwapsTheListAndLabels()
    {
        DefaultsViewModel viewModel = Create();

        viewModel.SwitchCommand.Execute(null);

        Assert.True(viewModel.IsCleanup);
        Assert.Equal(DefaultsText.SectionCleanup, viewModel.SectionTitle);
        Assert.Equal(DefaultsText.ButtonToReset, viewModel.SwitchAction);
        Assert.Equal(DefaultsText.ButtonClean, viewModel.ActionText);
        Assert.Equal(4, viewModel.ScopesView.Total);
        Assert.Equal(DefaultsText.AreaLog, viewModel.ScopesView.All[3].Name);
        Assert.Equal(0, viewModel.SelectedCount);
    }

    [Fact]
    public async Task WipingSelectedAreasCallsPurgeAndReportsSuccess()
    {
        _purge.Result = new PurgeResult(4, 0);

        DefaultsViewModel viewModel = Create();

        viewModel.SwitchCommand.Execute(null);
        viewModel.SelectedBulk = viewModel.BulkChoices[1];

        await viewModel.ApplyCommand.ExecuteAsync(null);

        Assert.Contains("4", Assert.Single(_confirm.Asked).Message);
        IReadOnlySet<string> keys = Assert.Single(_purge.Purged);
        Assert.Equal(4, keys.Count);
        Assert.DoesNotContain("Projects", keys);
        Assert.Empty(_reset);
        Assert.Equal(DefaultsText.StatusPurged(4), viewModel.Status);
        Assert.Equal(NotificationLevel.Success, Assert.Single(_notifier.Shown).Level);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public void SelectingAnItemFillsThePreview()
    {
        DefaultsViewModel viewModel = Create();

        Assert.False(viewModel.HasPreview);

        viewModel.Selected = viewModel.ScopesView.All[0];

        Assert.True(viewModel.HasPreview);
        Assert.Equal("Appearance\\Themes", viewModel.PreviewLocation);
        Assert.Equal(DefaultsText.DetailReset, viewModel.PreviewDetail);
    }

    [Fact]
    public void RestartIsOfferedOnlyWhenItIsPossible()
    {
        DefaultsViewModel viewModel = Create();

        Assert.True(viewModel.CanRestart);

        viewModel.RestartNowCommand.Execute(null);

        Assert.Equal(1, _restart.Requests);
    }

    [Fact]
    public void AnUnavailableRestartTellsTheUserInsteadOfDoingNothing()
    {
        RecordingRestart broken = new() { CanRestart = false };
        DefaultsViewModel viewModel = Create(broken);

        Assert.False(viewModel.CanRestart);

        viewModel.RestartNowCommand.Execute(null);

        Assert.Equal(0, broken.Requests);
        Assert.Equal(DefaultsText.StatusRestartFailed, viewModel.Status);
    }

    private DefaultsViewModel Create(RecordingRestart? restart = null)
    {
        DefaultsService service = new(
            [
                Scope("Appearance\\Themes", "外观"),
                Scope("Platform\\Logging", "日志")
            ],
            NullLogger<DefaultsService>.Instance);

        return new DefaultsViewModel(service, _purge, _confirm, _notifier, restart ?? _restart);
    }

    private DefaultsScope Scope(string key, string name)
    {
        return new DefaultsScope(key, name, () =>
        {
            _reset.Add(key);

            return Task.CompletedTask;
        });
    }
}
