using System.Runtime.InteropServices;

namespace NAudioMediaPlayer;

/// <summary>Stops the screen from switching off because nobody has touched anything for a while.</summary>
internal static class ScreenPower
{
    private const uint Continuous = 0x80000000;
    private const uint DisplayRequired = 2;

    /// <summary>This lasts until it is changed, or the thread that called it ends.</summary>
    public static void KeepOn(bool isOn) => SetThreadExecutionState(isOn ? Continuous | DisplayRequired : Continuous);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint state);
}
