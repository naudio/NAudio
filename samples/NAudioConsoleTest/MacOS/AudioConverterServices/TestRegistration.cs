
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.MacOS.AudioConverterServices.Tests;

namespace NAudioConsoleTest.MacOS.AudioConverterServices;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("MacOS-AudioConverter");
        SetCategoryMenuTitle("Audio Converter Services Tests (Audio Toolbox framework)");
        RegisterConsoleTest(new ResampleFileTest());
    }
}