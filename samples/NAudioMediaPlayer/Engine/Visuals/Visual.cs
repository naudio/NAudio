using System;

namespace NAudioMediaPlayer.Engine.Visuals;

/// <summary>Something to watch. It is only used from one thread at a time.</summary>
public abstract class Visual
{
    public abstract string Name { get; }

    /// <summary>Draws the next picture. The last one is still there.</summary>
    public abstract void Draw(Picture picture, VisualAudio audio, double seconds);

    /// <summary>The colour of the dark parts, and how far round the colour wheel the bright parts are from it, in degrees.</summary>
    /// <param name="drift">A colour that changes slowly.</param>
    public virtual (double Hue, double Spread) GetColors(double drift) => (drift, 120);

    /// <summary>How much of something to keep after a time, if half of it goes in another.</summary>
    protected static double Keep(double seconds, double halfLife) => Math.Pow(0.5, seconds / halfLife);
}
