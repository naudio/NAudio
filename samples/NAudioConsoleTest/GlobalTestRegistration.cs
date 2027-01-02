
using System.Runtime.InteropServices;
using NAudioConsoleTest.Shared.Testing;

namespace NAudioConsoleTest;

/// <summary>
/// Single hand-maintained list of every <see cref="TestRegister"/> registered with <see cref="TestRegistry"/>.
/// </summary>
internal static class TestRegistration
{
    public static void RegisterAll()
    {
        // Cross-platform tests
        TestRegistry.Register(new Dsp.TestRegistration());
        // The VST 3 wrappers are not yet cross-platform (they miss the macOS and the Linux plugin initialzation code)
        // but they are.
        TestRegistry.Register(new Vst3.TestRegistration());
        TestRegistry.Register(new SoundFile.TestRegistration());

        // Windows tests
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            TestRegistry.Register(new Windows.Asio.TestRegistration());
            TestRegistry.Register(new Windows.DirectSound.TestRegistration());
            TestRegistry.Register(new Windows.Dmo.TestRegistration());
            TestRegistry.Register(new Windows.MediaFoundation.TestRegistration());
            TestRegistry.Register(new Windows.Wasapi.TestRegistration());
            TestRegistry.Register(new Windows.WinMM.TestRegistration());
        }

        // macOS tests
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            TestRegistry.Register(new MacOS.CoreAudio.TestRegistration());
            TestRegistry.Register(new MacOS.AudioQueueServices.TestRegistration());
            TestRegistry.Register(new MacOS.AudioConverterServices.TestRegistration());
            TestRegistry.Register(new MacOS.ExtendedAudioFileServices.TestRegistration());
        }
    }
}
