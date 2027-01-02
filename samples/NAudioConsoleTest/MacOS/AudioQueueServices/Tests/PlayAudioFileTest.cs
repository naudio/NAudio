
using NAudio.Wave;
using NAudio.MacOS.CoreAudio;

using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.AudioQueueServices.Tests;

internal sealed class PlayAudioFileTest : IConsoleTest
{
    public string Id => "PlayAudioFile";

    public string Description => "Plays any audio file provided to the test. The AudioQueuePlayer class is used for playback.";

    public MenuPath? MenuLocation => new("Play audio file", Group: "Player", Order: 0);

    public IReadOnlyList<TestParameter> Parameters =>
        new List<TestParameter>([
            new("input", typeof(string), Required: true, Help: "audio file path", IsFilePath: true, FileCategory: "audio"),
            new("maxDuration", typeof(TimeSpan), Required: false, Default: TimeSpan.FromMinutes(5),
                Help: "playback cap (interactive mode uses ESC instead)", CliOnly: true),
        ]).Concat(QueueBuildingHelpers.CommonPlayerProperties).ToList();

    private static IReadOnlyList<string> GetDeviceNames()
    {
        List<string> devices = new();

        devices.Add("default");
        devices.Add("routing");

        foreach (var device in AudioSystemObject.Instance.Devices)
        {
            devices.Add(device.Name);
        }

        return devices;
    }

    public TestResult Run(TestContext context)
    {
        var inputPath = context.Get<string>("input");
        if (!File.Exists(inputPath)) return TestResult.Fail($"Input not found: {inputPath}");

        TimeSpan maxDuration = context.Get<TimeSpan>("maxDuration");

        using var player = QueueBuildingHelpers.BuildAudioQueuePlayer(context).Build();
        using var reader = ExtendedAudioFileReaderFromURL.CreateFromFile(inputPath);

        try { player.Init(reader); }
        catch (Exception ex) { return TestResult.Fail($"Init failed: {ex.Message}"); }

        var deviceDisplay = player.Device?.Name ?? "default device (auto stream routing)";
        AnsiConsole.MarkupLine($"[bold green]Playing[/] [grey]via {Markup.Escape(deviceDisplay)}[/]");
        AnsiConsole.MarkupLine($"[grey]File:[/]   {Markup.Escape(Path.GetFileName(inputPath))}");
        AnsiConsole.MarkupLine($"[grey]Source:[/] {reader.WaveFormat}");
        AnsiConsole.MarkupLine($"[grey]Format:[/] {player.OutputWaveFormat}");
        AnsiConsole.MarkupLine($"[grey]Length:[/] {reader.TotalTime:hh\\:mm\\:ss\\.fff}");
        AnsiConsole.MarkupLine(context.Interactive
            ? "[dim]SPACE pause/resume, ESC stop[/]\n"
            : $"[dim]cap {maxDuration.TotalSeconds:F0}s, Ctrl+C to stop early[/]\n");

        var start = DateTime.UtcNow;
        player.Play();

        while (player.PlaybackState != PlaybackState.Stopped)
        {
            if (context.Interactive && Console.KeyAvailable)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Escape) break;
                if (key.Key == ConsoleKey.Spacebar)
                {
                    if (player.PlaybackState == PlaybackState.Playing)
                    {
                        player.Pause();
                        AnsiConsole.MarkupLine("[yellow]Paused[/]");
                    }
                    else if (player.PlaybackState == PlaybackState.Paused)
                    {
                        player.Play();
                        AnsiConsole.MarkupLine("[green]Resumed[/]");
                    }
                }
            }
            if (context.Cancellation.WaitHandle.WaitOne(100)) break;
            if (!context.Interactive && DateTime.UtcNow - start >= maxDuration) break;
        }
        player.Stop();

        var elapsed = DateTime.UtcNow - start;
        var cancelled = context.Cancellation.IsCancellationRequested;

        var diagnostics = new Dictionary<string, string>
        {
            ["device"] = deviceDisplay,
            ["nBuffers"] = player.NumberOfBuffers.ToString(),
            ["latencyMs"] = player.LatencyMilliseconds.ToString(),
            ["elapsedMs"] = elapsed.TotalMilliseconds.ToString("F0"),
            ["fileDurationMs"] = reader.TotalTime.TotalMilliseconds.ToString("F0"),
        };

        return cancelled
            ? TestResult.Skipped($"Cancelled after {elapsed.TotalSeconds:F1}s")
            : TestResult.Pass($"Played {elapsed.TotalSeconds:F1}s", diagnostics);
    }
}