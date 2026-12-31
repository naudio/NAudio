using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>Slow waves of colour that swell with the bass.</summary>
public sealed class PlasmaVisual : Visual
{
    private const int TableSize = 1024;

    private static readonly float[] Sines = MakeSines();

    private double time;

    public override string Name => "Plasma";

    public override (double Hue, double Spread) GetColors(double drift) => (drift, 300);

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        // The music pushes it along, so it doesn't jump when the bass does.
        time += seconds * (0.4 + audio.Bass * 1.6 + audio.Beat);
        var size = 1.0 / picture.Height;
        var (centreX, centreY) = (picture.Width * (0.5 + 0.3 * Math.Sin(time * 0.31)), picture.Height * (0.5 + 0.3 * Math.Cos(time * 0.43)));
        var level = (float)(audio.Presence * (0.55 + audio.Bass * 0.45));
        for (var y = 0; y < picture.Height; y++)
        {
            var rows = Sine(y * size * 6 + time) + Sine(y * size * 3.1 - time * 0.7);
            for (var x = 0; x < picture.Width; x++)
            {
                var (u, v) = ((float)((x - centreX) * size), (float)((y - centreY) * size));
                var sum = rows + Sine(x * size * 5 - time * 1.3) + Sine((x + y) * size * 4 + time * 0.6) + Sine(MathF.Sqrt(u * u + v * v) * 14 - time * 2);
                picture.Pixels[y * picture.Width + x] = level * (0.5f + sum * 0.1f);
            }
        }
    }

    private static float Sine(double radians) => Sines[(int)Math.Floor(radians * (TableSize / (2 * Math.PI))) & (TableSize - 1)];

    private static float[] MakeSines()
    {
        var sines = new float[TableSize];
        for (var i = 0; i < TableSize; i++)
            sines[i] = MathF.Sin(2 * MathF.PI * i / TableSize);
        return sines;
    }
}
