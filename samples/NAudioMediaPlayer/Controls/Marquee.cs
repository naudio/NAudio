using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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

    private const double PixelSize = 1.6;
    private const int TextPixels = 14;
    private const int LongestText = 400;
    private const double Speed = 50;
    private const double PauseSeconds = 1.6;
    private const string Separator = "  ***  ";

    /// <summary>The text, which is drawn once and then moved.</summary>
    private readonly DrawingVisual strip = new();
    private BitmapSource? still;
    private BitmapSource? moving;
    private bool isAnimating;
    private TimeSpan? startedAt;

    /// <summary>How far it has scrolled, in pixels of the screen.</summary>
    private double offset;

    /// <summary>How long the text is before it repeats, in pixels of the screen.</summary>
    private int length = 1;

    public Marquee()
    {
        AddVisualChild(strip);
        ClipToBounds = true;
        IsVisibleChanged += (_, _) =>
        {
            Animate(false);
            InvalidateVisual();
        };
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

    private double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>
    /// How many pixels of the screen make one of the text's. It has to be a whole number, or some of the text's pixels would
    /// be wider than others.
    /// </summary>
    private int Magnification => Math.Max(1, (int)Math.Round(PixelSize * Scale, MidpointRounding.AwayFromZero));

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => strip;

    protected override Size MeasureOverride(Size availableSize) => new(0, TextPixels * Magnification / Scale);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Restart();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (still == null && !string.IsNullOrEmpty(Text))
        {
            var text = Text.Length > LongestText ? Text[..LongestText] : Text;
            still = Draw(text);
            moving = Draw(text + Separator);
        }
        var scale = Scale;
        var width = ActualWidth * scale;
        var fits = still == null || still.PixelWidth <= width;
        Animate(IsVisible && !fits);
        using var drawing = strip.RenderOpen();
        length = moving == null ? 1 : moving.PixelWidth;
        if (fits)
        {
            if (still != null)
                DrawAt(still, 0);
            offset = 0;
        }
        else
        {
            // Enough to fill the display when the first one has almost gone.
            for (var x = 0; x < width + length; x += length)
                DrawAt(moving!, x);
        }
        ScrollTo(offset);

        void DrawAt(BitmapSource image, int x) =>
            drawing.DrawImage(image, new Rect(x / scale, 0, image.PixelWidth / scale, image.PixelHeight / scale));
    }

    internal void ScrollTo(double pixels)
    {
        offset = pixels % length;
        strip.Offset = new Vector(-offset / Scale, 0);
    }

    private void Restart()
    {
        still = moving = null;
        startedAt = null;
        offset = 0;
    }

    /// <summary>Moves with the screen's own updates, but only when it needs to, as this keeps the graphics card awake.</summary>
    private void Animate(bool animate)
    {
        if (animate == isAnimating)
            return;
        isAnimating = animate;
        startedAt = null;
        if (animate)
            CompositionTarget.Rendering += OnRendering;
        else
            CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>
    /// Puts the text exactly where it should be by now, even part of the way between two pixels. WPF misses some of the
    /// screen's updates, so moving by whole pixels, or by the same amount each time, looks uneven.
    /// </summary>
    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        startedAt ??= now;
        var seconds = (now - startedAt.Value).TotalSeconds - PauseSeconds;
        if (seconds > 0)
            ScrollTo(seconds * Speed * Scale);
    }

    private BitmapSource Draw(string text)
    {
        var lit = 0xFF000000u | (uint)Color.R << 16 | (uint)Color.G << 8 | Color.B;
        var small = PixelText.Draw(text, TextPixels, lit, out var smallWidth);
        // Enlarge it here rather than as it is drawn, to keep the edges sharp.
        var size = Magnification;
        var (width, height) = (smallWidth * size, TextPixels * size);
        var pixels = new uint[width * height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = small[i / width / size * smallWidth + i % width / size];
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }
}
