
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.SoundFile.Tests;

namespace NAudioConsoleTest.SoundFile;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("SoundFile");
        SetCategoryMenuTitle("Sound File (libsndfile)");
        RegisterConsoleTest(new PlayFileTest());
        RegisterConsoleTest(new RoundTripTest());
        RegisterConsoleTest(new ShowCapabilitiesTest());
        RegisterConsoleTest(new StreamRoundTripTest());
        RegisterConsoleTest(new TranscodeTest());
    }
}