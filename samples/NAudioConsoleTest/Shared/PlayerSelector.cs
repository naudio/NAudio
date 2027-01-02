
using System.Runtime.InteropServices;

using NAudio.Wave;
using NAudio.Wave.Alsa;

namespace NAudioConsoleTest.Shared;

/// <summary>
/// Provides access to different playback backends for cross-platform tests.
/// </summary>
public static class PlayerSelector
{
    /// <summary>
    /// Creates a wave player for the currently running OS. <br />
    /// The player is created on the default playback device.
    /// </summary>
    /// <returns>The created wave player.</returns>
    /// <exception cref="NotSupportedException">The currently running OS does not have a way for playback.</exception>
    public static IWavePlayer CreatePlayer()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return new WasapiPlayerBuilder().Build();
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return new AlsaOut();
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return new AudioQueuePlayerBuilder().Build();
        }
        else
        {
            throw new NotSupportedException("No valid and usable platform was found!");
        }
    }
}