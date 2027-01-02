
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.Windows.MediaFoundation.Tests;

namespace NAudioConsoleTest.Windows.MediaFoundation;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("MediaFoundation");
        SetCategoryMenuTitle("Media Foundation");
        RegisterConsoleTest(new EncodeToAacTest());
        RegisterConsoleTest(new EncodeToFlacTest());
        RegisterConsoleTest(new EncodeToMp3Test());
        RegisterConsoleTest(new EncodeToWmaTest());
        RegisterConsoleTest(new EnumerateTransformsTest());
        RegisterConsoleTest(new ReadAudioFileTest());
        RegisterConsoleTest(new ReadFromStreamTest());
        RegisterConsoleTest(new ReadImmediateRepositionTest());
        RegisterConsoleTest(new ResampleFileTest());
        RegisterConsoleTest(new RoundTripTest());
    }
}