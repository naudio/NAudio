namespace NAudioMediaPlayer.Docking;

/// <summary>Where a window or a screen is.</summary>
public readonly record struct Area(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;

    public Area Offset(double x, double y) => this with { Left = Left + x, Top = Top + y };
}
