using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Vst3;

namespace NAudioDaw.Plugins;

/// <summary>One of the plug-ins in a file.</summary>
public sealed record ScannedClass(string ClassId, string Name, string Vendor, bool IsEffect);

/// <summary>
/// Finds out what is in plug-in files. The only way is to load them, and a faulty one can crash, so
/// this runs a second copy of the app without a window to do it.
/// </summary>
/// <param name="executable">The app.</param>
internal sealed class PluginScanner(string executable) : IDisposable
{
    /// <summary>The argument that starts the app as a scanner.</summary>
    public const string Argument = "--scan-plugins";

    /// <summary>Plug-ins can write to the console too.</summary>
    private const string Marker = "@NAudioDaw@";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private Process? process;

    /// <summary>Runs the second copy. It reads paths from the console, and writes what is in each. This never returns.</summary>
    public static void Run()
    {
        // Close at once after a crash, instead of showing a message.
        SetErrorMode(0x8003);
        var utf8 = new UTF8Encoding(false);
        using var requests = new StreamReader(Console.OpenStandardInput(), utf8);
        using var replies = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };
        while (requests.ReadLine() is { } path)
        {
            ScannedClass[]? classes = null;
            try
            {
                classes = [.. Vst3Module.Load(path).GetClasses().Where(c => c.IsAudioModule).Select(c => new ScannedClass(c.ClassId, c.Name, c.Vendor, c.IsEffect))];
            }
            catch (Exception)
            {
                // It isn't one that can be used.
            }
            replies.WriteLine(Marker + JsonSerializer.Serialize(classes));
        }
        // Not Exit, which lets every plug-in run more code.
        Process.GetCurrentProcess().Kill();
    }

    /// <summary>Gets what is in a file, or null if it can't be loaded.</summary>
    public async Task<ScannedClass[]?> ScanAsync(string path, CancellationToken cancellation)
    {
        process ??= Start();
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        patience.CancelAfter(Patience);
        try
        {
            await process.StandardInput.WriteLineAsync(path.AsMemory(), patience.Token);
            await process.StandardInput.FlushAsync(patience.Token);
            while (await process.StandardOutput.ReadLineAsync(patience.Token) is { } line)
            {
                if (line.IndexOf(Marker, StringComparison.Ordinal) is >= 0 and var at)
                    return JsonSerializer.Deserialize<ScannedClass[]>(line[(at + Marker.Length)..]);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException || (ex is OperationCanceledException && !cancellation.IsCancellationRequested))
        {
            // It crashed or stopped responding. The next file gets a new copy.
        }
        catch (OperationCanceledException)
        {
            Dispose();
            throw;
        }
        Dispose();
        return null;
    }

    public void Dispose()
    {
        if (process == null)
            return;
        try
        {
            process.Kill();
        }
        catch (InvalidOperationException)
        {
            // It has already gone.
        }
        process.Dispose();
        process = null;
    }

    private Process Start()
    {
        var utf8 = new UTF8Encoding(false);
        return Process.Start(new ProcessStartInfo(executable, Argument)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
