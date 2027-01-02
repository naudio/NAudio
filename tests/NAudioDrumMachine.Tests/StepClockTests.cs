using System;
using System.Collections.Generic;
using System.Linq;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class StepClockTests
{
    private const int SampleRate = 48000;

    [TestCase(1)]
    [TestCase(441)]
    [TestCase(480)]
    [TestCase(100000)]
    public void StepsAreEvenlySpacedWhateverTheBufferSize(int buffer)
    {
        var clock = new StepClock { Tempo = 120 }; // a step is 6000 frames
        var steps = Run(clock, 96000, buffer);
        Assert.That(steps, Is.EqualTo(Enumerable.Range(0, 16).Select(i => (i, i * 6000))));
    }

    [Test]
    public void DoesNotDriftAtAnAwkwardTempo()
    {
        var clock = new StepClock { Tempo = 97.3 };
        var steps = Run(clock, SampleRate * 600, 512);
        var framesPerStep = SampleRate * 60 / 97.3 / 4;
        Assert.That(steps, Has.Count.GreaterThan(3800));
        foreach (var (step, frame) in steps)
            Assert.That(frame, Is.EqualTo(step * framesPerStep).Within(1.001), $"step {step}");
    }

    [Test]
    public void SwingDelaysEverySecondStep()
    {
        var clock = new StepClock { Tempo = 120, Swing = 0.5 };
        var frames = Run(clock, 24000, 480).Select(s => s.Frame);
        Assert.That(frames, Is.EqualTo(new[] { 0, 9000, 12000, 21000 }));
    }

    [Test]
    public void ChangingTempoAndSwingNeverSkipsOrRepeatsAStep()
    {
        var random = new Random(1);
        var clock = new StepClock();
        var steps = Run(clock, SampleRate * 120, 480, () =>
        {
            clock.Tempo = 60 + random.NextDouble() * 180;
            clock.Swing = random.NextDouble() * 0.75;
        });
        Assert.That(steps, Has.Count.GreaterThan(1000));
        Assert.That(steps.Select(s => s.Step), Is.EqualTo(Enumerable.Range(0, steps.Count)));
        Assert.That(steps.Select(s => s.Frame), Is.Ordered);
    }

    [Test]
    public void StartsAgainAfterAnyNumberOfStepsWithTheSameOnesSwung()
    {
        var clock = new StepClock { Tempo = 120, Swing = 0.5, Length = 5 };
        var steps = Run(clock, 60000, 480);
        Assert.That(steps, Is.EqualTo(new[]
        {
            (0, 0), (1, 9000), (2, 12000), (3, 21000), (4, 24000), (0, 30000), (1, 39000), (2, 42000), (3, 51000), (4, 54000),
        }));
    }

    [Test]
    public void AChangeOfLengthAppliesFromTheNextStep()
    {
        var clock = new StepClock { Tempo = 120, Length = 16 };
        Assert.That(Run(clock, 60000, 480)[^1].Step, Is.EqualTo(9));
        clock.Length = 6; // already past the end
        Assert.That(Run(clock, 12000, 480).Select(s => s.Step), Is.EqualTo(new[] { 0, 1 }));
        clock.Length = 3;
        Assert.That(Run(clock, 12000, 480).Select(s => s.Step), Is.EqualTo(new[] { 2, 0 }));
        clock.Length = 1;
        Assert.That(Run(clock, 12000, 480).Select(s => s.Step), Is.EqualTo(new[] { 0, 0 }));
    }

    [Test]
    public void RestartGoesBackToTheFirstStep()
    {
        var clock = new StepClock();
        Run(clock, 20000, 480);
        clock.Restart();
        Assert.That(Run(clock, 480, 480), Is.EqualTo(new[] { (0, 0) }));
    }

    private static List<(int Step, int Frame)> Run(StepClock clock, int frames, int buffer, Action? beforeEach = null)
    {
        var result = new List<(int, int)>();
        for (var start = 0; start < frames; start += buffer)
        {
            beforeEach?.Invoke();
            var used = 0;
            var length = Math.Min(buffer, frames - start);
            while (clock.TryAdvance(length - used, SampleRate, out var offset, out var step))
            {
                used += offset;
                result.Add((step, start + used));
            }
        }
        return result;
    }
}
