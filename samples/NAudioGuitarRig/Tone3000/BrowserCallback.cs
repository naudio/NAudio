using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NAudioGuitarRig.Tone3000;

/// <summary>
/// Waits for the browser to come back from TONE3000. It is a web server for a single page,
/// which only this computer can reach.
/// </summary>
internal sealed class BrowserCallback : IDisposable
{
    private const string Page = """
        <!doctype html><html><head><meta charset="utf-8"><title>NAudio Guitar Rig</title>
        <style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#1b130f;color:#ece6dc;font:18px Segoe UI,sans-serif}</style>
        </head><body><p>You can close this page and go back to the guitar rig.</p></body></html>
        """;

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);

    public BrowserCallback()
    {
        listener.Start();
        RedirectUri = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/callback";
    }

    public string RedirectUri { get; }

    /// <summary>
    /// Returns the values TONE3000 sent. Anything without the right state is refused: it
    /// didn't come from the page that we opened.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitAsync(string state, CancellationToken cancellation)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancellation);
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            patience.CancelAfter(TimeSpan.FromSeconds(5)); // browsers open spare connections and leave them idle
            try
            {
                await using var stream = client.GetStream();
                var values = ParseRequest(await ReadHeadAsync(stream, patience.Token));
                var isOurs = values != null && values.TryGetValue("state", out var received) && received == state;
                var body = isOurs ? Page : "";
                var response = $"HTTP/1.1 {(isOurs ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\n"
                    + $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(response), patience.Token);
                if (isOurs)
                    return values!;
            }
            catch (Exception ex) when (!cancellation.IsCancellationRequested && ex is IOException or OperationCanceledException)
            {
                cancellation.ThrowIfCancellationRequested();
            }
        }
    }

    public void Dispose() => listener.Dispose();

    private static async Task<string> ReadHeadAsync(NetworkStream stream, CancellationToken cancellation)
    {
        var buffer = new byte[16384];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancellation);
            if (read == 0)
                break;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0)
                break;
        }
        return Encoding.ASCII.GetString(buffer, 0, length);
    }

    private static Dictionary<string, string>? ParseRequest(string head)
    {
        const string start = "GET /callback?";
        if (!head.StartsWith(start, StringComparison.Ordinal))
            return null;
        var values = new Dictionary<string, string>();
        foreach (var pair in head[start.Length..].Split(' ', 2)[0].Split('&'))
        {
            var parts = pair.Split('=', 2);
            values[WebUtility.UrlDecode(parts[0])] = parts.Length > 1 ? WebUtility.UrlDecode(parts[1]) : "";
        }
        return values;
    }
}
