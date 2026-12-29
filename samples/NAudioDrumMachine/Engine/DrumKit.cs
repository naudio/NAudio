using System.Collections.Generic;

namespace NAudioDrumMachine.Engine;

/// <summary>The kit and pattern that the drum machine starts with.</summary>
public static class DrumKit
{
    /// <summary>The note of pad 1. The rest follow on from it.</summary>
    public const int FirstNote = 36;

    private const int HatGroup = 1;

    /// <summary>
    /// The main drums are on the notes that General MIDI gives them, so most pads and keyboards
    /// play the right ones.
    /// </summary>
    public static IReadOnlyList<DrumPad> CreatePads() =>
    [
        new(1, 36, DrumSynth.Kick()),
        new(2, 37, DrumSynth.Rim(), delaySend: 0.3f),
        new(3, 38, DrumSynth.Snare(), reverbSend: 0.2f),
        new(4, 39, DrumSynth.Clap(), reverbSend: 0.35f),
        new(5, 40, DrumSynth.TightSnare(), reverbSend: 0.15f),
        new(6, 41, DrumSynth.Tom("Low Tom", 82)),
        new(7, 42, DrumSynth.ClosedHat(), HatGroup),
        new(8, 43, DrumSynth.Tom("Mid Tom", 112)),
        new(9, 44, DrumSynth.PedalHat(), HatGroup),
        new(10, 45, DrumSynth.Tom("High Tom", 155)),
        new(11, 46, DrumSynth.OpenHat(), HatGroup),
        new(12, 47, DrumSynth.Cowbell()),
        new(13, 48, DrumSynth.Conga(), reverbSend: 0.15f, delaySend: 0.3f),
        new(14, 49, DrumSynth.Crash()),
        new(15, 50, DrumSynth.Shaker()),
        new(16, 51, DrumSynth.Ride()),
    ];

    public static void LoadDemoPattern(DrumPattern pattern)
    {
        pattern.Clear();
        pattern.SetRow(0, "X..x..x...x.....");
        pattern.SetRow(2, "....X.......X..x");
        pattern.SetRow(3, "............x...");
        pattern.SetRow(6, "X.x.X.x.X.x.X...");
        pattern.SetRow(10, "..............x.");
        pattern.SetRow(12, "...x......x.....");
        pattern.SetRow(14, "x.xxx.xxx.xxx.xx");
    }
}
