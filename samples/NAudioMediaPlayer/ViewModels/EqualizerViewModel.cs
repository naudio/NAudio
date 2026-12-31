using System;
using System.Collections.Generic;
using System.Linq;
using NAudioMediaPlayer.Engine;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>The equalizer's controls.</summary>
public sealed class EqualizerViewModel : ObservableObject
{
    private static readonly string[] Labels = ["31", "63", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];

    private readonly int sampleRate;
    private readonly Action<EqualizerSettings> apply;
    private EqualizerSettings settings;
    private double[] curve = [];

    /// <param name="settings">How to start.</param>
    /// <param name="sampleRate">The rate that it runs at.</param>
    /// <param name="apply">Called with every change, and once to begin with.</param>
    public EqualizerViewModel(EqualizerSettings settings, int sampleRate, Action<EqualizerSettings> apply)
    {
        this.sampleRate = sampleRate;
        this.apply = apply;
        this.settings = settings;
        Bands = [.. Labels.Select((label, i) => new EqualizerBandViewModel(this, i, label))];
        SetGains(settings.Gains);
    }

    public EqualizerSettings Settings => settings;

    public IReadOnlyList<EqualizerBandViewModel> Bands { get; }

    public bool IsOn
    {
        get => settings.IsOn;
        set => Change(settings with { IsOn = value });
    }

    /// <summary>Whether the preamp makes room for the bands, so that they don't distort.</summary>
    public bool IsAutomatic
    {
        get => settings.IsAutomatic;
        set => Change(settings with { IsAutomatic = value });
    }

    /// <summary>In decibels. Setting it takes over from the automatic level.</summary>
    public double Preamp
    {
        get => settings.Preamp;
        set
        {
            if (value != settings.Preamp)
                Change(settings with { Preamp = value, IsAutomatic = false });
        }
    }

    /// <summary>What the bands do together, in decibels, from <see cref="EqualizerCurve"/>.</summary>
    public double[] Curve
    {
        get => curve;
        private set => Set(ref curve, value);
    }

    /// <summary>The preset that the bands match.</summary>
    public string PresetName => EqualizerPreset.All.FirstOrDefault(p => p.Gains.SequenceEqual(settings.Gains))?.Name ?? "Custom";

    /// <summary>Changes the bands, and turns the equalizer on so that it can be heard.</summary>
    public void Use(EqualizerPreset preset)
    {
        settings = settings with { IsOn = true };
        SetGains(preset.Gains);
    }

    internal void SetGain(int band, double gain)
    {
        var gains = settings.Gains.ToArray();
        gains[band] = gain;
        SetGains(gains);
    }

    private void SetGains(IReadOnlyList<double> gains)
    {
        Curve = EqualizerCurve.Measure(gains, sampleRate);
        Change(settings with { Gains = gains });
        foreach (var band in Bands)
            band.Refresh();
    }

    private void Change(EqualizerSettings changed)
    {
        if (changed.IsAutomatic)
            changed = changed with { Preamp = Math.Max(-EqualizerSettings.MaxGain, -Math.Max(0, Curve.Max())) };
        settings = changed;
        apply(settings);
        Notify(nameof(IsOn));
        Notify(nameof(IsAutomatic));
        Notify(nameof(Preamp));
        Notify(nameof(PresetName));
    }
}

/// <summary>One of the equalizer's sliders.</summary>
public sealed class EqualizerBandViewModel(EqualizerViewModel owner, int index, string label) : ObservableObject
{
    public string Label { get; } = label;

    /// <summary>What to call it when there is room.</summary>
    public string Name { get; } = label.EndsWith('k') ? $"{label[..^1]} kHz" : $"{label} Hz";

    /// <summary>In decibels.</summary>
    public double Gain
    {
        get => owner.Settings.Gains[index];
        set
        {
            if (value != Gain)
                owner.SetGain(index, value);
        }
    }

    internal void Refresh() => Notify(nameof(Gain));
}
