using System;
using System.IO;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A reverb made from a recording of a real one's response to a click. It sounds just like
/// the original at one setting, so the controls work on what goes in and what comes out.
/// </summary>
public sealed class RecordedReverbEffect : AudioEffect
{
    private const float RecordingHighCutHz = 11000f;

    // The reverb is quiet compared with the guitar for its first few milliseconds anyway,
    // so larger blocks than a speaker cabinet uses are fine, and much cheaper.
    private readonly CabinetEffect reverb = new() { MonoInput = true, PartitionSize = 256 };
    private DelayLine[] preDelays = [];
    private float[] tone = [];

    public RecordedReverbEffect(string path)
    {
        var (channels, sampleRate) = Load(path);
        reverb.SetImpulseResponse(channels, sampleRate);
    }

    /// <summary>How hard the input is driven, from 0 (clean) to 1. The level stays much the same.</summary>
    public float Dwell { get; set; }

    /// <summary>Time before the reverb starts, up to 100 ms.</summary>
    public float PreDelayMs { get; set; }

    /// <summary>Treble in the reverb, from 0 (dark) to 1.</summary>
    public float Tone { get; set; } = 0.6f;

    protected override void OnConfigure(WaveFormat format)
    {
        reverb.Configure(format);
        tone = new float[format.Channels];
        preDelays = new DelayLine[format.Channels];
        for (var i = 0; i < preDelays.Length; i++)
            preDelays[i] = new DelayLine(format.SampleRate / 10 + 2);
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        var channels = Channels;
        var drive = 1f + 14f * Dwell;
        var makeUp = MathF.Pow(drive, -0.8f);
        var delay = 1f + Math.Clamp(PreDelayMs, 0f, 100f) * SampleRate / 1000f;
        for (var i = 0; i + channels <= buffer.Length; i += channels)
        {
            for (var ch = 0; ch < channels; ch++)
            {
                preDelays[ch].Write(buffer[i + ch]);
                var x = preDelays[ch].Read(delay);
                buffer[i + ch] = Dwell > 0f ? MathF.Tanh(x * drive) * makeUp : x;
            }
        }

        reverb.Process(buffer);

        var coefficient = 1f - MathF.Exp(-2f * MathF.PI * 800f * MathF.Pow(12f, Tone) / SampleRate); // 800 Hz to 9.6 kHz
        for (var i = 0; i < buffer.Length; i++)
        {
            ref var state = ref tone[i % channels];
            state += coefficient * (buffer[i] - state);
            buffer[i] = state;
        }
    }

    public override void Reset()
    {
        base.Reset();
        reverb.Reset();
        Array.Clear(tone);
        foreach (var line in preDelays)
            line.Reset();
    }

    private static (float[][] Channels, int SampleRate) Load(string path)
    {
        using var reader = new WaveFileReader(File.OpenRead(path));
        var source = reader.ToSampleProvider();
        var count = source.WaveFormat.Channels;
        var samples = new float[reader.SampleCount * count];
        var read = source.Read(samples);
        var channels = new float[count][];
        for (var ch = 0; ch < count; ch++)
        {
            channels[ch] = new float[read / count];
            for (var i = 0; i < channels[ch].Length; i++)
                channels[ch][i] = samples[i * count + ch];
            // The plate has a steady whine above 20 kHz. Nobody can hear it, but it
            // holds most of the energy in the tail, which upsets the volume.
            for (var pass = 0; pass < 4; pass++)
            {
                var filter = BiQuadFilter.LowPassFilter(source.WaveFormat.SampleRate, RecordingHighCutHz, 0.707f);
                for (var i = 0; i < channels[ch].Length; i++)
                    channels[ch][i] = filter.Transform(channels[ch][i]);
            }
        }
        return (channels, source.WaveFormat.SampleRate);
    }
}
