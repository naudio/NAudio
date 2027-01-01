using System.Collections.Generic;

namespace NAudioMediaPlayer.Engine;

/// <summary>A ready-made sound.</summary>
/// <param name="Name">What to call it.</param>
/// <param name="Gains">The level of each band in decibels, from the lowest.</param>
public sealed record EqualizerPreset(string Name, IReadOnlyList<double> Gains)
{
    public static IReadOnlyList<EqualizerPreset> All { get; } =
    [
        new("Flat", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        new("Bass boost", [6, 5, 4, 2, 0, 0, 0, 0, 0, 0]),
        new("Treble boost", [0, 0, 0, 0, 0, 0, 1.5, 3, 4.5, 6]),
        new("Loudness", [5, 4, 2, 0, -1, -1, 0, 2, 4, 5]),
        new("Rock", [4, 3, 2, 0, -1.5, -1, 1, 2.5, 3.5, 4]),
        new("Pop", [-1, 0, 1.5, 3, 3.5, 2.5, 1, 0, 0, 0.5]),
        new("Dance", [5, 6, 4, 1, 0, -1.5, -1, 1, 2, 1]),
        new("Jazz", [3, 2, 1, 1.5, -1, -1, 0, 1, 2, 3]),
        new("Classical", [2, 1.5, 0, 0, 0, 0, -0.5, -1, 1, 2]),
        new("Vocal", [-4, -3, -1, 1, 3, 4, 4, 3, 1, -1]),
        new("Small speakers", [-6, -2, 4, 4, 1, 0, 0, 1, 2, 2]),
        new("Late night", [-5, -3, -1, 0, 1, 1, 1, 0, -1, -2]),
    ];
}
