using System;
using System.Collections.Generic;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>Turns music into coloured pictures. Apart from <see cref="Current"/>, use it from one thread at a time.</summary>
public sealed class Visualizer(int sampleRate)
{
    private const double FadeSeconds = 1;
    private const double DriftDegreesPerSecond = 9;

    private readonly VisualAudio audio = new(sampleRate);
    private readonly float[] stereo = new float[VisualAudio.SampleCount];
    private readonly uint[] palette = new uint[256];
    private Picture picture = new(1, 1);
    private uint[] colors = new uint[1];
    private uint[] old = new uint[1];
    private Visual? drawn;
    private double fade;
    private double drift = 200;
    private volatile Visual current = new TunnelVisual();

    /// <summary>Makes one of each visual.</summary>
    public static IReadOnlyList<Visual> MakeAll() =>
    [
        new TunnelVisual(),
        new KaleidoscopeVisual(),
        new PlasmaVisual(),
        new FireVisual(),
        new StarfieldVisual(),
        new ScopeVisual(),
        new SpectrumVisual(),
    ];

    /// <summary>What to draw. It fades from one to another. This can be set from any thread.</summary>
    public Visual Current
    {
        get => current;
        set => current = value;
    }

    /// <summary>Draws the next picture.</summary>
    /// <param name="player">Where the audio comes from, or null for silence.</param>
    /// <param name="latency">How long the output takes to play what it is given.</param>
    /// <param name="seconds">The time since the last picture.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>A row at a time from the top, as blue, green, red and an unused byte. It is used again for the next picture.</returns>
    public uint[] Draw(Player? player, TimeSpan latency, double seconds, int width, int height)
    {
        if (player != null)
            player.CopyRecent(stereo, latency);
        else
            Array.Clear(stereo);
        return Draw(stereo, seconds, width, height);
    }

    internal uint[] Draw(ReadOnlySpan<float> samples, double seconds, int width, int height)
    {
        audio.Update(samples, seconds);
        if (picture.Width != width || picture.Height != height)
        {
            picture = new Picture(width, height);
            (colors, old) = (new uint[width * height], new uint[width * height]);
            fade = 0;
        }
        var visual = current;
        if (visual != drawn)
        {
            if (drawn != null)
            {
                colors.CopyTo(old, 0);
                fade = 1;
            }
            drawn = visual;
            picture.Clear();
        }
        visual.Draw(picture, audio, seconds);
        drift = (drift + DriftDegreesPerSecond * seconds) % 360;
        var (hue, spread) = visual.GetColors(drift);
        FillPalette(hue, spread);
        for (var i = 0; i < colors.Length; i++)
            colors[i] = palette[(int)(Math.Clamp(picture.Pixels[i], 0, 1) * 255)];
        if (fade > 0)
        {
            fade = Math.Max(0, fade - seconds / FadeSeconds);
            var part = (uint)(fade * 256);
            for (var i = 0; i < colors.Length; i++)
                colors[i] = Mix(colors[i], old[i], part);
        }
        return colors;
    }

    /// <summary>Goes from black, through strong colours, to nearly white.</summary>
    private void FillPalette(double hue, double spread)
    {
        for (var i = 0; i < palette.Length; i++)
        {
            var level = i / 255.0;
            palette[i] = GetColor(hue + spread * level, Math.Min(1, (1 - level) * 3 + 0.15), Math.Min(1, level * 1.5));
        }
    }

    private static uint GetColor(double hue, double saturation, double brightness)
    {
        return GetPart(5) << 16 | GetPart(3) << 8 | GetPart(1);

        uint GetPart(int offset)
        {
            var place = (offset + hue / 60) % 6;
            return (uint)(255 * brightness * (1 - saturation * Math.Clamp(Math.Min(place, 4 - place), 0, 1)));
        }
    }

    /// <summary>Mixes two colours, red with blue and then green, with the second's part being out of 256.</summary>
    private static uint Mix(uint a, uint b, uint part) =>
        ((a & 0xFF00FF) * (256 - part) + (b & 0xFF00FF) * part >> 8 & 0xFF00FF) | ((a & 0xFF00) * (256 - part) + (b & 0xFF00) * part >> 8 & 0xFF00);
}
