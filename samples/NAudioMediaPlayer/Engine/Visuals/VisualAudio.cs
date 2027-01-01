using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>What the visuals need to know about the music.</summary>
public sealed class VisualAudio(int sampleRate)
{
    /// <summary>How many samples to give to <see cref="Update"/>, counting both sides.</summary>
    public const int SampleCount = 4096;

    /// <summary>How many points there are along each waveform.</summary>
    public const int WavePoints = 512;

    /// <summary>Beats are never closer than this, so that nothing flashes more than three times a second.</summary>
    private const double ShortestBeat = 0.35;
    private const int BassBars = 10;

    private readonly SpectrumMeter meter = new(64, sampleRate);
    private double averageBass;
    private double sinceBeat;
    private double loudest = 0.1;

    /// <summary>The height of each bar of the spectrum, from 0 to 1.</summary>
    public ReadOnlySpan<double> Levels => meter.Levels;

    public ReadOnlySpan<double> Peaks => meter.Peaks;

    /// <summary>The shape of the left side, between about -1 and 1 however loud the music is.</summary>
    public float[] Left { get; } = new float[WavePoints];

    /// <summary>The shape of the right side.</summary>
    public float[] Right { get; } = new float[WavePoints];

    /// <summary>How strong the bass is, from 0 to 1.</summary>
    public double Bass { get; private set; }

    /// <summary>Jumps to 1 on a beat, and dies away.</summary>
    public double Beat { get; private set; }

    /// <summary>1 while there is something to hear, and fading to 0 after it stops.</summary>
    public double Presence { get; private set; }

    public void Update(ReadOnlySpan<float> stereo, double seconds)
    {
        meter.Update(stereo, seconds);
        double bass = 0;
        for (var i = 0; i < BassBars; i++)
            bass += meter.Levels[i] / BassBars;
        sinceBeat += seconds;
        Beat *= Math.Exp(-5 * seconds);
        if (bass > averageBass + 0.06 && bass > 0.2 && sinceBeat >= ShortestBeat)
        {
            Beat = 1;
            sinceBeat = 0;
        }
        averageBass += (bass - averageBass) * Math.Min(1, seconds * 3);
        Bass += (bass - Bass) * Math.Min(1, seconds * 12);

        // Starting where the wave crosses zero stops it from jumping about.
        var start = 0;
        for (var i = 1; i < stereo.Length / 2 - WavePoints; i++)
        {
            if (stereo[i * 2 - 2] < 0 && stereo[i * 2] >= 0)
            {
                start = i;
                break;
            }
        }
        double peak = 0;
        foreach (var sample in stereo)
            peak = Math.Max(peak, Math.Abs(sample));
        loudest = Math.Max(Math.Max(peak, 0.05), loudest * Math.Exp(-0.3 * seconds));
        for (var i = 0; i < WavePoints; i++)
        {
            Left[i] = (float)(stereo[(start + i) * 2] / loudest);
            Right[i] = (float)(stereo[(start + i) * 2 + 1] / loudest);
        }
        Presence = Math.Clamp(Presence + (peak > 0.0005 ? 4 : -1.5) * seconds, 0, 1);
    }
}
