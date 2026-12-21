using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Framework.Common.Helpers.Launching;

public interface ILinkLauncher
{
    Task<bool> TryOpenAsync(string url);
}

public sealed class LinkLauncher : ILinkLauncher
{
    private readonly ILogger<LinkLauncher> _logger;

    public LinkLauncher(ILogger<LinkLauncher> logger)
    {
        _logger = logger;
    }

    public static bool IsOpenable(string url)
    {
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? address)
            && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);
    }

    public Task<bool> TryOpenAsync(string url)
    {
        if (!IsOpenable(url))
        {
            _logger.LogWarning("拒绝打开不是 http 或 https 的链接 {Url}", url);

            return Task.FromResult(false);
        }

        return Task.Run(() => Open(url.Trim()));
    }

    private bool Open(string url)
    {
        try
        {
            ProcessStartInfo info = new(url)
            {
                UseShellExecute = true
            };

            using Process? process = Process.Start(info);

            return true;
        }
        catch (Exception failure) when (failure is Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning(failure, "打开链接失败 {Url}", url);

            return false;
        }
    }
}
