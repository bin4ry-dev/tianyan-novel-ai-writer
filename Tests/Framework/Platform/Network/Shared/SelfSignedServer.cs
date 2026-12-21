using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Tests.Framework.Platform.Network;

public sealed class SelfSignedServer : IDisposable
{
    private readonly TcpListener _listener;

    private readonly X509Certificate2 _certificate;

    private readonly Task _loop;

    private readonly CancellationTokenSource _stopping = new();

    private int _handshakes;

    public SelfSignedServer(string body = "{\"version\":1,\"releases\":[]}")
    {
        Body = body;
        _certificate = Create();
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();

        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }

    public string Body { get; }

    public string Url => "https://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture) + "/更新.json";

    public int Handshakes => Volatile.Read(ref _handshakes);

    public void Dispose()
    {
        _stopping.Cancel();
        _listener.Stop();

        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _stopping.Dispose();
        _certificate.Dispose();
    }

    private static X509Certificate2 Create()
    {
        using RSA key = RSA.Create(2048);

        CertificateRequest request = new(
            "CN=127.0.0.1",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        SubjectAlternativeNameBuilder names = new();

        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        using X509Certificate2 made = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(1));

        return X509CertificateLoader.LoadPkcs12(
            made.Export(X509ContentType.Pkcs12),
            null,
            X509KeyStorageFlags.Exportable);
    }

    private async Task ServeAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            TcpClient client;

            try
            {
                client = await _listener.AcceptTcpClientAsync(_stopping.Token);
            }
            catch (Exception failure) when (failure is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => TalkAsync(client));
        }
    }

    private async Task TalkAsync(TcpClient client)
    {
        using TcpClient held = client;

        try
        {
            await using SslStream tls = new(held.GetStream(), false);

            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate,
                    ClientCertificateRequired = false
                },
                _stopping.Token);

            Interlocked.Increment(ref _handshakes);

            byte[] head = new byte[4096];

            await tls.ReadAtLeastAsync(head, 1, throwOnEndOfStream: false, _stopping.Token);

            byte[] payload = Encoding.UTF8.GetBytes(Body);
            string answer = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "
                + payload.Length.ToString(CultureInfo.InvariantCulture)
                + "\r\nConnection: close\r\n\r\n";

            await tls.WriteAsync(Encoding.ASCII.GetBytes(answer), _stopping.Token);
            await tls.WriteAsync(payload, _stopping.Token);
            await tls.FlushAsync(_stopping.Token);
        }
        catch (Exception failure) when (failure is IOException or AuthenticationException
            or OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }
    }
}
