using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Http;
using TY.Framework.Common.Helpers.Secrets;
using TY.Framework.UI.Controls;

namespace TY.Framework.Platform.Network;

public sealed record HttpVersionRow(HttpProtocolVersion Kind, string Name, Version Value);

public static class HttpProtocolVersions
{
    public static IReadOnlyList<HttpVersionRow> Table { get; } =
    [
        new HttpVersionRow(HttpProtocolVersion.Http11, NetworkText.VersionHttp11, HttpVersion.Version11),
        new HttpVersionRow(HttpProtocolVersion.Http20, NetworkText.VersionHttp20, HttpVersion.Version20)
    ];

    public static IReadOnlyList<Choice<HttpProtocolVersion>> Choices { get; } =
        [.. Table.Select(row => new Choice<HttpProtocolVersion>(row.Name, row.Kind))];

    public static HttpVersionRow Find(HttpProtocolVersion kind)
    {
        return Table.FirstOrDefault(row => row.Kind == kind) ?? Table[0];
    }

    public static Version Resolve(HttpProtocolVersion kind)
    {
        return Find(kind).Value;
    }
}

public sealed class NetworkClient : IHttpAccess, IDisposable
{
    private const string UserAgent = "TianYan";

    private readonly NetworkOptionsStore _store;

    private readonly ISecretProtector _protector;

    private readonly ILogger<NetworkClient> _logger;

    private readonly object _gate = new();

    private NetworkPipeline? _current;

    private NetworkPipeline? _direct;

    private NetworkPipeline? _trusted;

    private bool _disposed;

    public NetworkClient(NetworkOptionsStore store, ISecretProtector protector, ILogger<NetworkClient> logger)
    {
        _store = store;
        _protector = protector;
        _logger = logger;
    }

    public HttpClient Create()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return Compose(Ensure(), null);
        }
    }

    public HttpClient CreateStreaming()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return Compose(Ensure(), Timeout.InfiniteTimeSpan);
        }
    }

    public HttpClient CreateNonRedirecting()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return Compose(EnsureDirect(), null);
        }
    }

    public HttpClient CreateTrusted()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return Compose(EnsureTrusted(), null);
        }
    }

    public HttpClient CreateFor(NetworkOptions options, string? password)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            NetworkPipeline pipeline = Build(options.Normalized(), password, true, false);

            try
            {
                return Compose(pipeline, null);
            }
            finally
            {
                pipeline.Retire();
            }
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _current?.Retire();
            _direct?.Retire();
            _trusted?.Retire();
            _current = null;
            _direct = null;
            _trusted = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Invalidate();
        }
    }

    private NetworkPipeline Ensure()
    {
        lock (_gate)
        {
            return _current ??= Build(_store.Current, Password(_store.Current), true, false);
        }
    }

    private NetworkPipeline EnsureDirect()
    {
        lock (_gate)
        {
            return _direct ??= Build(_store.Current, Password(_store.Current), false, true);
        }
    }

    private NetworkPipeline EnsureTrusted()
    {
        lock (_gate)
        {
            return _trusted ??= Build(
                _store.Current with { AllowUntrustedCertificates = false },
                Password(_store.Current),
                true,
                false);
        }
    }

    private static HttpClient Compose(NetworkPipeline pipeline, TimeSpan? timeout)
    {
        HttpClient client = new(pipeline.Lease(), true)
        {
            Timeout = timeout ?? pipeline.Timeout,
            DefaultRequestVersion = pipeline.Version,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);

        return client;
    }

    private NetworkPipeline Build(NetworkOptions options, string? password, bool followRedirects, bool pin)
    {
        SocketsHttpHandler transport = new()
        {
            UseProxy = NetworkProxies.UsesProxy(options.ProxyMode),
            Proxy = NetworkProxies.Resolve(options, password),
            DefaultProxyCredentials = NetworkProxies.SystemCredentials(options, password),
            ConnectTimeout = TimeSpan.FromSeconds(options.ConnectTimeoutSeconds),
            MaxConnectionsPerServer = options.MaxConnectionsPerServer,
            PooledConnectionLifetime = TimeSpan.FromMinutes(options.ConnectionLifetimeMinutes),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = followRedirects,
            UseCookies = false
        };

        if (pin && !NetworkProxies.UsesProxy(options.ProxyMode))
        {
            transport.ConnectCallback = PinnedConnectAsync;
        }

        if (options.AllowUntrustedCertificates)
        {
            transport.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;

            _logger.LogWarning("按设置接受不受信任的服务器证书，传输内容可能在中途被读取或改写");
        }

        RetryHandler retries = new(options.RetryCount, options.Backoff, options.RetryDelayMilliseconds, _logger)
        {
            InnerHandler = transport
        };

        _logger.LogInformation(
            "应用网络设置，代理 {Proxy}，连接超时 {Connect} 秒，请求超时 {Request} 秒，重试 {Retry} 次，HTTP 版本 {Version}",
            NetworkProxies.Describe(options),
            options.ConnectTimeoutSeconds,
            options.RequestTimeoutSeconds,
            options.RetryCount,
            options.Version);

        return new NetworkPipeline(
            retries,
            TimeSpan.FromSeconds(options.RequestTimeoutSeconds),
            HttpProtocolVersions.Resolve(options.Version));
    }

    private static async ValueTask<Stream> PinnedConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken token)
    {
        IReadOnlyList<IPAddress>? vetted = await HostGuard.ResolvePublicAsync(context.DnsEndPoint.Host, token);

        if (vetted is null)
        {
            throw new HttpRequestException("目标解析到非公网地址，已拒绝连接");
        }

        Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync([.. vetted], context.DnsEndPoint.Port, token);

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();

            throw;
        }
    }

    private string? Password(NetworkOptions options)
    {
        if (!ProxyModes.NeedsAuthentication(options.ProxyMode)
            || options.ProxyAuthentication != ProxyAuthentication.UserName)
        {
            return null;
        }

        return _protector.TryUnprotect(options.ProxyPasswordCipher, out string plain) ? plain : null;
    }
}

internal sealed class NetworkPipeline(HttpMessageHandler handler, TimeSpan timeout, Version version)
{
    private readonly object _gate = new();
    private readonly HttpMessageInvoker _invoker = new(handler, disposeHandler: true);
    private int _references = 1;
    private bool _retired;

    public TimeSpan Timeout { get; } = timeout;

    public Version Version { get; } = version;

    public HttpMessageHandler Lease()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_retired, this);
            _references++;

            return new ClientLease(this);
        }
    }

    public void Retire()
    {
        lock (_gate)
        {
            if (_retired)
            {
                return;
            }

            _retired = true;
            Release();
        }
    }

    private void Retain()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_references == 0, this);
            _references++;
        }
    }

    private void Release()
    {
        lock (_gate)
        {
            if (--_references == 0)
            {
                _invoker.Dispose();
            }
        }
    }

    private sealed class ClientLease(NetworkPipeline owner) : HttpMessageHandler
    {
        private readonly object _gate = new();
        private bool _disposed;

        private void Begin()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                owner.Retain();
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Begin();

            try
            {
                HttpResponseMessage response = await owner._invoker.SendAsync(request, token).ConfigureAwait(false);
                response.Content = new ResponseLease(response.Content, owner);

                return response;
            }
            catch
            {
                owner.Release();
                throw;
            }
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken token)
        {
            Begin();

            try
            {
                HttpResponseMessage response = owner._invoker.Send(request, token);
                response.Content = new ResponseLease(response.Content, owner);

                return response;
            }
            catch
            {
                owner.Release();
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_gate)
                {
                    if (!_disposed)
                    {
                        _disposed = true;
                        owner.Release();
                    }
                }
            }

            base.Dispose(disposing);
        }
    }

    private sealed class ResponseLease : HttpContent
    {
        private readonly HttpContent _content;
        private NetworkPipeline? _owner;

        public ResponseLease(HttpContent content, NetworkPipeline owner)
        {
            _content = content;
            _owner = owner;

            foreach (var header in content.Headers)
            {
                Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            long? declared = _content.Headers.ContentLength;
            length = declared ?? 0;

            return declared.HasValue;
        }

        protected override void SerializeToStream(Stream stream, TransportContext? context, CancellationToken token)
        {
            _content.CopyTo(stream, context, token);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return _content.CopyToAsync(stream, context);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            return _content.CopyToAsync(stream, context, token);
        }

        protected override async Task<Stream> CreateContentReadStreamAsync()
            => new ReadingLease(await _content.ReadAsStreamAsync().ConfigureAwait(false), Release);

        protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken token)
            => new ReadingLease(await _content.ReadAsStreamAsync(token).ConfigureAwait(false), Release);

        protected override Stream CreateContentReadStream(CancellationToken token)
            => new ReadingLease(_content.ReadAsStream(token), Release);

        private void Release()
        {
            Interlocked.Exchange(ref _owner, null)?.Release();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    _content.Dispose();
                }
                finally
                {
                    Release();
                }
            }

            base.Dispose(disposing);
        }
    }

    private sealed class ReadingLease(Stream inner, Action release) : Stream
    {
        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override bool CanTimeout => inner.CanTimeout;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override int ReadTimeout { get => inner.ReadTimeout; set => inner.ReadTimeout = value; }

        public override int WriteTimeout { get => inner.WriteTimeout; set => inner.WriteTimeout = value; }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken token) => inner.FlushAsync(token);

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => inner.ReadAsync(buffer, offset, count, token);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
            => inner.ReadAsync(buffer, token);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => inner.WriteAsync(buffer, offset, count, token);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
            => inner.WriteAsync(buffer, token);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    inner.Dispose();
                }
                finally
                {
                    release();
                }
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                release();
            }

            GC.SuppressFinalize(this);
        }
    }
}
