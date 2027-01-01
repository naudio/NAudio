using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>
/// A picture in which each pixel is only a brightness, from 0 to 1. The colours are added afterwards. Most visuals draw a
/// little on top of a warped and faded copy of the last picture, which is where the trails come from.
/// </summary>
public sealed class Picture(int width, int height)
{
    private float[] previous = new float[width * height];

    public int Width { get; } = width;

    public int Height { get; } = height;

    public float[] Pixels { get; private set; } = new float[width * height];

    /// <summary>Replaces the picture with a copy that is bigger, turned and dimmer.</summary>
    /// <param name="zoom">How much bigger, where 1 is no change.</param>
    /// <param name="angle">How far to turn it in radians, which has to be small.</param>
    /// <param name="swirl">How much further to turn it at the edges.</param>
    /// <param name="keep">How much of the brightness to keep.</param>
    public void Warp(double zoom, double angle, double swirl, double keep)
    {
        (Pixels, previous) = (previous, Pixels);
        var (centreX, centreY) = ((Width - 1) / 2f, (Height - 1) / 2f);
        var toUnit = 1 / Math.Max(1, centreY * centreY);
        var scale = (float)(1 / zoom);
        for (var y = 0; y < Height; y++)
        {
            var v = y - centreY;
            for (var x = 0; x < Width; x++)
            {
                var u = x - centreX;
                // Close enough to the sine and cosine for a small angle, and much quicker.
                var sin = (float)(angle + swirl * (u * u + v * v) * toUnit);
                var cos = 1 - sin * sin / 2;
                var from = Sample(centreX + (u * cos - v * sin) * scale, centreY + (u * sin + v * cos) * scale);
                // Taking a little off as well lets it get all the way to black.
                Pixels[y * Width + x] = Math.Max(0, from * (float)keep - 0.0015f);
            }
        }
    }

    public void Clear() => Array.Clear(Pixels);

    /// <summary>Draws a soft dot. It never makes anything darker.</summary>
    public void DrawDot(double x, double y, double radius, double level)
    {
        var reach = radius + 0.5;
        for (var row = Math.Max(0, (int)(y - reach)); row <= Math.Min(Height - 1, y + reach); row++)
        {
            for (var column = Math.Max(0, (int)(x - reach)); column <= Math.Min(Width - 1, x + reach); column++)
            {
                var distance = Math.Sqrt((column - x) * (column - x) + (row - y) * (row - y));
                var value = (float)(level * Math.Clamp(reach - distance, 0, 1));
                ref var pixel = ref Pixels[row * Width + column];
                pixel = Math.Max(pixel, value);
            }
        }
    }

    public void DrawLine(double x1, double y1, double x2, double y2, double radius, double level)
    {
        var length = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
        var steps = Math.Max(1, (int)Math.Ceiling(length / Math.Max(0.5, radius)));
        for (var i = 0; i <= steps; i++)
            DrawDot(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps, radius, level);
    }

    /// <summary>Fills a rectangle, leaving out whatever is outside the picture.</summary>
    public void Fill(int left, int top, int right, int bottom, float level)
    {
        for (var y = Math.Max(0, top); y < Math.Min(Height, bottom); y++)
        {
            for (var x = Math.Max(0, left); x < Math.Min(Width, right); x++)
                Pixels[y * Width + x] = level;
        }
    }

    /// <summary>Blends the four nearest pixels of the last picture. Outside is the same as the nearest edge, so no black gets in.</summary>
    private float Sample(float x, float y)
    {
        x = Math.Clamp(x, 0, Width - 1.001f);
        y = Math.Clamp(y, 0, Height - 1.001f);
        var (column, row) = ((int)x, (int)y);
        var (across, down) = (x - column, y - row);
        var index = row * Width + column;
        var top = previous[index] + (previous[index + 1] - previous[index]) * across;
        var bottom = previous[index + Width] + (previous[index + Width + 1] - previous[index + Width]) * across;
        return top + (bottom - top) * down;
    }
}
