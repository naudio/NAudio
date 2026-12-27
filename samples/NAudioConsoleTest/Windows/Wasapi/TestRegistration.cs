
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.Windows.Wasapi.Tests;

namespace NAudioConsoleTest.Windows.Wasapi;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("Wasapi");
        SetCategoryMenuTitle("Windows Audio Session API");
        RegisterConsoleTest(new DeviceNotificationWatcherTest());
        RegisterConsoleTest(new ExclusiveChannelMaskDeepDiveTest());
        RegisterConsoleTest(new ExclusiveDetailedScanTest());
        RegisterConsoleTest(new FindBestExclusiveFormatTest());
        RegisterConsoleTest(new ListDevicesTest());
        RegisterConsoleTest(new LoopbackCaptureTest());
        RegisterConsoleTest(new PlayFileTest());
        RegisterConsoleTest(new PlaySineWaveTest());
        RegisterConsoleTest(new ProcessLoopbackTest());
        RegisterConsoleTest(new RecordAndPlaybackTest());
        RegisterConsoleTest(new RecorderRestartTest());
        RegisterConsoleTest(new RecordToWavFileTest());
        RegisterConsoleTest(new VolumeCallbackStressTest());
    }
}