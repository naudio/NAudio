using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Sequencing;
using NUnit.Framework;

namespace NAudio.Core.Tests.Sequencing;

/// <summary>Changing the swing while a pattern plays must not lose events or repeat them.</summary>
[TestFixture]
[Category("UnitTest")]
public class LiveSwingTests
{
    private const int SampleRate = 48000;
    private const int FramesPerStep = 6000; // at 120 BPM
    private static readonly long Step = MusicalTime.TicksPerDivision(16);

    [TestCase(64, null)]
    [TestCase(480, null)]
    [TestCase(7000, null)]
    [TestCase(480, 16.0)]
    [TestCase(480, 3.0)]
    [TestCase(480, 1.0)]
    [TestCase(480, 2.5)]
    [TestCase(480, 1.5)]
    public void Constant_Swing_Changes_Fire_Every_Step_Exactly_Once(int bufferFrames, double? loopSteps)
    {
        var random = new Random(1);
        AssertEveryStepFiresOnce(bufferFrames, loopSteps, swing => swing.Amount = random.NextDouble() * 0.95);
    }

    [Test]
    public void Changing_The_Grid_Fires_Every_Step_Exactly_Once()
    {
        var random = new Random(1);
        AssertEveryStepFiresOnce(480, null, swing => swing.GridTicks = Step * random.Next(1, 3));
    }

    [Test]
    public void An_Event_Swung_Past_The_End_Of_A_Loop_Still_Fires()
    {
        // The second step is delayed from 1 to 1.75, and the loop goes round at 1.5.
        var fired = Play(new SwingTransform(Step, 0.75), 480, 1.5, 2 * FramesPerStep);
        Assert.That(fired.Select(f => f.Frame), Is.EqualTo(new[] { 0, 1.5 * FramesPerStep, 1.75 * FramesPerStep }));
    }

    [TestCase(1000)] // during an even step
    [TestCase(FramesPerStep + 1000)] // while the hit after it is waiting
    public void A_Change_Takes_Effect_Within_A_Step(int changeAtFrame)
    {
        var swing = new SwingTransform(Step, 0.5);
        var fired = Play(swing, 480, null, 8 * FramesPerStep, frame =>
        {
            if (frame >= changeAtFrame)
                swing.Amount = 0.25;
        });
        var expected = changeAtFrame < FramesPerStep ? 0.25 : 0.5;
        Assert.That(swing.Amount, Is.EqualTo(0.25));
        Assert.That(fired[1].Frame, Is.EqualTo((1 + expected) * FramesPerStep));
        Assert.That(fired[3].Frame, Is.EqualTo(3.25 * FramesPerStep));
    }

    [Test]
    public void A_Change_While_Stopped_Applies_From_The_Start()
    {
        var swing = new SwingTransform(Step, 0.5);
        Play(swing, 480, null, FramesPerStep + 1000);
        swing.Amount = 0.25;
        Assert.That(Play(swing, 480, null, 2 * FramesPerStep)[1].Frame, Is.EqualTo(1.25 * FramesPerStep));
    }

    private static void AssertEveryStepFiresOnce(int bufferFrames, double? loopSteps, Action<SwingTransform> change)
    {
        const int Steps = 800;
        var swing = new SwingTransform(Step, 0.2);
        var fired = Play(swing, bufferFrames, loopSteps, Steps * FramesPerStep, _ => change(swing));

        // The nominal frame of every event, however many times round the loop it is.
        var expected = new List<int>();
        for (var pass = 0; pass * (loopSteps ?? Steps) < Steps; pass++)
        {
            for (var step = 0; step < (loopSteps ?? Steps); step++)
                expected.Add((int)((pass * (loopSteps ?? Steps) + step) * FramesPerStep));
        }
        // The last few may be swung past the end.
        var end = (Steps - 4) * FramesPerStep;
        Assert.That(fired.Select(f => f.Nominal).Where(f => f < end).Order(), Is.EqualTo(expected.Where(f => f < end)));
    }

    private static List<(int Nominal, int Frame)> Play(SwingTransform swing, int bufferFrames, double? loopSteps,
        int totalFrames, Action<int> beforeEach = null)
    {
        var loop = loopSteps is { } steps ? new LoopRegion(0, (long)(steps * Step)) : (LoopRegion?)null;
        var timeline = new EventTimeline<int>();
        for (var i = 0; i < (loopSteps ?? 800); i++)
            timeline.Add(i * Step, i);
        var tempoMap = new StaticTempoMap(120);
        var fired = new List<(int, int)>();
        for (var start = 0; start < totalFrames; start += bufferFrames)
        {
            beforeEach?.Invoke(start);
            EventBufferQuery.Query(timeline, tempoMap, swing, loop, start, start + bufferFrames, SampleRate, (e, offset) =>
            {
                // The tick includes the loop's passes and the swing, which is less than a step.
                var length = loop?.LengthTicks ?? long.MaxValue;
                var pass = (e.Tick - e.Payload * Step) / length;
                var nominal = e.Payload * Step + pass * (loop?.LengthTicks ?? 0);
                fired.Add(((int)(nominal * FramesPerStep / Step), start + offset));
            });
        }
        return fired;
    }
}
