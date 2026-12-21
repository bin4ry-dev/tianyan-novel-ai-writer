using System;
using System.Diagnostics;
using System.Windows;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Framework.UI.Shell;

public sealed class ShellRestart : IAppRestart
{
    private readonly ILogger<ShellRestart> _logger;

    private readonly IAppShutdown _shutdown;

    public ShellRestart(ILogger<ShellRestart> logger, IAppShutdown shutdown)
    {
        _logger = logger;
        _shutdown = shutdown;
    }

    public bool CanRestart => Application.Current is not null && !string.IsNullOrEmpty(Environment.ProcessPath);

    public void Request()
    {
        Application? application = Application.Current;

        if (application is null || !CanRestart)
        {
            _logger.LogWarning("重启请求被忽略，没有可用的应用实例或可执行文件路径");

            return;
        }

        _shutdown.Request(() =>
        {
            application.Exit += OnExit;
            _logger.LogInformation("退出准备完成，退出后重新拉起进程");
        });
    }

    private void OnExit(object sender, ExitEventArgs e)
    {
        if (Application.Current is Application application)
        {
            application.Exit -= OnExit;
        }

        Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose();
    }
}
