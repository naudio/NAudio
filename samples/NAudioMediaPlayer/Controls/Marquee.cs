using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NAudioMediaPlayer.Controls;

/// <summary>
/// Shows text in chunky pixels, scrolling it if it doesn't fit. Any language that Windows has a font for will work.
/// </summary>
public sealed class Marquee : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Marquee),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Marquee)d).Restart()));

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(Color), typeof(Marquee),
        new FrameworkPropertyMetadata(Colors.Lime, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Marquee)d).Restart()));

    private const int PixelSize = 2;
    private const int TextPixels = 14;
    private const int LongestText = 400;
    private const string Separator = "  ***  ";

    /// <summary>How many steps to wait before it starts to move.</summary>
    private const int PauseSteps = 40;

    private readonly DispatcherTimer timer;
    private BitmapSource? still;
    private BitmapSource? moving;
    private int step = -PauseSteps;

    public Marquee()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        ClipToBounds = true;
        Height = TextPixels * PixelSize;
        timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => Advance();
        IsVisibleChanged += (_, _) => timer.IsEnabled = IsVisible;
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    private bool Fits => still == null || still.PixelWidth * PixelSize <= ActualWidth;

    protected override void OnRender(DrawingContext dc)
    {
        if (still == null && !string.IsNullOrEmpty(Text))
        {
            var text = Text.Length > LongestText ? Text[..LongestText] : Text;
            still = Draw(text);
            moving = Draw(text + Separator);
        }
        if (still == null || moving == null)
            return;
        if (Fits)
        {
            DrawAt(dc, still, 0);
            return;
        }
        for (var x = -Math.Max(0, step) % moving.PixelWidth * PixelSize; x < ActualWidth; x += moving.PixelWidth * PixelSize)
            DrawAt(dc, moving, x);
    }

    private void Restart()
    {
        still = moving = null;
        step = -PauseSteps;
    }

    private void Advance()
    {
        if (Fits)
            return;
        if (++step > 0)
            InvalidateVisual();
    }

    private static void DrawAt(DrawingContext dc, BitmapSource image, double x) =>
        dc.DrawImage(image, new Rect(x, 0, image.PixelWidth * PixelSize, image.PixelHeight * PixelSize));

    private BitmapSource Draw(string text)
    {
        var lit = 0xFF000000u | (uint)Color.R << 16 | (uint)Color.G << 8 | Color.B;
        var pixels = PixelText.Draw(text, TextPixels, lit, out var width);
        var image = BitmapSource.Create(width, TextPixels, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }
}
