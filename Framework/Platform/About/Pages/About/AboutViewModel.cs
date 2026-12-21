using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Platform.About;

public partial class AboutViewModel : ObservableObject
{
    private readonly AboutInfo _info;

    private readonly IClipboard _clipboard;

    private readonly IStorageShell _shell;

    private readonly ILogger<AboutViewModel> _logger;

    public AboutViewModel(AboutInfo info, IClipboard clipboard, IStorageShell shell, ILogger<AboutViewModel> logger)
    {
        _info = info;
        _clipboard = clipboard;
        _shell = shell;
        _logger = logger;
    }

    public IReadOnlyList<AboutPackage> Packages => AboutPackages.All;

    [ObservableProperty]
    private IReadOnlyList<AboutEntry> _entries = [];

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Refresh()
    {
        if (Entries.Count > 0)
        {
            return;
        }

        Entries = await Task.Run(_info.Describe);
    }

    [RelayCommand]
    private async Task CopyDiagnostics()
    {
        await Refresh();

        Status = await _clipboard.TrySetTextAsync(AboutInfo.Format(Entries))
            ? AboutText.StatusCopied
            : AboutText.StatusCopyFailed;

        _logger.LogInformation("复制诊断信息，结果 {Status}", Status);
    }

    [RelayCommand]
    private async Task OpenDataDirectory()
    {
        Status = await _shell.TryOpenDirectoryAsync(_info.DataRoot)
            ? string.Empty
            : AboutText.StatusOpenDataDirectoryFailed(_info.DataRoot);
    }

    [RelayCommand]
    private async Task OpenLogDirectory()
    {
        Status = await _shell.TryOpenDirectoryAsync(_info.LogRoot)
            ? string.Empty
            : AboutText.StatusOpenLogDirectoryFailed(_info.LogRoot);
    }
}
