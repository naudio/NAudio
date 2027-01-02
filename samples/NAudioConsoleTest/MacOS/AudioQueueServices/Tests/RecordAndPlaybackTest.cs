
using NAudio.Wave;
using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.AudioQueueServices.Tests;

/// <summary>
/// Records from a capture endpoint into memory for <c>recordDuration</c>, then plays the
/// captured audio back through the render endpoint. End-to-end smoke test for
/// <see cref="AudioQueueRecorder"/> + <see cref="AudioQueuePlayer"/>.
/// </summary>
internal sealed class RecordAndPlaybackTest : IConsoleTest
{
    public string Id => "RecordAndPlayback";
    public MenuPath? MenuLocation => new("Record and playback", Group: "Recorder", Order: 0);
    public string Description => "Record from capture endpoint to memory, then play back through render endpoint";

    public IReadOnlyList<TestParameter> Parameters =>
        new List<TestParameter>([
            new("recordDuration", typeof(TimeSpan), Required: false, Default: TimeSpan.FromSeconds(15),
                Help: "recording duration"),
        ])
        .Concat(QueueBuildingHelpers.CommonRecorderProperties)
        .Concat(QueueBuildingHelpers.CommonPlayerProperties)
        .ToList();

    public TestResult Run(TestContext ctx)
    {
        var recordDuration = ctx.Get<TimeSpan>("recordDuration");

        // ---- setup ----
        using var recorder = QueueBuildingHelpers.BuildAudioQueueRecorder(ctx).Build();
        using var player = QueueBuildingHelpers.BuildAudioQueuePlayer(ctx).Build();

        AnsiConsole.MarkupLine($"[grey]Capture:[/] {Markup.Escape(recorder.Device?.Name ?? "<Default device stream routing>")}");
        AnsiConsole.MarkupLine($"[grey]Render:[/]  {Markup.Escape(player.Device?.Name ?? "<Default device stream routing>")}");
        AnsiConsole.MarkupLine($"[grey]Duration:[/] {recordDuration.TotalSeconds:F0}s");
        AnsiConsole.WriteLine();

        // ---- record ----
        var captured = new MemoryStream();
        var waveFormat = recorder.CaptureFormat;
        recorder.DataAvailable += (buffer, _, _) =>
        {
            captured.Write(buffer);
        };

        AnsiConsole.MarkupLine(
            $"[bold red]Recording for {recordDuration.TotalSeconds:F0}s...[/] " +
            $"[dim]({(ctx.Interactive ? "ESC stops early" : "Ctrl+C stops early")})[/]");
        recorder.StartRecording();
        var recordStart = DateTime.UtcNow;
        while (DateTime.UtcNow - recordStart < recordDuration)
        {
            if (ctx.Interactive && Console.KeyAvailable
                && Console.ReadKey(intercept: true).Key == ConsoleKey.Escape) break;
            if (ctx.Cancellation.WaitHandle.WaitOne(100)) break;
        }
        recorder.StopRecording();

        if (ctx.Cancellation.IsCancellationRequested)
            return TestResult.Skipped("Cancelled during recording, no playback");

        var capturedBytes = captured.ToArray();
        AnsiConsole.MarkupLine($"\n[grey]Captured {capturedBytes.Length / 1024}KB ({waveFormat})[/]");
        if (capturedBytes.Length == 0)
            return TestResult.Fail("No audio data captured (silent device?)");

        // ---- playback ----
        AnsiConsole.MarkupLine($"\n[bold green]Playing back through {Markup.Escape(player.Device?.Name ?? "<Default device stream routing>")}[/]");

        var rawStream = new RawSourceWaveStream(new MemoryStream(capturedBytes), waveFormat);
        player.Init(rawStream);

        var playStart = DateTime.UtcNow;
        player.Play();
        var maxPlay = recordDuration + TimeSpan.FromSeconds(2); // small grace
        while (player.PlaybackState != PlaybackState.Stopped)
        {
            if (ctx.Interactive && Console.KeyAvailable
                && Console.ReadKey(intercept: true).Key == ConsoleKey.Escape) break;
            if (ctx.Cancellation.WaitHandle.WaitOne(100)) break;
            if (DateTime.UtcNow - playStart >= maxPlay) break;
        }
        player.Stop();

        return TestResult.Pass(
            $"Recorded {capturedBytes.Length / 1024}KB, played back through {player.Device?.Name ?? "<Default device stream routing>"}",
            new Dictionary<string, string>
            {
                ["captureDevice"] = recorder.Device?.Name ?? "Default device stream routing",
                ["renderDevice"] = player.Device?.Name ?? "Default device stream routing",
                ["capturedBytes"] = capturedBytes.Length.ToString(),
                ["waveFormat"] = waveFormat.ToString(),
            });
    }
}
