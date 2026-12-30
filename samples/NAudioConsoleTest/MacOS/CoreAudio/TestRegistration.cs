
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.MacOS.CoreAudio.Tests;

namespace NAudioConsoleTest.MacOS.CoreAudio;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("MacOS-CoreAudio");
        SetCategoryMenuTitle("Core Audio framework Tests");
        RegisterConsoleTest(new ListDevicesTest());
        RegisterConsoleTest(new ListAudioClockDevicesTest());
        RegisterConsoleTest(new ListHALProcessesTest());
        RegisterConsoleTest(new WatchHALEventsTest());
    }
}