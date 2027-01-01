using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>A large spectrum analyzer with a reflection.</summary>
public sealed class SpectrumVisual : Visual
{
    public override string Name => "Spectrum";

    public override (double Hue, double Spread) GetColors(double drift) => (drift, 150);

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        picture.Clear();
        var bars = audio.Levels.Length;
        var floor = (int)(picture.Height * 0.72);
        var block = Math.Max(2, picture.Height / 60);
        for (var bar = 0; bar < bars; bar++)
        {
            var left = bar * picture.Width / bars;
            var right = Math.Max(left + 1, (bar + 1) * picture.Width / bars - 1);
            var top = audio.Levels[bar] * floor * 0.95;
            for (var y = 0; y < top; y += block)
            {
                var level = 0.35f + 0.6f * y / floor;
                picture.Fill(left, floor - y - block + 1, right, floor - y, level);
                picture.Fill(left, floor + y / 2 + 1, right, floor + (y + block) / 2, level * 0.3f * Math.Max(0, 1 - 1.4f * y / floor));
            }
            var peak = (int)(audio.Peaks[bar] * floor * 0.95) / block * block;
            if (peak > 0)
                picture.Fill(left, floor - peak - block + 1, right, floor - peak - block / 2 + 1, 1);
        }
    }
}
