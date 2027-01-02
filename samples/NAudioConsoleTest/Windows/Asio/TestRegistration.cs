
using NAudioConsoleTest.Shared.Testing;

using NAudioConsoleTest.Windows.Asio.Tests;

namespace NAudioConsoleTest.Windows.Asio;

/// <summary>
/// Tests for the ASIO API in NAudio.
/// </summary>
public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("Asio");
        SetCategoryMenuTitle("ASIO (AsioDevice — NAudio 3)");
        RegisterConsoleTest(new AsioDisposeFromStoppedHandlerTest());
        RegisterConsoleTest(new AsioDuplexPassthroughTest());
        RegisterConsoleTest(new AsioLegacyDuplexPassthroughTest());
        RegisterConsoleTest(new AsioListDriversTest());
        RegisterConsoleTest(new AsioPlayAudioFileTest());
        RegisterConsoleTest(new AsioPlayShortTestToneTest());
        RegisterConsoleTest(new AsioRecordToWavTest());
        RegisterConsoleTest(new AsioReinitializeRoundTripTest());
        RegisterConsoleTest(new AsioShowCapabilitiesTest());
        RegisterConsoleTest(new AsioShowChannelLevelsTest());
        RegisterConsoleTest(new AsioStopFromCallbackGuardTest());
        RegisterConsoleTest(new AsioValidateSamplePositionTest());
    }
}