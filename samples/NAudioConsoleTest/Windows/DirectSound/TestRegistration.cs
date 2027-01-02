
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.Windows.DirectSound.Tests;

namespace NAudioConsoleTest.Windows.DirectSound;

/// <summary>
/// Tests for the DirectSound wrappers in NAudio.
/// </summary>
public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("DirectSound");
        SetCategoryMenuTitle("Direct Sound (Legacy API)");
        RegisterConsoleTest(new ListDevicesTest());
        RegisterConsoleTest(new PlayToneTest());
    }
}