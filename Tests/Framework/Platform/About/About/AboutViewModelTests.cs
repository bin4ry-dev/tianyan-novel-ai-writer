using System;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.About;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Platform.About;

public class AboutViewModelTests : IDisposable
{
    private readonly string _root;

    private readonly AboutInfo _info;

    public AboutViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _info = new AboutInfo(new StoragePathHelper(_root, true));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void TheConstructorGathersNothingSoFirstNavigationStaysCheap()
    {
        AboutViewModel viewModel = Create(out _, out _);

        Assert.Empty(viewModel.Entries);
        Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.RefreshCommand);
    }

    [Fact]
    public async Task RefreshFillsTheEntriesAndDoesNotRepeatItself()
    {
        AboutViewModel viewModel = Create(out _, out _);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        int count = viewModel.Entries.Count;

        Assert.True(count > 0);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(count, viewModel.Entries.Count);
    }

    [Fact]
    public void PackagesAreAvailableWithoutRefreshingBecauseTheyAreStaticData()
    {
        Assert.NotEmpty(Create(out _, out _).Packages);
    }

    [Fact]
    public async Task CopyingDiagnosticsHandsTheWholeTextToTheClipboardAndSaysSo()
    {
        AboutViewModel viewModel = Create(out RecordingClipboard clipboard, out _);

        await viewModel.CopyDiagnosticsCommand.ExecuteAsync(null);

        Assert.Equal(AboutInfo.Format(viewModel.Entries), Assert.Single(clipboard.Texts));
        Assert.Equal(AboutText.StatusCopied, viewModel.Status);
    }

    [Fact]
    public async Task CopyingBeforeThePageFinishedLoadingStillProducesTheFullText()
    {
        AboutViewModel viewModel = Create(out RecordingClipboard clipboard, out _);

        Assert.Empty(viewModel.Entries);

        await viewModel.CopyDiagnosticsCommand.ExecuteAsync(null);

        Assert.NotEmpty(viewModel.Entries);
        Assert.Contains(AboutText.LabelDataRoot, Assert.Single(clipboard.Texts));
    }

    [Fact]
    public async Task AFailedCopyTellsTheUserInsteadOfFailingSilently()
    {
        AboutViewModel viewModel = Create(new RecordingClipboard { Fails = true }, new RecordingStorageShell());

        await viewModel.CopyDiagnosticsCommand.ExecuteAsync(null);

        Assert.Equal(AboutText.StatusCopyFailed, viewModel.Status);
    }

    [Fact]
    public async Task OpeningTheDataDirectoryTargetsTheStorageRoot()
    {
        AboutViewModel viewModel = Create(out _, out RecordingStorageShell shell);

        await viewModel.OpenDataDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_info.DataRoot, Assert.Single(shell.Opened));
        Assert.Empty(viewModel.Status);
    }

    [Fact]
    public async Task OpeningTheLogDirectoryTargetsTheLogRoot()
    {
        AboutViewModel viewModel = Create(out _, out RecordingStorageShell shell);

        await viewModel.OpenLogDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_info.LogRoot, Assert.Single(shell.Opened));
    }

    [Fact]
    public async Task ADirectoryThatCannotBeOpenedIsReportedInsteadOfThrowing()
    {
        AboutViewModel viewModel = Create(new RecordingClipboard(), new RecordingStorageShell { Fails = true });

        await viewModel.OpenLogDirectoryCommand.ExecuteAsync(null);

        Assert.Contains("打不开日志目录", viewModel.Status);
    }

    private AboutViewModel Create(out RecordingClipboard clipboard, out RecordingStorageShell shell)
    {
        clipboard = new RecordingClipboard();
        shell = new RecordingStorageShell();

        return Create(clipboard, shell);
    }

    private AboutViewModel Create(RecordingClipboard clipboard, RecordingStorageShell shell)
    {
        return new AboutViewModel(_info, clipboard, shell, NullLogger<AboutViewModel>.Instance);
    }
}
