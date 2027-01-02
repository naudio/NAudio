
using NAudioConsoleTest.Dsp.Tests;
using NAudioConsoleTest.Shared.Testing;

namespace NAudioConsoleTest.Dsp;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("Dsp");
        SetCategoryMenuTitle("DSP");
        RegisterConsoleTest(new GenerateTestSignalTest());
        RegisterConsoleTest(new WdlResampleFileTest());
    }
}