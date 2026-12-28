
using NAudio.Wave;
using NAudio.MacOS.CoreAudio;

using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

/// <summary>
/// Centralized helpers for building Audio Queues.
/// </summary>
public static class QueueBuildingHelpers
{
    public static IReadOnlyList<TestParameter> CommonPlayerProperties =>
    [
        new("renderDevice", typeof(string), Required: false, Default: "default",
            Help: "render endpoint friendly name, 'default', or auto stream routing",
            ChoiceProvider: GetPlayerDeviceNames),
        new("latency", typeof(int), Required: false, Default: 300, Help: "Latency to apply to the player"),
        new("numBuffers", typeof(int), Required: false, Default: 8, Help: "# of buffers to use for keeping the audio data until they are actually rendered"),
    ];

    private static IReadOnlyList<string> GetPlayerDeviceNames()
    {
        List<string> devices = new();

        devices.Add("default");
        devices.Add("routing");

        foreach (var device in AudioSystemObject.Instance.Devices)
        {
            if (device.GetStreams(AudioObjectPropertyScopeConstants.Output).Length > 0)
            {
                devices.Add(device.Name);
            }
        }

        return devices;
    }

    public static AudioQueuePlayerBuilder BuildAudioQueuePlayer(TestContext context)
    {
        AudioQueuePlayerBuilder builder = new();

        var deviceName = context.Get<string>("renderDevice");
        if (deviceName == "default")
        {
            var dev = AudioSystemObject.Instance.DefaultOutputDevice;
            if (dev is null)
            {
                AnsiConsole.MarkupLine("[yellow]No default output device found; assuming default device stream routing.");
                builder.WithDefaultDeviceStreamRouting();
            }
            else
            {
                builder.WithDevice(dev);
            }
        }
        else if (deviceName == "routing")
        {
            builder.WithDefaultDeviceStreamRouting();
        }
        else
        {
            bool foundDevice = false;
            foreach (var device in AudioSystemObject.Instance.Devices)
            {
                if (device.Name.Contains(deviceName) && device.GetStreams(AudioObjectPropertyScopeConstants.Output).Length > 0)
                {
                    builder.WithDevice(device);
                    foundDevice = true;
                    break;
                }
            }
            if (!foundDevice)
            {
                AnsiConsole.MarkupLine("[yellow]The specified output device was not found; assuming default device stream routing.");
                builder.WithDefaultDeviceStreamRouting();
            }
        }

        return builder
            .WithLatency(context.Get<int>("latency"))
            .WithNumberOfBuffers(context.Get<int>("numBuffers"));
    }
}