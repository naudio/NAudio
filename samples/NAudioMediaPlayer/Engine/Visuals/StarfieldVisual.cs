using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>Flying through stars, faster when the music is stronger.</summary>
public sealed class StarfieldVisual : Visual
{
    private readonly Random random = new(1);
    private readonly (double X, double Y, double Depth)[] stars = new (double, double, double)[350];

    public StarfieldVisual()
    {
        for (var i = 0; i < stars.Length; i++)
            stars[i] = MakeStar(random.NextDouble());
    }

    public override string Name => "Starfield";

    public override (double Hue, double Spread) GetColors(double drift) => (drift, 60);

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        picture.Warp(1 + 0.2 * seconds, 0.12 * seconds, 0, Keep(seconds, 0.12));
        var speed = 0.08 + audio.Bass * 0.5 + audio.Beat * 0.5;
        for (var i = 0; i < stars.Length; i++)
        {
            var (x, y, depth) = stars[i];
            var before = GetPlace(depth);
            depth -= speed * seconds;
            var after = GetPlace(Math.Max(depth, 0.02));
            if (depth < 0.02 || Math.Abs(after.X - picture.Width / 2.0) > picture.Width || Math.Abs(after.Y - picture.Height / 2.0) > picture.Height)
            {
                stars[i] = MakeStar(1);
                continue;
            }
            stars[i] = (x, y, depth);
            picture.DrawLine(before.X, before.Y, after.X, after.Y, picture.Height / 300.0 * (2 - depth), audio.Presence * Math.Min(1, 1.4 - depth));

            (double X, double Y) GetPlace(double z) => (picture.Width / 2.0 + x / z * picture.Height, picture.Height / 2.0 + y / z * picture.Height);
        }
    }

    private (double X, double Y, double Depth) MakeStar(double depth) => (random.NextDouble() * 1.6 - 0.8, random.NextDouble() * 1.2 - 0.6, Math.Max(0.05, depth));
}
