
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.Windows.WinMM.Tests;

namespace NAudioConsoleTest.Windows.WinMM;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("WinMm");
        SetCategoryMenuTitle("Windows Multimedia API (Legacy)");
        RegisterConsoleTest(new ConvertWithProviderTest());
        RegisterConsoleTest(new ConvertWithStreamTest());
        RegisterConsoleTest(new DecodeMp3Test());
        RegisterConsoleTest(new MidiOutSysexTest());
        RegisterConsoleTest(new PlayFileTest());
        RegisterConsoleTest(new RecordToFileTest());
    }
}