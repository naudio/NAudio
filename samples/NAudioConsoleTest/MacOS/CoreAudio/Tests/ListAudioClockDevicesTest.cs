
using NAudio.MacOS.CoreAudio;
using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.CoreAudio.Tests;

public sealed class ListAudioClockDevicesTest : IConsoleTest
{
    public string Id => "ListAudioClockDevices";

    public string Description => "Lists all the audio clock devices currently existing in the system.";

    public MenuPath? MenuLocation => new("List all audio clock devices", Group: "Smoke tests");

    public IReadOnlyList<TestParameter> Parameters => [];

    public TestResult Run(TestContext context)
    {
        var list = AudioSystemObject.Instance.ClockDeviceList;

        if (context.Interactive)
        {
            var table = new Table()
                .Border(TableBorder.Rounded)
                .AddColumns("ID", "Is alive?", "Is running?", "Latency (in frames)", "Nomimal sample rate", "Available nomimal sample rates");

            foreach (var device in list)
            {
                var sampleRatesTable = new Table()
                    .Border(TableBorder.Rounded)
                    .AddColumns("Min", "Max");

                foreach (var sr in device.AvailableNomimalSampleRates)
                {
                    sampleRatesTable.AddRow(
                        new Text(sr.min.ToString()),
                        new Text(sr.max.ToString())
                    );
                }

                table.AddRow(
                    new Text(device.DeviceUID),
                    new Text(device.IsAlive ? "Yes" : "No"),
                    new Text(device.IsRunning ? "Yes" : "No"),
                    new Text(device.Latency.ToString()),
                    new Text(device.NominalSampleRate.ToString()),
                    sampleRatesTable
                );
            }

            AnsiConsole.Write(table);
        }

        return TestResult.Pass(
            $"Successfully found {list.Length} clock devices",
            new Dictionary<string, string>([
                new("clockDeviceCount", list.Length.ToString())
            ])
        );
    }
}