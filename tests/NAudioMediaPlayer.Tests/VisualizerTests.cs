using System;
using System.Collections.Generic;
using System.Linq;
using NAudioMediaPlayer.Engine.Visuals;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
public class VisualizerTests
{
    private const double Frame = 1 / 60.0;

    private static IEnumerable<string> Names => Visualizer.MakeAll().Select(v => v.Name);

    [TestCaseSource(nameof(Names))]
    public void EveryVisualShowsMusicAndRestsInSilence(string name)
    {
        var visualizer = Make(name);
        var pictures = Enumerable.Range(0, 120).Select(i => visualizer.Draw(MakeMusic(i), Frame, 160, 90).ToArray()).ToArray();
        Assert.That(pictures[^1].Count(p => p != 0), Is.GreaterThan(160 * 90 / 100), "something to see");
        Assert.That(pictures[^1], Is.Not.EqualTo(pictures[^2]), "it moves");
        var silence = new float[VisualAudio.SampleCount];
        for (var i = 0; i < 600; i++)
            visualizer.Draw(silence, Frame, 160, 90);
        Assert.That(visualizer.Draw(silence, Frame, 160, 90), Is.All.Zero, "black in the end");
    }

    [TestCaseSource(nameof(Names))]
    public void NothingFlashes(string name)
    {
        // Flashing can make some people ill, so the whole picture mustn't change brightness quickly.
        var visualizer = Make(name);
        var last = 0.0;
        for (var i = 0; i < 300; i++)
        {
            var brightness = visualizer.Draw(MakeMusic(i), Frame, 160, 90).Average(GetBrightness);
            if (i > 0)
                Assert.That(brightness, Is.EqualTo(last).Within(0.05), $"picture {i}");
            last = brightness;
        }
    }

    [TestCaseSource(nameof(Names))]
    public void AnySizeWorks(string name)
    {
        var visualizer = Make(name);
        foreach (var (width, height) in new[] { (16, 16), (300, 16), (16, 300), (161, 91) })
        {
            for (var i = 0; i < 5; i++)
                Assert.That(visualizer.Draw(MakeMusic(i), 0.1, width, height), Has.Length.EqualTo(width * height));
        }
    }

    [Test]
    public void BeatsFollowTheDrumButNotTooFast()
    {
        Assert.That(CountBeats(0.5), Is.InRange(18, 21), "two a second");
        Assert.That(CountBeats(0.15), Is.LessThan(30), "a very fast drum");
        Assert.That(CountBeats(1000), Is.LessThanOrEqualTo(1), "no drum");
    }

    [Test]
    public void ChangingVisualFades()
    {
        var visualizer = Make("Plasma");
        for (var i = 0; i < 120; i++)
            visualizer.Draw(MakeMusic(i), Frame, 160, 90);
        var before = visualizer.Draw(MakeMusic(120), Frame, 160, 90).Average(GetBrightness);
        visualizer.Current = Visualizer.MakeAll().First(v => v.Name == "Oscilloscope");
        var after = visualizer.Draw(MakeMusic(121), Frame, 160, 90).Average(GetBrightness);
        Assert.That(after, Is.EqualTo(before).Within(0.05));
        for (var i = 0; i < 70; i++)
            visualizer.Draw(MakeMusic(122 + i), Frame, 160, 90);
        Assert.That(visualizer.Draw(MakeMusic(192), Frame, 160, 90).Average(GetBrightness), Is.LessThan(before * 0.6));
    }

    private static Visualizer Make(string name) => new(TestAudio.Rate) { Current = Visualizer.MakeAll().First(v => v.Name == name) };

    private static int CountBeats(double drumSeconds)
    {
        var audio = new VisualAudio(TestAudio.Rate);
        var beats = 0;
        for (var i = 0; i < 600; i++)
        {
            var before = audio.Beat;
            audio.Update(MakeMusic(i, drumSeconds), Frame);
            if (audio.Beat > before)
                beats++;
        }
        return beats;
    }

    /// <summary>What was playing up to a frame: a chord, with a drum twice a second.</summary>
    private static float[] MakeMusic(int frame, double drumSeconds = 0.5)
    {
        var audio = new float[VisualAudio.SampleCount];
        for (var i = 0; i < audio.Length / 2; i++)
        {
            var time = 1 + frame * Frame + (double)(i - audio.Length / 2) / TestAudio.Rate;
            var sinceDrum = time % drumSeconds;
            var drum = 0.6 * Math.Exp(-12 * sinceDrum) * Math.Sin(2 * Math.PI * 60 * sinceDrum);
            audio[i * 2] = (float)(drum + 0.1 * Math.Sin(2 * Math.PI * 440 * time) + 0.05 * Math.Sin(2 * Math.PI * 3000 * time));
            audio[i * 2 + 1] = (float)(drum + 0.1 * Math.Sin(2 * Math.PI * 660 * time));
        }
        return audio;
    }

    private static double GetBrightness(uint color) => ((color >> 16 & 0xFF) * 0.3 + (color >> 8 & 0xFF) * 0.59 + (color & 0xFF) * 0.11) / 255;
}
