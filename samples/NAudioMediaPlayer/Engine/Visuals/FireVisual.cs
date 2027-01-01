using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>Flames that are fed by the spectrum.</summary>
public sealed class FireVisual : Visual
{
    /// <summary>How fast the flames rise, in picture heights each second.</summary>
    private const double Speed = 0.9;

    private uint seed = 12345;
    private double rowsToRise;
    private double burned;
    private double[] fuel = [];

    public override string Name => "Fire";

    public override (double Hue, double Spread) GetColors(double drift) => (0, 58);

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        if (fuel.Length != picture.Width)
            fuel = new double[picture.Width];
        for (var x = 0; x < fuel.Length; x++)
        {
            // The bass is in the middle, with the treble at both sides.
            var place = Math.Abs(x * 2.0 / fuel.Length - 1) * (audio.Levels.Length - 1);
            var bar = Math.Min((int)place, audio.Levels.Length - 2);
            var level = audio.Levels[bar] + (audio.Levels[bar + 1] - audio.Levels[bar]) * (place - bar);
            // It takes a moment to catch and to die down.
            fuel[x] += (audio.Presence * Math.Min(1.15, level * 1.5) - fuel[x]) * Math.Min(1, seconds * 7);
        }
        rowsToRise = Math.Min(rowsToRise + seconds * Speed * picture.Height, picture.Height * 0.1);
        for (; rowsToRise >= 1; rowsToRise--)
            Rise(picture);
    }

    private void Rise(Picture picture)
    {
        var (width, height, pixels) = (picture.Width, picture.Height, picture.Pixels);
        var cooling = 1.8f / height;
        burned += 1.0 / height;
        for (var y = 0; y < height - 1; y++)
        {
            var below = (y + 1) * width;
            for (var x = 0; x < width; x++)
            {
                // Each pixel comes from about where the one below is, and wanders from side to side.
                var random = Next();
                var from = below + Math.Clamp(x + (int)(random % 3) - 1, 0, width - 1);
                var beside = below + Math.Min(x + 1, width - 1);
                var heat = pixels[from] * 0.7f + pixels[beside] * 0.15f + pixels[below + Math.Max(x - 1, 0)] * 0.15f;
                pixels[y * width + x] = Math.Max(0, heat - cooling * ((random >> 8 & 0xFF) / 255f));
            }
        }
        var bottom = (height - 1) * width;
        for (var x = 0; x < width; x++)
        {
            // Tongues of flame come and go along the bottom, which waves of different lengths are enough for.
            var across = x * 100.0 / height;
            var tongues = 0.62 + 0.2 * Math.Sin(across * 0.31 + burned * 5) + 0.18 * Math.Sin(across * 0.73 - burned * 8) + 0.15 * Math.Sin(across * 1.9 + burned * 13);
            pixels[bottom + x] = (float)Math.Clamp(fuel[x] * tongues * (0.85 + (Next() >> 8 & 0xFF) / 255.0 * 0.3), 0, 1);
        }
    }

    /// <summary>Quick random numbers. <see cref="Random"/> would be the slowest part of this.</summary>
    private uint Next()
    {
        seed ^= seed << 13;
        seed ^= seed >> 17;
        seed ^= seed << 5;
        return seed;
    }
}
