using System;
using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Framework.Common.Helpers.Http;

public static class SafeHttp
{
    public const int MaxRedirects = 5;

    public static async Task<HttpResponseMessage?> GetAsync(
        HttpClient client,
        Uri start,
        Action<HttpRequestMessage> headers,
        CancellationToken token)
    {
        Uri target = start;

        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!Allowed(target) || HostGuard.IsForbiddenLiteral(target.DnsSafeHost))
            {
                return null;
            }

            using HttpRequestMessage request = new(HttpMethod.Get, target);

            headers(request);

            HttpResponseMessage response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                token);

            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            Uri? next = Next(target, response);

            response.Dispose();

            if (next is null)
            {
                return null;
            }

            target = next;
        }

        return null;
    }

    public static async Task<byte[]> ReadAsync(HttpContent content, int maximumBytes, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);

        if (content.Headers.ContentLength > maximumBytes)
        {
            return [];
        }

        await using System.IO.Stream stream = await content.ReadAsStreamAsync(token);
        int capacity = content.Headers.ContentLength is > 0
            ? (int)content.Headers.ContentLength.Value
            : Math.Min(81920, maximumBytes);
        bool pooled = capacity < maximumBytes;
        byte[] buffer = pooled ? ArrayPool<byte>.Shared.Rent(capacity) : new byte[maximumBytes];
        int filled = 0;

        try
        {
            while (filled < maximumBytes)
            {
                if (filled == buffer.Length)
                {
                    int next = Math.Min(maximumBytes, buffer.Length * 2);
                    byte[] larger = next == maximumBytes ? new byte[next] : ArrayPool<byte>.Shared.Rent(next);
                    buffer.AsSpan(0, filled).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
                    buffer = larger;
                    pooled = next < maximumBytes;
                }

                int read = await stream.ReadAsync(buffer.AsMemory(filled, Math.Min(buffer.Length - filled, maximumBytes - filled)), token);

                if (read == 0)
                {
                    break;
                }

                filled += read;
            }

            return !pooled && filled == buffer.Length ? buffer : buffer.AsSpan(0, filled).ToArray();
        }
        finally
        {
            if (pooled)
            {
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            }
        }
    }

    private static bool Allowed(Uri url)
    {
        return (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            && string.IsNullOrEmpty(url.UserInfo);
    }

    private static bool IsRedirect(HttpStatusCode status)
    {
        return (int)status is 301 or 302 or 303 or 307 or 308;
    }

    private static Uri? Next(Uri current, HttpResponseMessage response)
    {
        if (response.Headers.Location is not { } location)
        {
            return null;
        }

        return location.IsAbsoluteUri ? location : new Uri(current, location);
    }
}
