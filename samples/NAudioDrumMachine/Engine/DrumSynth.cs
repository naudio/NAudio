using System;
using NAudio.Dsp;

namespace NAudioDrumMachine.Engine;

/// <summary>
/// Makes the sounds of the built-in kit, in the style of classic analog drum machines, so that
/// the sample doesn't need any recordings. Each is made of a few simple parts: a tone whose
/// pitch falls quickly for drums, filtered noise, and clashing square waves for metal.
/// </summary>
public static class DrumSynth
{
    private const int SampleRate = 48000;

    // The oscillator tunings of the Roland TR-808's cymbals and cowbell.
    private static readonly double[] MetalHz = [205.3, 304.4, 369.6, 522.7, 540, 800];

    public static DrumSound Kick() => Make("Kick", 0.7, 0.95, output =>
    {
        AddDrum(output, startHz: 190, endHz: 48, bend: 0.035, decay: 0.5, level: 1.6);
        AddNoise(output, lowHz: 1500, highHz: 6000, decay: 0.012, level: 0.4, seed: 1);
        for (var i = 0; i < output.Length; i++)
            output[i] = MathF.Tanh(output[i]);
    });

    public static DrumSound Snare() => Make("Snare", 0.4, 0.75, output =>
    {
        AddDrum(output, startHz: 260, endHz: 182, bend: 0.02, decay: 0.17, level: 0.7);
        AddDrum(output, startHz: 420, endHz: 331, bend: 0.02, decay: 0.1, level: 0.4);
        AddNoise(output, lowHz: 1200, highHz: 9000, decay: 0.26, level: 0.9, seed: 2);
    });

    public static DrumSound TightSnare() => Make("Tight Snare", 0.25, 0.75, output =>
    {
        AddDrum(output, startHz: 380, endHz: 235, bend: 0.015, decay: 0.1, level: 0.8);
        AddNoise(output, lowHz: 2500, highHz: 12000, decay: 0.12, level: 0.9, seed: 3);
    });

    public static DrumSound Rim() => Make("Rim", 0.08, 0.6, output =>
    {
        AddDrum(output, startHz: 1720, endHz: 1700, bend: 0.01, decay: 0.03, level: 1);
        AddDrum(output, startHz: 500, endHz: 480, bend: 0.01, decay: 0.035, level: 0.7);
    });

    public static DrumSound Clap() => Make("Clap", 0.45, 0.7, output =>
    {
        // Several hands, not quite together, and then the room.
        for (var hand = 0; hand < 3; hand++)
            AddNoise(output[(int)(hand * 0.011 * SampleRate)..], lowHz: 800, highHz: 2600, decay: 0.014, level: 1, seed: 4 + hand);
        AddNoise(output[(int)(0.033 * SampleRate)..], lowHz: 800, highHz: 2600, decay: 0.26, level: 0.8, seed: 8);
    });

    public static DrumSound ClosedHat() => Make("Closed Hat", 0.12, 0.4, output => AddMetal(output, lowHz: 7000, decay: 0.07));

    public static DrumSound PedalHat() => Make("Pedal Hat", 0.2, 0.35, output => AddMetal(output, lowHz: 6000, decay: 0.13));

    public static DrumSound OpenHat() => Make("Open Hat", 0.8, 0.4, output => AddMetal(output, lowHz: 7000, decay: 0.65));

    public static DrumSound Tom(string name, double hz) => Make(name, 0.6, 0.75, output =>
    {
        AddDrum(output, startHz: hz * 1.7, endHz: hz, bend: 0.05, decay: 0.45, level: 1);
        AddNoise(output, lowHz: 400, highHz: 3000, decay: 0.03, level: 0.15, seed: 9);
    });

    public static DrumSound Conga() => Make("Conga", 0.35, 0.6, output =>
    {
        AddDrum(output, startHz: 390, endHz: 330, bend: 0.012, decay: 0.24, level: 1);
        AddNoise(output, lowHz: 1000, highHz: 4000, decay: 0.01, level: 0.3, seed: 10);
    });

    public static DrumSound Cowbell() => Make("Cowbell", 0.4, 0.45, output =>
    {
        for (var i = 0; i < output.Length; i++)
        {
            var t = (double)i / SampleRate;
            // A hard strike, then a longer ring.
            var level = 0.7 * Decay(t, 0.05) + 0.3 * Decay(t, 0.4);
            output[i] = (float)((Square(t * 540) + Square(t * 800)) * level);
        }
        Filter(output, BiQuadFilter.BandPassFilterConstantPeakGain(SampleRate, 1000, 0.8f));
    });

    public static DrumSound Shaker() => Make("Shaker", 0.16, 0.35, output =>
    {
        AddNoise(output, lowHz: 5000, highHz: 13000, decay: 0.12, level: 1, seed: 11);
        var attack = (int)(0.025 * SampleRate);
        for (var i = 0; i < attack; i++)
            output[i] *= (float)i / attack;
    });

    public static DrumSound Crash() => Make("Crash", 2.4, 0.5, output =>
    {
        AddMetal(output, lowHz: 3500, decay: 2);
        AddNoise(output, lowHz: 3000, highHz: 14000, decay: 1.6, level: 0.5, seed: 12);
    });

    public static DrumSound Ride() => Make("Ride", 1.8, 0.4, output =>
    {
        AddMetal(output, lowHz: 5500, decay: 1.6);
        AddDrum(output, startHz: 3150, endHz: 3140, bend: 0.01, decay: 0.3, level: 0.25);
    });

    private delegate void Recipe(Span<float> output);

    private static DrumSound Make(string name, double seconds, double peak, Recipe recipe)
    {
        var output = new float[(int)(seconds * SampleRate)];
        recipe(output);
        var highest = 0f;
        foreach (var x in output)
            highest = MathF.Max(highest, MathF.Abs(x));
        for (var i = 0; i < output.Length; i++)
            output[i] *= (float)(peak / highest);
        return DrumSound.FromSamples(name, SampleRate, output);
    }

    /// <summary>A sine wave that falls from one pitch to another, like a struck drum skin.</summary>
    private static void AddDrum(Span<float> output, double startHz, double endHz, double bend, double decay, double level)
    {
        var phase = 0.0;
        for (var i = 0; i < output.Length; i++)
        {
            var t = (double)i / SampleRate;
            output[i] += (float)(Math.Sin(2 * Math.PI * phase) * Decay(t, decay) * level);
            phase += (endHz + (startHz - endHz) * Math.Exp(-t / bend)) / SampleRate;
        }
    }

    private static void AddNoise(Span<float> output, float lowHz, float highHz, double decay, double level, int seed)
    {
        // Seeded, so that the kit is the same every time.
        var random = new Random(seed);
        var highPass = BiQuadFilter.HighPassFilter(SampleRate, lowHz, 0.707f);
        var lowPass = BiQuadFilter.LowPassFilter(SampleRate, highHz, 0.707f);
        for (var i = 0; i < output.Length; i++)
        {
            var noise = lowPass.Transform(highPass.Transform(random.NextSingle() * 2 - 1));
            output[i] += (float)(noise * Decay((double)i / SampleRate, decay) * level);
        }
    }

    private static void AddMetal(Span<float> output, float lowHz, double decay)
    {
        var first = BiQuadFilter.HighPassFilter(SampleRate, lowHz, 0.707f);
        var second = BiQuadFilter.HighPassFilter(SampleRate, lowHz, 0.707f);
        for (var i = 0; i < output.Length; i++)
        {
            var t = (double)i / SampleRate;
            var sum = 0.0;
            foreach (var hz in MetalHz)
                sum += Square(t * hz * 1.6);
            output[i] += (float)(second.Transform(first.Transform((float)sum)) * Decay(t, decay));
        }
    }

    private static void Filter(Span<float> output, BiQuadFilter filter)
    {
        foreach (ref var x in output)
            x = filter.Transform(x);
    }

    /// <summary>Falls by 60 dB in the given time.</summary>
    private static double Decay(double t, double seconds) => Math.Exp(-6.908 * t / seconds);

    private static double Square(double cycles) => cycles - Math.Floor(cycles) < 0.5 ? 1 : -1;
}
