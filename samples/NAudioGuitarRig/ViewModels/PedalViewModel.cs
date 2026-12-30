using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using NAudio.Effects;
using NAudioGuitarRig.Engine;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.ViewModels;

/// <summary>A pedal on the board.</summary>
public sealed class PedalViewModel : ObservableObject
{
    private bool canMoveLeft;
    private bool canMoveRight;
    private readonly EffectParameter? stereoSwitch;

    /// <param name="pedal">The pedal to show.</param>
    /// <param name="isStereo">Whether it is after the amp, where it can use both speakers.</param>
    /// <param name="move">Moves this pedal one place left (-1) or right (1).</param>
    /// <param name="remove">Takes this pedal off the board.</param>
    public PedalViewModel(RigPedal pedal, bool isStereo, Action<PedalViewModel, int> move, Action<PedalViewModel> remove)
    {
        Pedal = pedal;
        Knobs = [.. pedal.Parameters.Where(p => p.Kind == EffectParameterKind.Continuous).Select(p => new KnobViewModel(p))];
        stereoSwitch = isStereo ? pedal.Parameters.FirstOrDefault(p => p.Name == PedalCatalog.StereoName) : null;
        var style = PedalStyle.For(pedal.Name);
        Tagline = style.Tagline;
        Enclosure = new LinearGradientBrush(style.Light, style.Dark, 65);
        Ink = new SolidColorBrush(style.Ink);
        Artwork = Geometry.Parse(style.Artwork);
        Enclosure.Freeze();
        Ink.Freeze();
        Artwork.Freeze();
        MoveLeftCommand = new Command(() => move(this, -1));
        MoveRightCommand = new Command(() => move(this, 1));
        RemoveCommand = new Command(() => remove(this));
    }

    public RigPedal Pedal { get; }

    public string Name => Pedal.Name;

    public string Tagline { get; }

    /// <summary>Too many controls for knobs, so they are drawn as a row of sliders in place of the artwork.</summary>
    public bool HasSliders => Knobs.Count > 4;

    public bool HasKnobs => !HasSliders;

    public IReadOnlyList<KnobViewModel> Knobs { get; }

    public bool HasStereoSwitch => stereoSwitch != null;

    public bool IsWide
    {
        get => stereoSwitch?.Value > 0.5f;
        set
        {
            if (stereoSwitch != null)
                stereoSwitch.Value = value ? 1f : 0f;
            Notify();
        }
    }

    public Brush Enclosure { get; }

    public Brush Ink { get; }

    public Geometry Artwork { get; }

    public Command MoveLeftCommand { get; }

    public Command MoveRightCommand { get; }

    public Command RemoveCommand { get; }

    public bool CanMoveLeft
    {
        get => canMoveLeft;
        set => Set(ref canMoveLeft, value);
    }

    public bool CanMoveRight
    {
        get => canMoveRight;
        set => Set(ref canMoveRight, value);
    }

    public bool IsOn
    {
        get => Pedal.IsOn;
        set
        {
            Pedal.IsOn = value;
            Notify();
        }
    }
}
