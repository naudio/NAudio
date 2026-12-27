
using NAudioConsoleTest.Vst3.Tests;
using NAudioConsoleTest.Shared.Testing;

namespace NAudioConsoleTest.Vst3;

public sealed class TestRegistration : TestRegister
{
    protected override void Setup()
    {
        SetCategoryId("Vst3");
        SetCategoryMenuTitle("VST 3");
        RegisterConsoleTest(new ListPluginsTest());
        RegisterConsoleTest(new ListProgramsTest());
        RegisterConsoleTest(new ParamSweepTest());
        RegisterConsoleTest(new RenderInstrumentTest());
        RegisterConsoleTest(new RenderEffectTest());
        RegisterConsoleTest(new RenderMidiFileTest());
        RegisterConsoleTest(new SelfRoundtripTest());
        RegisterConsoleTest(new ShowEditorTest());
        RegisterConsoleTest(new StateRoundtripTest());

#if WINDOWS
        RegisterConsoleTest(new LiveSynthTest());
#endif
    }
}