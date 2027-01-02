
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.MacOS.ExtendedAudioFileServices.Tests;

namespace NAudioConsoleTest.MacOS.ExtendedAudioFileServices;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("MacOS-ExtAudioFile");
        SetCategoryMenuTitle("Extended Audio File Services Tests (Audio Toolbox framework)");
        RegisterConsoleTest(new ReadAudioFileTest());
        RegisterConsoleTest(new ReadFromStreamTest());
        RegisterConsoleTest(new EncodeAFileTest());
    }
}