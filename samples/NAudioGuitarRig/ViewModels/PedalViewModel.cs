using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using NAudioGuitarRig.Engine;

namespace NAudioGuitarRig.ViewModels;

/// <summary>A pedal's paint job: enclosure colours, lettering colour and artwork.</summary>
public sealed record PedalStyle(Color Light, Color Dark, Color Ink, string Tagline, string Artwork);

/// <summary>A pedal on the board.</summary>
public sealed class PedalViewModel : ObservableObject
{
    private readonly RigPedal pedal;

    public PedalViewModel(RigPedal pedal, PedalStyle style, bool isOn)
    {
        this.pedal = pedal;
        Knobs = [.. pedal.Parameters.Select(p => new KnobViewModel(p))];
        Tagline = style.Tagline;
        Enclosure = new LinearGradientBrush(style.Light, style.Dark, 65);
        Ink = new SolidColorBrush(style.Ink);
        Artwork = Geometry.Parse(style.Artwork);
        Enclosure.Freeze();
        Ink.Freeze();
        Artwork.Freeze();
        pedal.Effect.Bypass = !isOn;
    }

    public string Name => pedal.Name;

    public string Tagline { get; }

    public IReadOnlyList<KnobViewModel> Knobs { get; }

    public Brush Enclosure { get; }

    public Brush Ink { get; }

    public Geometry Artwork { get; }

    public bool IsOn
    {
        get => !pedal.Effect.Bypass;
        set
        {
            pedal.Effect.Bypass = !value;
            Notify();
        }
    }
}
