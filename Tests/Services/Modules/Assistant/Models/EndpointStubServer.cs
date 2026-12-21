using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Tests.Services.Modules.Assistant.Models;

public sealed class EndpointStubServer : IDisposable
{
    private readonly TcpListener _listener;

    private readonly Func<Stream, Task> _respond;

    private readonly CancellationTokenSource _stop = new();

    private readonly Task _loop;

    private int _requests;

    private EndpointStubServer(Func<Stream, Task> respond)
    {
        _respond = respond;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();

        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }

    public string BaseUrl => "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture);

    public int Requests => Volatile.Read(ref _requests);

    public static EndpointStubServer Refusing(int status, string body)
    {
        return new EndpointStubServer(stream => WriteJsonAsync(stream, status, body));
    }

    public static EndpointStubServer Streaming(int pieces, TimeSpan gap, params string[] tail)
    {
        return new EndpointStubServer(async stream =>
        {
            await WriteHeadAsync(stream, 200, "text/event-stream", chunked: true);

            for (int index = 0; index < pieces; index++)
            {
                await WritePieceAsync(stream, Chunk("字"));
            }

            await Task.Delay(gap, CancellationToken.None);

            foreach (string piece in tail)
            {
                await WritePieceAsync(stream, piece);
            }

            await WriteAsync(stream, "0\r\n\r\n");
        });
    }

    public static string Chunk(string text)
    {
        return "data: {\"id\":\"c\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\","
            + "\"choices\":[{\"index\":0,\"delta\":{\"content\":\"" + text + "\"},\"finish_reason\":null}]}\n\n";
    }

    public static string Closing { get; } =
        "data: {\"id\":\"c\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\","
        + "\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _loop.Wait(TimeSpan.FromSeconds(5));
        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;

            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception failure)
                when (failure is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            using (client)
            {
                try
                {
                    NetworkStream stream = client.GetStream();

                    await ReadHeadAsync(stream);

                    Interlocked.Increment(ref _requests);

                    await _respond(stream);
                }
                catch (Exception failure) when (failure is IOException or ObjectDisposedException)
                {
                    continue;
                }
            }
        }
    }

    private static Task WriteJsonAsync(Stream stream, int status, string body)
    {
        return WriteAsync(
            stream,
            "HTTP/1.1 " + status.ToString(CultureInfo.InvariantCulture) + " Stub\r\n"
                + "Content-Type: application/json\r\n"
                + "Content-Length: " + Encoding.UTF8.GetByteCount(body).ToString(CultureInfo.InvariantCulture) + "\r\n"
                + "Connection: close\r\n\r\n"
                + body);
    }

    private static Task WriteHeadAsync(Stream stream, int status, string media, bool chunked)
    {
        return WriteAsync(
            stream,
            "HTTP/1.1 " + status.ToString(CultureInfo.InvariantCulture) + " Stub\r\n"
                + "Content-Type: " + media + "\r\n"
                + (chunked ? "Transfer-Encoding: chunked\r\n" : string.Empty)
                + "Connection: close\r\n\r\n");
    }

    private static async Task WritePieceAsync(Stream stream, string text)
    {
        byte[] body = Encoding.UTF8.GetBytes(text);

        await WriteAsync(stream, body.Length.ToString("X", CultureInfo.InvariantCulture) + "\r\n");
        await stream.WriteAsync(body);
        await WriteAsync(stream, "\r\n");
    }

    private static async Task WriteAsync(Stream stream, string text)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
        await stream.FlushAsync();
    }

    private static async Task ReadHeadAsync(Stream stream)
    {
        List<byte> head = [];
        byte[] one = new byte[1];

        while (await stream.ReadAsync(one) == 1)
        {
            head.Add(one[0]);

            int count = head.Count;

            if (count >= 4 && head[count - 4] == 13 && head[count - 3] == 10 && head[count - 2] == 13 && head[count - 1] == 10)
            {
                break;
            }
        }

        int length = 0;

        foreach (string line in Encoding.ASCII.GetString([.. head]).Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(line[15..].Trim(), CultureInfo.InvariantCulture);
            }
        }

        byte[] body = new byte[length];

        for (int read = 0; read < length;)
        {
            int got = await stream.ReadAsync(body.AsMemory(read));

            if (got == 0)
            {
                break;
            }

            read += got;
        }
    }
}
