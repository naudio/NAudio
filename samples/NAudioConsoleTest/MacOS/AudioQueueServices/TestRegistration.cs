
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.MacOS.AudioQueueServices.Tests;

namespace NAudioConsoleTest.MacOS.AudioQueueServices;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("MacOS-AudioQueue");
        SetCategoryMenuTitle("Audio Queue Services Tests (Audio Toolbox framework)");
        RegisterConsoleTest(new PlayAudioFileTest());
        RegisterConsoleTest(new PlaySineWaveTest());
        RegisterConsoleTest(new RecordAndPlaybackTest());
        RegisterConsoleTest(new RecorderRestartTest());
        RegisterConsoleTest(new RecordToWavFileTest());
    }
}