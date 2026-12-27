

using NAudioConsoleTest.Shared.Testing;

namespace NAudioConsoleTest.MacOS.AudioQueueServices;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("MacOS-AudioQueue");
        SetCategoryMenuTitle("Audio Queue Services Tests (Audio Toolbox framework)");
    }
}