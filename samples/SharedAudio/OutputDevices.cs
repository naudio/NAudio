using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace NAudioSamples.Shared;

/// <summary>Finds what there is to play through.</summary>
public static class OutputDevices
{
    public static OutputDevice Default { get; } = new(null, "Windows default");

    public static string GetName(OutputKind kind) => kind switch
    {
        OutputKind.Wasapi => "WASAPI",
        OutputKind.WasapiExclusive => "WASAPI exclusive",
        OutputKind.Asio => "ASIO",
        OutputKind.WaveOut => "WaveOut",
        _ => "DirectSound",
    };

    /// <summary>The devices that one kind of output can use. Each has the default one first, apart from ASIO, which has none.</summary>
    public static IReadOnlyList<OutputDevice> Get(OutputKind kind)
    {
        try
        {
            return kind switch
            {
                OutputKind.Asio => [.. AsioDevice.GetDriverNames().Select(n => new OutputDevice(n, n))],
                OutputKind.WaveOut => [Default, .. GetWaveOut()],
                OutputKind.DirectSound => [Default, .. DirectSoundOut.Devices.Where(d => d.Guid != Guid.Empty).Select(d => new OutputDevice(d.Guid.ToString(), d.Description))],
                _ => [Default, .. GetWasapi()],
            };
        }
        catch (Exception ex) when (ex is ExternalException or NAudio.MmException)
        {
            return kind == OutputKind.Asio ? [] : [Default];
        }
    }

    /// <summary>The number of a WaveOut device. They only have a name to know them by, as the numbers change.</summary>
    internal static int FindWaveOut(string? name)
    {
        if (name == null)
            return -1;
        for (var i = 0; i < WaveOut.DeviceCount; i++)
        {
            if (WaveOut.GetCapabilities(i).ProductName == name)
                return i;
        }
        throw new InvalidOperationException($"{name} isn't there any more.");
    }

    private static IEnumerable<OutputDevice> GetWaveOut() =>
        Enumerable.Range(0, WaveOut.DeviceCount).Select(i => WaveOut.GetCapabilities(i).ProductName).Select(n => new OutputDevice(n, n));

    private static List<OutputDevice> GetWasapi()
    {
        using var enumerator = new MMDeviceEnumerator();
        var found = new List<OutputDevice>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
                found.Add(new OutputDevice(device.ID, device.FriendlyName));
        }
        return found;
    }
}
