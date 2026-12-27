
using NAudioConsoleTest.Shared.Testing;
using NAudioConsoleTest.Windows.Dmo.Tests;

namespace NAudioConsoleTest.Windows.Dmo;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("Dmo");
        SetCategoryMenuTitle("DirectX Media Objects Tests (Legacy API)");
        RegisterConsoleTest(new DecodeMp3Test());
        RegisterConsoleTest(new EchoEffectTest());
        RegisterConsoleTest(new ResampleFileTest());
    }
}