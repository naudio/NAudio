
using NAudio.MacOS.CoreAudio;
using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.CoreAudio.Tests;

public sealed class ListHALProcessesTest : IConsoleTest
{
    public string Id => "ListHALProcesses";

    public string Description => "Lists all the processes using the HAL for doing playback/recording.";

    public MenuPath? MenuLocation => new("List all processes using the HAL", Group: "Smoke tests");

    public IReadOnlyList<TestParameter> Parameters => [];

    public TestResult Run(TestContext context)
    {
        int usedInputDevicesCount = 0, usedOutputDevicesCount = 0;
        var list = AudioSystemObject.Instance.ProcessObjectList;

        if (context.Interactive)
        {
            var table = new Table()
                .Border(TableBorder.Rounded)
                .AddColumns("PID", "Bundle ID", "Is capturing audio?", "Is rendering audio?", "Devices used (by UID)");

            foreach (var process in list)
            {
                var usedDevices = new List<Text>(32);

                foreach (var device in process.GetDevices(AudioObjectPropertyScopeConstants.Input))
                {
                    usedDevices.Add(new Text("Input: " + device.DeviceUID));
                    usedInputDevicesCount++;
                }

                foreach (var device in process.GetDevices(AudioObjectPropertyScopeConstants.Output))
                {
                    usedDevices.Add(new Text("Output: " + device.DeviceUID));
                    usedOutputDevicesCount++;
                }

                table.AddRow(
                    new Text(process.PID.ToString()),
                    new Text(process.BundleID),
                    new Text(process.IsRunningInput ? "Yes" : "No"),
                    new Text(process.IsRunningOutput ? "Yes" : "No"),
                    new Rows(usedDevices)
                );
            }

            AnsiConsole.Write(table);
        }
        else
        {
            foreach (var process in list)
            {
                usedInputDevicesCount += process.GetDevices(AudioObjectPropertyScopeConstants.Input).Length;
                usedOutputDevicesCount += process.GetDevices(AudioObjectPropertyScopeConstants.Output).Length;
            }
        }

        return TestResult.Pass(
            $"Successfully found {list.Length} processes using the HAL.",
            new Dictionary<string, string>([
                new("processCount", list.Length.ToString()),
                new("usedInputDeviceCount", usedInputDevicesCount.ToString()),
                new("usedOutputDeviceCount", usedOutputDevicesCount.ToString())
            ])
        );
    }
}



