

using NAudio.MacOS.CoreAudio;
using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.CoreAudio.Tests;

public sealed class ListDevicesTest : IConsoleTest
{
    public string Id => "ListDevices";

    public string Description => "Lists all the audio devices currently existing in the system.";

    public MenuPath? MenuLocation => new("List all audio devices", Group: "Smoke tests");

    public IReadOnlyList<TestParameter> Parameters => [];

    private enum CoreAudioDataFlow
    {
        None,
        Render,
        Capture,
        RenderAndCapture
    }

    public TestResult Run(TestContext context)
    {
        var devices = AudioSystemObject.Instance.Devices;

        if (context.Interactive)
        {
            var table = new Table()
                .Border(TableBorder.Rounded)
                .AddColumns("Friendly Name", "Manufacturer", "Data Flow", "ID", "Streams");

            foreach (var d in devices)
            {
                var streamTable = new Table()
                    .Border(TableBorder.Rounded)
                    .AddColumns("Latency (in Frames)", "Enabled?", "Terminal Type", "Direction", "Physical Format", "Virtual Format");

                foreach (var stream in d.GetStreams(AudioObjectPropertyScopeConstants.Global))
                {
                    streamTable.AddRow(
                        Markup.Escape(stream.Latency.ToString()),
                        Markup.Escape(stream.IsActive ? "Yes" : "No"),
                        Markup.Escape(stream.TerminalType.ToString()),
                        Markup.Escape(stream.Direction.ToString()),
                        Markup.Escape(stream.PhysicalFormat.ToString()),
                        Markup.Escape(stream.VirtualFormat.ToString())
                    );
                }

                table.AddRow(
                    new Text(d.Name),
                    new Text(d.Manufacturer),
                    new Text(DetermineDataFlow(d).ToString()),
                    new Text(d.DeviceUID),
                    streamTable
                );
            }

            AnsiConsole.Write(table);
        }

        var renderCount = devices.Count(d => d.GetStreams(AudioObjectPropertyScopeConstants.Output).Length > 0);
        var captureCount = devices.Count(d => d.GetStreams(AudioObjectPropertyScopeConstants.Input).Length > 0);

        return TestResult.Pass(
            $"{devices.Length} active devices ({renderCount} render, {captureCount} capture)",
            new Dictionary<string, string>
            {
                ["totalEndpoints"] = devices.Length.ToString(),
                ["renderEndpoints"] = renderCount.ToString(),
                ["captureEndpoints"] = captureCount.ToString(),
            }
        );
    }


    private static CoreAudioDataFlow DetermineDataFlow(AudioDevice device)
    {
        bool hasOutput = device.GetStreams(AudioObjectPropertyScopeConstants.Output).Length > 0;
        bool hasInput = device.GetStreams(AudioObjectPropertyScopeConstants.Input).Length > 0;

        if (hasInput && hasOutput)
        {
            return CoreAudioDataFlow.RenderAndCapture;
        }
        else if (hasInput)
        {
            return CoreAudioDataFlow.Capture;
        }
        else if (hasOutput)
        {
            return CoreAudioDataFlow.Render;
        }
        else
        {
            return CoreAudioDataFlow.None;
        }
    }
}