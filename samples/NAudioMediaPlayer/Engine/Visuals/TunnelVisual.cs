using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>A ring in the shape of the sound, which flies outwards and twists.</summary>
public sealed class TunnelVisual : Visual
{
    private double time;

    public override string Name => "Tunnel";

    public override void Draw(Picture picture, VisualAudio audio, double seconds)
    {
        time += seconds;
        var turn = Math.Sin(time * 0.23) * 0.9;
        picture.Warp(1 + (0.5 + audio.Bass + audio.Beat * 1.2) * seconds, turn * seconds, Math.Sin(time * 0.17) * 0.8 * seconds, Keep(seconds, 0.7));
        DrawRing(picture, audio, time * 0.4, 0.2 + audio.Bass * 0.12, 0.16, audio.Presence);
    }

    /// <summary>Draws the waveform bent into a ring. The sizes are fractions of the picture's height.</summary>
    internal static void DrawRing(Picture picture, VisualAudio audio, double angle, double radius, double depth, double level)
    {
        const int points = 180;
        if (level <= 0)
            return;
        var (lastX, lastY) = GetPoint(0);
        for (var i = 1; i <= points; i++)
        {
            var (x, y) = GetPoint(i);
            picture.DrawLine(lastX, lastY, x, y, Math.Max(0.6, picture.Height / 180.0), level);
            (lastX, lastY) = (x, y);
        }

        (double X, double Y) GetPoint(int i)
        {
            // It goes along the wave and back again, changing from one side to the other on the way, so that the ends meet.
            var along = i <= points / 2 ? i : points - i;
            var left = 0.5 + 0.5 * Math.Sin(2 * Math.PI * i / points);
            var wave = audio.Left[along * 4] * left + audio.Right[along * 4] * (1 - left);
            var size = (radius + wave * depth) * picture.Height;
            var direction = angle + 2 * Math.PI * i / points;
            return (picture.Width / 2.0 + Math.Cos(direction) * size, picture.Height / 2.0 + Math.Sin(direction) * size);
        }
    }
}
