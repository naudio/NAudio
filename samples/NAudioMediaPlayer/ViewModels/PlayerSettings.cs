using System;
using System.IO;
using System.Text.Json;
using NAudioMediaPlayer.Docking;
using NAudioMediaPlayer.Engine;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>Where the windows were.</summary>
/// <param name="Main">The player.</param>
/// <param name="Playlist">Null, as with the others, if it has never been opened.</param>
/// <param name="Equalizer">The equalizer.</param>
/// <param name="Visualizer">The visuals.</param>
public sealed record WindowLayout(Area Main, Area? Playlist = null, Area? Equalizer = null, Area? Visualizer = null);

/// <summary>What the app remembers, apart from the playlist.</summary>
public sealed record PlayerSettings
{
    public double Volume { get; init; } = 0.8;

    public bool IsShuffled { get; init; }

    public LoopMode Loop { get; init; }

    /// <summary>The number of the track that was playing, from 0, or -1. It is only used once, as saved lists have their own.</summary>
    public int Current { get; init; } = -1;

    public bool ShowsTimeLeft { get; init; }

    public bool IsPlaylistOpen { get; init; } = true;

    public bool IsEqualizerOpen { get; init; }

    public EqualizerSettings? Equalizer { get; init; }

    public bool IsVisualizerOpen { get; init; }

    /// <summary>The name of the visual.</summary>
    public string? Visual { get; init; }

    public bool IsVisualAutomatic { get; init; } = true;

    public OutputSettings? Output { get; init; }

    public bool DownloadsNext { get; init; } = true;

    public bool KeepsScreenOn { get; init; } = true;

    /// <summary>Null the first time.</summary>
    public WindowLayout? Layout { get; init; }

    public static PlayerSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));
}
