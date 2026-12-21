using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Framework.Platform.Network;

public sealed record NetworkProbeResult(bool Succeeded, int Status, long Milliseconds, string Failure)
{
    public string Describe()
    {
        return Succeeded
            ? NetworkText.ProbeSucceeded(Status, Milliseconds)
            : NetworkText.ProbeFailed(Failure);
    }
}

public interface INetworkProbe
{
    Task<NetworkProbeResult> RunAsync(NetworkOptions options, string password, CancellationToken token);
}

public sealed class NetworkProbe : INetworkProbe
{
    private readonly NetworkClient _client;

    private readonly ILogger<NetworkProbe> _logger;

    public NetworkProbe(NetworkClient client, ILogger<NetworkProbe> logger)
    {
        _client = client;
        _logger = logger;
    }

    public async Task<NetworkProbeResult> RunAsync(NetworkOptions options, string password, CancellationToken token)
    {
        string url = options.TestUrl.Trim();

        if (!NetworkOptions.IsProbeUrl(url))
        {
            return new NetworkProbeResult(false, 0, 0, NetworkText.ValidationTestUrl);
        }

        long started = Stopwatch.GetTimestamp();

        try
        {
            using HttpClient client = _client.CreateFor(options, password);
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            using HttpResponseMessage response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                token);

            long elapsed = Elapsed(started);

            _logger.LogInformation(
                "测试连接 {Url}，状态 {Status}，耗时 {Elapsed} 毫秒",
                url,
                (int)response.StatusCode,
                elapsed);

            return new NetworkProbeResult(true, (int)response.StatusCode, elapsed, string.Empty);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("测试连接超时 {Url}", url);

            return new NetworkProbeResult(false, 0, Elapsed(started), NetworkText.ProbeTimedOut);
        }
        catch (Exception failure) when (failure is HttpRequestException or InvalidOperationException)
        {
            _logger.LogWarning(failure, "测试连接失败 {Url}", url);

            return new NetworkProbeResult(false, 0, Elapsed(started), Reason(failure));
        }
    }

    private static string Reason(Exception failure)
    {
        return failure.InnerException?.Message ?? failure.Message;
    }

    private static long Elapsed(long started)
    {
        return (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
}
