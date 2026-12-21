using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Tests.Framework.Platform.Network;

public sealed class LoopbackServer : IDisposable
{
    private readonly TcpListener _listener;

    private readonly Queue<int> _replies = new();

    private readonly List<string> _heads = [];

    private readonly Task _loop;

    private int _requests;

    public LoopbackServer(params int[] statuses)
    {
        foreach (int status in statuses)
        {
            _replies.Enqueue(status);
        }

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();

        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }

    public string Url => "http://127.0.0.1:" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/probe";

    public int Requests => Volatile.Read(ref _requests);

    public bool SendsCookie { get; init; }

    public Exception? Stopped { get; private set; }

    public IReadOnlyList<string> Heads
    {
        get
        {
            lock (_heads)
            {
                return [.. _heads];
            }
        }
    }

    public void Dispose()
    {
        _listener.Stop();
        _loop.Wait(TimeSpan.FromSeconds(2));
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync();
                using NetworkStream stream = client.GetStream();

                string head = await ReadHeadAsync(stream);

                lock (_heads)
                {
                    _heads.Add(head);
                }

                Interlocked.Increment(ref _requests);

                await stream.WriteAsync(Reply(Next()));
                await stream.FlushAsync();
            }
        }
        catch (Exception failure)
            when (failure is ObjectDisposedException or SocketException or InvalidOperationException or IOException)
        {
            Stopped = failure;
        }
    }

    private int Next()
    {
        lock (_replies)
        {
            return _replies.Count == 0 ? 200 : _replies.Dequeue();
        }
    }

    private byte[] Reply(int status)
    {
        StringBuilder text = new();

        text.Append("HTTP/1.1 ")
            .Append(status.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(" Reply\r\nContent-Length: 0\r\nConnection: close\r\n");

        if (SendsCookie)
        {
            text.Append("Set-Cookie: probe=1; Path=/\r\n");
        }

        text.Append("\r\n");

        return Encoding.ASCII.GetBytes(text.ToString());
    }

    private static async Task<string> ReadHeadAsync(NetworkStream stream)
    {
        StringBuilder head = new();
        byte[] buffer = new byte[1];
        int matched = 0;

        while (matched < 4)
        {
            int read = await stream.ReadAsync(buffer);

            if (read == 0)
            {
                break;
            }

            char current = (char)buffer[0];

            head.Append(current);

            matched = (matched, current) switch
            {
                (0, '\r') or (2, '\r') => matched + 1,
                (1, '\n') or (3, '\n') => matched + 1,
                (_, '\r') => 1,
                _ => 0
            };
        }

        return head.ToString();
    }
}
