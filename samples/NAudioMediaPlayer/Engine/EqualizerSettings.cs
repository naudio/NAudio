using System;
using System.Collections.Generic;
using System.Linq;

namespace NAudioMediaPlayer.Engine;

/// <summary>How the equalizer is set. Every level is in decibels.</summary>
/// <param name="IsOn">Whether it does anything.</param>
/// <param name="Preamp">The level of everything.</param>
/// <param name="IsAutomatic">Whether the preamp follows the bands, to leave room for whatever they boost.</param>
/// <param name="Gains">The level of each band, from the lowest.</param>
public sealed record EqualizerSettings(bool IsOn, double Preamp, bool IsAutomatic, IReadOnlyList<double> Gains)
{
    public const int BandCount = 10;

    /// <summary>The furthest that a band or the preamp can go, up or down.</summary>
    public const double MaxGain = 12;

    public static EqualizerSettings Flat { get; } = new(false, 0, true, new double[BandCount]);

    /// <summary>Makes sense of settings from a file, which could have been edited.</summary>
    public static EqualizerSettings Repair(EqualizerSettings? settings) =>
        settings?.Gains is { Count: BandCount } gains && gains.Append(settings.Preamp).All(double.IsFinite)
            ? settings with { Preamp = Limit(settings.Preamp), Gains = [.. gains.Select(Limit)] }
            : Flat;

    private static double Limit(double gain) => Math.Clamp(gain, -MaxGain, MaxGain);
}
