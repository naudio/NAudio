using System;
using System.IO;
using System.Text.Json;
using NAudioMediaPlayer.Docking;
using NAudioMediaPlayer.Engine;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>Where the windows were.</summary>
/// <param name="Main">The player.</param>
/// <param name="Playlist">The playlist.</param>
/// <param name="Equalizer">Null if it has never been opened.</param>
public sealed record WindowLayout(Area Main, Area Playlist, Area? Equalizer = null);

/// <summary>What the app remembers, apart from the playlist.</summary>
public sealed record PlayerSettings
{
    public double Volume { get; init; } = 0.8;

    public bool IsShuffled { get; init; }

    public LoopMode Loop { get; init; }

    /// <summary>The number of the track that was playing, from 0, or -1.</summary>
    public int Current { get; init; } = -1;

    public bool ShowsTimeLeft { get; init; }

    public bool IsPlaylistOpen { get; init; } = true;

    public bool IsEqualizerOpen { get; init; }

    public EqualizerSettings? Equalizer { get; init; }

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
