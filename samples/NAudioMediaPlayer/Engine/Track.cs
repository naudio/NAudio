using System;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// An entry in the playlist. The same file can be in it more than once, so each one is a separate object.
/// Its details are filled in from other threads as they become known.
/// </summary>
/// <param name="path">The full path of a file, or a URL.</param>
public sealed class Track(string path) : ObservableObject
{
    private string? title;
    private string? artist;
    private string? album;
    private TimeSpan? duration;
    private string? error;
    private bool isCurrent;
    private int? sampleRate;
    private int? queueNumber;
    private int? number;
    private int? disc;
    private RowLayout layout = RowLayout.Default;

    public string Path { get; } = path;

    public string? Title
    {
        get => title;
        set
        {
            if (Set(ref title, value))
                NotifyName();
        }
    }

    public string? Artist
    {
        get => artist;
        set
        {
            if (Set(ref artist, value))
                NotifyName();
        }
    }

    public string? Album
    {
        get => album;
        set
        {
            if (Set(ref album, value))
                NotifyRow();
        }
    }

    /// <summary>Who the album is by, or null if it doesn't say.</summary>
    public string? AlbumArtist { get; set; }

    /// <summary>The track number on its album.</summary>
    public int? Number
    {
        get => number;
        set
        {
            if (Set(ref number, value))
                NotifyRow();
        }
    }

    public int? Disc
    {
        get => disc;
        set
        {
            if (Set(ref disc, value))
                NotifyRow();
        }
    }

    /// <summary>Whether its details came from the file, rather than from a playlist.</summary>
    public bool HasTags { get; set; }

    /// <summary>How the playlist shows it.</summary>
    public RowLayout Layout
    {
        get => layout;
        set
        {
            if (Set(ref layout, value))
                NotifyRow();
        }
    }

    public string RowText => Layout.GetText(this);

    /// <summary>What to show after the text, less clearly, or null.</summary>
    public string? RowDetail => Layout.GetDetail(this);

    /// <summary>Null until it is known.</summary>
    public TimeSpan? Duration
    {
        get => duration;
        set
        {
            if (Set(ref duration, value))
                Notify(nameof(DurationText));
        }
    }

    /// <summary>Null until it has been played.</summary>
    public int? SampleRate
    {
        get => sampleRate;
        set => Set(ref sampleRate, value);
    }

    /// <summary>Why it couldn't be played, or null.</summary>
    public string? Error
    {
        get => error;
        set => Set(ref error, value);
    }

    /// <summary>Its details haven't been looked for, as it was only online.</summary>
    public bool IsUnread { get; set; }

    /// <summary>Whether to show it as the one that is playing.</summary>
    public bool IsCurrent
    {
        get => isCurrent;
        set => Set(ref isCurrent, value);
    }

    /// <summary>Its place among the tracks that were asked for next, from 1, or null if it isn't one.</summary>
    public int? QueueNumber
    {
        get => queueNumber;
        set => Set(ref queueNumber, value);
    }

    public string DisplayName => (Artist, Title) switch
    {
        ({ } by, { } name) => $"{by} - {name}",
        (null, { } name) => name,
        _ => FileName,
    };

    /// <summary>Without the folder or extension.</summary>
    public string FileName => IsUrl(Path) ? Path : System.IO.Path.GetFileNameWithoutExtension(Path);

    public string DurationText => Duration is { } time ? FormatTime(time) : "";

    public static bool IsUrl(string path) =>
        path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time.Minutes}:{time:ss}";

    private void NotifyName()
    {
        Notify(nameof(DisplayName));
        NotifyRow();
    }

    private void NotifyRow()
    {
        Notify(nameof(RowText));
        Notify(nameof(RowDetail));
    }
}
