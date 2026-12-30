using System.Linq;
using System.Threading;
using NAudio.Vst3;
using NAudio.Vst3.Interop;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Vst3;

/// <summary>Hosts a fake plug-in, to check what the host tells it and what it makes of the replies.</summary>
[TestFixture]
public class Vst3PluginHostingTests
{
    private const int Rate = 48000;
    private const int Block = 480;

    private static readonly Vst3ClassInfo EffectClass = new("00112233445566778899AABBCCDDEEFF", Vst3ClassInfo.AudioModuleCategory, "Fake", "", "", "", "Fx");

    [Test]
    public void AnEffectGetsAContextOnlyOnceTheHostHasSetOne()
    {
        var fake = new FakeVst3Plugin();
        using var plugin = new Vst3Plugin(fake, EffectClass, Rate, Block);
        Play(plugin);
        plugin.SetMusicalContext(new Vst3MusicalContext(true, 72000, 3, 2, 90, 3, 4));
        Play(plugin);
        plugin.ClearMusicalContext();
        Play(plugin);

        Assert.That(fake.Contexts, Has.Count.EqualTo(3));
        Assert.That((fake.Contexts[0], fake.Contexts[2]), Is.EqualTo(((ProcessContext?)null, (ProcessContext?)null)));
        var context = fake.Contexts[1]!.Value;
        Assert.That((context.Tempo, context.TimeSigNumerator, context.ProjectTimeSamples, context.ProjectTimeMusic, context.BarPositionMusic, context.SampleRate),
            Is.EqualTo((90.0, 3, 72000L, 3.0, 2.0, (double)Rate)));
        Assert.That(context.State & 2, Is.EqualTo(2), "playing");
    }

    [TestCase(false, ProcessMode.Offline)]
    [TestCase(true, ProcessMode.Realtime)]
    public void ThePluginIsToldWhetherTheAudioIsLive(bool isRealtime, object expected)
    {
        var fake = new FakeVst3Plugin();
        using var plugin = new Vst3Plugin(fake, EffectClass, Rate, Block, isRealtime);
        Play(plugin);
        Assert.That((fake.SetupMode, fake.BlockMode), Is.EqualTo(((ProcessMode)expected, (ProcessMode)expected)));
    }

    [Test]
    public void ChangesMadeInThePluginAreReported()
    {
        var fake = new FakeVst3Plugin();
        using var plugin = new Vst3Plugin(fake, EffectClass, Rate, Block);
        var changes = 0;
        plugin.StateChanged += (_, _) => changes++;
        fake.Handler.PerformEdit(0, 0.5);
        Assert.That(changes, Is.EqualTo(1), "a control");
        fake.Handler.RestartComponent((int)RestartFlags.ParamValuesChanged);
        Assert.That(changes, Is.EqualTo(2), "a preset");
        fake.Handler.RestartComponent((int)RestartFlags.LatencyChanged);
        ((IComponentHandler2)fake.Handler).SetDirty(0);
        Assert.That(changes, Is.EqualTo(2), "nothing that is saved");
        ((IComponentHandler2)fake.Handler).SetDirty(1);
        Assert.That(changes, Is.EqualTo(3), "marked as changed");
    }

    [Test]
    public void AnEditWhileTheAudioIsStoppedIsHeardSoonAfterItStarts()
    {
        var fake = new FakeVst3Plugin();
        using var plugin = new Vst3Plugin(fake, EffectClass, Rate, Block);
        Assert.That(Play(plugin), Is.EqualTo(1f));
        Thread.Sleep(300); // 30 blocks
        fake.Handler.PerformEdit(0, 0.25);
        Play(plugin);
        Assert.That(Play(plugin), Is.EqualTo(0.25f));
    }

    private static float Play(Vst3Plugin plugin)
    {
        var output = new float[Block * 2];
        plugin.Process(Enumerable.Repeat(1f, Block * 2).ToArray(), output, Block);
        return output[^1];
    }
}
