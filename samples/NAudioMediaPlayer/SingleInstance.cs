using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NAudioMediaPlayer;

/// <summary>
/// Makes sure that there is only one player at a time, as two would keep replacing each other's saved lists. Another one
/// passes on whatever it was asked to open.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    private readonly string name;
    private readonly Mutex mutex;
    private readonly CancellationTokenSource stop = new();

    /// <param name="name">What the players know each other by.</param>
    public SingleInstance(string name)
    {
        // Each person who is signed in can have their own.
        this.name = $"{name}-{Environment.UserName}-{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
        mutex = new Mutex(false, this.name, out var isFirst);
        IsFirst = isFirst;
    }

    public bool IsFirst { get; }

    /// <summary>Asks the first player to open some files, or just to show itself. Returns false if it doesn't answer.</summary>
    public bool Send(string[] paths)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(LongestWait);
            // Windows only lets the first one come to the front if this one, which was just started, says so.
            AllowSetForegroundWindow(-1);
            JsonSerializer.Serialize(pipe, paths);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Listens to other players until this is disposed.</summary>
    /// <param name="received">What to do with the paths. It is called on another thread.</param>
    public async Task ListenAsync(Action<string[]> received)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                if (await JsonSerializer.DeserializeAsync<string[]>(pipe, cancellationToken: stop.Token).ConfigureAwait(false) is { } paths)
                    received(paths);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // The other one closed too soon. Wait for the next.
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        mutex.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);
}
