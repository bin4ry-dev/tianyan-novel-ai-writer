using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Framework.Platform.Logging;

public sealed class LogMaintenance : IDisposable
{
    private static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(2);

    private readonly ILogFiles _files;

    private readonly LogOptionsStore _options;

    private readonly ILogger<LogMaintenance> _logger;

    private readonly CancellationTokenSource _cancellation = new();

    private Task? _running;

    public LogMaintenance(ILogFiles files, LogOptionsStore options, ILogger<LogMaintenance> logger)
    {
        _files = files;
        _options = options;
        _logger = logger;
    }

    public Task Start()
    {
        return _running ??= Task.Run(() => Sweep(_cancellation.Token));
    }

    private void Sweep(CancellationToken token)
    {
        LogOptions options = _options.Current;

        try
        {
            int deleted = _files.Sweep(options.RetainedDays, options.TotalSizeLimitMegabytes, token);

            if (deleted > 0)
            {
                _logger.LogDebug("启动时清理过期日志文件 {Count} 个", deleted);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("启动清理日志文件在退出前被取消");
        }
        catch (Exception failure)
        {
            _logger.LogError(failure, "启动清理日志文件失败");
        }
    }

    public void Dispose()
    {
        _cancellation.Cancel();

        _running?.Wait(ShutdownWait);

        _cancellation.Dispose();
    }
}
