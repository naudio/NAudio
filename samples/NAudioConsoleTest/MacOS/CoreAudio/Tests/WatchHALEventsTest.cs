
using NAudio.MacOS.CoreAudio;

using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.CoreAudio.Tests;

/// <summary>
/// Exercises several ported property listeners we have converted to .NET events,
/// we listen to them and verify that they are working by making physical changes,
/// such as, removing or adding audio devices. Inspired by the <c>DeviceNotificationWatcherTest</c> on WASAPI.
/// </summary>
internal sealed class WatchHALEventsTest : IConsoleTest
{
    public string Id => "WatchHALEvents";

    public string Description => "Attaches several event handlers to common HAL events to listen to changes in the system.";

    public MenuPath? MenuLocation => new("Watch HAL events", Group: "Monitor events");

    public IReadOnlyList<TestParameter> Parameters =>
    [
        new("duration", typeof(TimeSpan), Required: false, Default: TimeSpan.FromSeconds(30),
            Help: "how long to watch for notifications"),
    ];

    public TestResult Run(TestContext context)
    {
        var notifyCount = 0;
        var duration = context.Get<TimeSpan>("duration");

        AudioSystemObject.Instance.ServiceRestarted += (_) =>
        {
            Interlocked.Increment(ref notifyCount);
            Log("ServiceRestarted", string.Empty);
        };

        AudioSystemObject.Instance.DefaultInputDeviceChanged += (_) =>
        {
            Interlocked.Increment(ref notifyCount);
            var device = AudioSystemObject.Instance.DefaultInputDevice;
            if (device is null)
            {
                Log("DefaultInputDeviceChanged", $"[yellow]NULL");
            }
            else
            {
                Log("DefaultInputDeviceChanged", $"[grey]{device.Name}: {device.Manufacturer}, {device.DeviceUID}");
            }
        };

        AudioSystemObject.Instance.DefaultOutputDeviceChanged += (_) =>
        {
            Interlocked.Increment(ref notifyCount);
            var device = AudioSystemObject.Instance.DefaultOutputDevice;
            if (device is null)
            {
                Log("DefaultOutputDeviceChanged", $"[yellow]NULL");
            }
            else
            {
                Log("DefaultOutputDeviceChanged", $"[grey]{device.Name}: {device.Manufacturer}, {device.DeviceUID}");
            }
        };

        AudioSystemObject.Instance.DefaultSystemOutputDeviceChanged += (_) =>
        {
            Interlocked.Increment(ref notifyCount);
            var device = AudioSystemObject.Instance.DefaultSystemOutputDevice;
            if (device is null)
            {
                Log("DefaultSystemOutputDeviceChanged", $"[yellow]NULL");
            }
            else
            {
                Log("DefaultSystemOutputDeviceChanged", $"[grey]{device.Name}: {device.Manufacturer}, {device.DeviceUID}");
            }
        };

        AudioSystemObject.Instance.DeviceListChanged += (_) =>
        {
            Interlocked.Increment(ref notifyCount);
            Log("DeviceListChanged", $"[grey]New device count: {AudioSystemObject.Instance.Devices.Length}");
        };

        AnsiConsole.MarkupLine(
            $"[green]Watching for {duration.TotalSeconds:F0}s.[/] " +
            "[dim]Plug/unplug a USB/Bluetooth device, or change the default in Audio MIDI setup, or create an aggregate device. Ctrl+C to stop early.[/]\n");

        // Block until the duration elapses or the user cancels.
        context.Cancellation.WaitHandle.WaitOne(duration);

        var diagnostics = new Dictionary<string, string>
        {
            ["durationSec"] = duration.TotalSeconds.ToString("F0"),
            ["notifications"] = notifyCount.ToString(),
        };

        if (context.Cancellation.IsCancellationRequested)
            return TestResult.Skipped($"Cancelled after {notifyCount} notification(s)");

        return TestResult.Pass($"Watched {duration.TotalSeconds:F0}s, {notifyCount} notification(s) received",
            diagnostics);
    }

    private static void Log(string method, string body) =>
        AnsiConsole.MarkupLine($"[blue]{DateTime.Now:HH:mm:ss.fff}[/] [bold]{method}[/] {body}");
}