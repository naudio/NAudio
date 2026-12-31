using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>An oscilloscope with a slow screen. The left side is above the right.</summary>
public sealed class ScopeVisual : Visual
{
    public override string Name => "Oscilloscope";

    public override (double Hue, double Spread) GetColors(double drift) => (drift, 40);

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        picture.Warp(1 + 0.15 * seconds, 0, 0, Keep(seconds, 0.12));
        DrawWave(picture, audio.Left, 0.28, audio.Presence);
        DrawWave(picture, audio.Right, 0.72, audio.Presence);
    }

    private static void DrawWave(Picture picture, float[] wave, double middle, double level)
    {
        if (level <= 0)
            return;
        for (var i = 1; i < wave.Length; i++)
        {
            picture.DrawLine(GetX(i - 1), GetY(i - 1), GetX(i), GetY(i), Math.Max(0.5, picture.Height / 200.0), level);
        }

        double GetX(int i) => (double)i / (wave.Length - 1) * (picture.Width - 1);

        double GetY(int i) => (middle - wave[i] * 0.22) * picture.Height;
    }
}
