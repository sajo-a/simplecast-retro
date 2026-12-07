using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RetroPlanner.Tests.Ai;

/// <summary>A request the fake server received.</summary>
public sealed record ReceivedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>What the fake server sends back: a status and body, optionally trickled slowly.</summary>
public sealed record FakeReply(int Status, string Body, TimeSpan? TrickleDelay = null, string? RetryAfter = null);

/// <summary>
/// A minimal HTTP/1.1 server on 127.0.0.1 with a free port, built on a raw socket so tests
/// need no admin rights. Each connection gets the next queued reply.
/// </summary>
public sealed class FakeAiServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Queue<FakeReply> _replies = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<ReceivedRequest> _received = [];

    public FakeAiServer(params FakeReply[] replies)
    {
        foreach (var r in replies)
        {
            _replies.Enqueue(r);
        }

        _listener.Start();
        _ = Task.Run(Loop);
    }

    public string Url(string path = "/v1/chat/completions") => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{path}";

    public IReadOnlyList<ReceivedRequest> Received
    {
        get
        {
            lock (_received)
            {
                return _received.ToList();
            }
        }
    }

    private async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var request = await ReadRequest(stream);
                lock (_received)
                {
                    _received.Add(request);
                }

                FakeReply reply;
                lock (_replies)
                {
                    reply = _replies.Count > 1 ? _replies.Dequeue() : _replies.Peek();
                }

                byte[] body = Encoding.UTF8.GetBytes(reply.Body);
                string head = $"HTTP/1.1 {reply.Status} X\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n" +
                              (reply.RetryAfter is null ? string.Empty : $"Retry-After: {reply.RetryAfter}\r\n") + "\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _stop.Token);
                if (reply.TrickleDelay is TimeSpan delay)
                {
                    foreach (byte b in body)
                    {
                        await stream.WriteAsync(new[] { b }, _stop.Token);
                        await stream.FlushAsync(_stop.Token);
                        await Task.Delay(delay, _stop.Token);
                    }
                }
                else
                {
                    await stream.WriteAsync(body, _stop.Token);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // The client went away (for example, it timed out): nothing to do.
            }
        }
    }

    private static async Task<ReceivedRequest> ReadRequest(NetworkStream stream)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (!EndsWithBlankLine(bytes) && await stream.ReadAsync(one) == 1)
        {
            bytes.Add(one[0]);
        }

        var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var parts = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        int length = headers.TryGetValue("Content-Length", out var l) ? int.Parse(l) : 0;
        var body = new byte[length];
        int read = 0;
        while (read < length)
        {
            read += await stream.ReadAsync(body.AsMemory(read));
        }

        return new ReceivedRequest(parts[0], parts[1], headers, Encoding.UTF8.GetString(body));
    }

    private static bool EndsWithBlankLine(List<byte> b) =>
        b.Count >= 4 && b[^4] == '\r' && b[^3] == '\n' && b[^2] == '\r' && b[^1] == '\n';

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
