using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>One slice of a moving picture, reflected all the way round.</summary>
public sealed class KaleidoscopeVisual : Visual
{
    private const int Slices = 12;

    private Picture? inside;
    private int[] sources = [];
    private double time;

    public override string Name => "Kaleidoscope";

    public override (double Hue, double Spread) GetColors(double drift) => (drift, 220);

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        if (inside == null || inside.Width != picture.Width || inside.Height != picture.Height)
        {
            inside = new Picture(picture.Width, picture.Height);
            sources = MakeSources(picture.Width, picture.Height);
        }
        time += seconds;
        inside.Warp(1 + (0.5 + audio.Beat * 0.8) * seconds, (0.35 + audio.Bass * 0.5) * seconds, Math.Sin(time * 0.3) * 0.5 * seconds, Keep(seconds, 1.5));
        var (centreX, centreY) = (picture.Width / 2.0, picture.Height / 2.0);
        for (var i = 0; i < 5; i++)
        {
            // Each spot follows a part of the spectrum.
            var loudness = audio.Levels[4 + i * 12];
            var direction = time * (0.5 + i * 0.13) + i * 1.3;
            var distance = picture.Height * (0.06 + 0.1 * i + 0.05 * Math.Sin(time * 0.7 + i));
            inside.DrawDot(centreX + Math.Cos(direction) * distance, centreY + Math.Sin(direction) * distance,
                picture.Height * (0.008 + 0.035 * loudness), audio.Presence * (0.35 + 0.65 * loudness));
        }
        TunnelVisual.DrawRing(inside, audio, time * 0.2, 0.2 + 0.12 * Math.Sin(time * 0.37), 0.2, audio.Presence * 0.6);
        for (var i = 0; i < sources.Length; i++)
            picture.Pixels[i] = inside.Pixels[sources[i]];
    }

    /// <summary>Finds the pixel that each one is a reflection of.</summary>
    private static int[] MakeSources(int width, int height)
    {
        var sources = new int[width * height];
        const double slice = 2 * Math.PI / Slices;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (u, v) = (x - width / 2.0, y - height / 2.0);
                var distance = Math.Sqrt(u * u + v * v);
                var angle = (Math.Atan2(v, u) + 2 * Math.PI) % (2 * slice);
                if (angle > slice)
                    angle = 2 * slice - angle;
                var fromX = Math.Clamp((int)Math.Round(width / 2.0 + Math.Cos(angle) * distance), 0, width - 1);
                var fromY = Math.Clamp((int)Math.Round(height / 2.0 + Math.Sin(angle) * distance), 0, height - 1);
                sources[y * width + x] = fromY * width + fromX;
            }
        }
        return sources;
    }
}
