
using NAudio.Wave;
using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.AudioQueueServices.Tests;

internal sealed class RecordToWavFileTest : IConsoleTest
{
    public string Id => "RecordToWavFile";
    public MenuPath? MenuLocation => new("Record to WAV file", Group: "Recorder", Order: 1);
    public string Description => "Record from capture endpoint into a WAV file for a fixed duration";

    public IReadOnlyList<TestParameter> Parameters =>
        new List<TestParameter>([
            new("output", typeof(string), Required: false,
                Help: "output WAV path (auto-named on Desktop if blank)"),
            new("duration", typeof(TimeSpan), Required: false, Default: TimeSpan.FromSeconds(10),
                Help: "recording duration")
        ])
        .Concat(QueueBuildingHelpers.CommonRecorderProperties)
        .ToList();

    public TestResult Run(TestContext ctx)
    {
        var duration = ctx.Get<TimeSpan>("duration");
        ctx.TryGet<string>("output", out var filePath);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            filePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                $"NAudio_Recording_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
        }
        else
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        }

        using var recorder = QueueBuildingHelpers.BuildAudioQueueRecorder(ctx).Build();

        var deviceDisplay = recorder.Device?.Name ?? "default device (auto stream routing)";

        AnsiConsole.MarkupLine($"[grey]Device:[/]   {Markup.Escape(deviceDisplay)}");
        AnsiConsole.MarkupLine($"[grey]Output:[/]   {Markup.Escape(filePath)}");
        AnsiConsole.MarkupLine($"[grey]Duration:[/] {duration.TotalSeconds:F0}s");
        AnsiConsole.WriteLine();

        var writer = new WaveFileWriter(filePath, recorder.CaptureFormat);
        long pcmBytes = 0;
        recorder.DataAvailable += (buffer, _, _) =>
        {
            writer.Write(buffer);
            Interlocked.Add(ref pcmBytes, buffer.Length);
        };

        AnsiConsole.MarkupLine(
            $"[bold red]Recording for {duration.TotalSeconds:F0}s...[/] " +
            $"[dim]({(ctx.Interactive ? "ESC stops early" : "Ctrl+C stops early")})[/]");
        recorder.StartRecording();
        var start = DateTime.UtcNow;
        while (DateTime.UtcNow - start < duration)
        {
            if (ctx.Interactive && Console.KeyAvailable
                && Console.ReadKey(intercept: true).Key == ConsoleKey.Escape) break;
            if (ctx.Cancellation.WaitHandle.WaitOne(100)) break;
        }
        recorder.StopRecording();

        var recordedDuration = writer.TotalTime;
        writer.Dispose();

        var cancelled = ctx.Cancellation.IsCancellationRequested;
        var outputInfo = new FileInfo(filePath);

        var diagnostics = new Dictionary<string, string>
        {
            ["captureDevice"] = deviceDisplay,
            ["outputPath"] = filePath,
            ["outputBytes"] = outputInfo.Length.ToString(),
            ["pcmBytes"] = pcmBytes.ToString(),
            ["recordedDurationMs"] = recordedDuration.TotalMilliseconds.ToString("F0"),
            ["latencyMs"] = recorder.CurrentLatency.ToString(),
        };

        AnsiConsole.MarkupLine($"\n[grey]Saved {outputInfo.Length / 1024}KB to {Markup.Escape(filePath)}[/]");
        AnsiConsole.MarkupLine($"[grey]Recorded: {recordedDuration:mm\\:ss\\.f}[/]");

        if (cancelled)
            return TestResult.Skipped($"Cancelled — file kept ({recordedDuration:mm\\:ss\\.f} recorded)");

        return pcmBytes == 0
            ? TestResult.Fail("No audio data recorded (silent device?)", diagnostics)
            : TestResult.Pass($"Recorded {recordedDuration:mm\\:ss\\.f} to {Path.GetFileName(filePath)}", diagnostics);
    }
}
