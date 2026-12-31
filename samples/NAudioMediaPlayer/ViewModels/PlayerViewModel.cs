using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudioMediaPlayer.Engine;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>Something to show in place of the title while it is changed.</summary>
public enum Setting
{
    None,
    Volume,
    Equalizer,
}

public sealed class PlayerViewModel : ObservableObject, IDisposable
{
    /// <summary>How long to leave the output running with nothing to play, which is long enough for the end to be heard.</summary>
    private const long IdleMs = 1000;

    private readonly string folder;
    private readonly Playlist playlist = new();
    private readonly TrackScanner scanner = new();
    private readonly Player player;
    private readonly WindowsOutput output;
    private readonly DispatcherTimer timer;
    private long lastActive;
    private double position;
    private bool isScrubbing;
    private bool isPlaying;
    private string message = "";
    private bool showsTimeLeft;
    private bool isPlaylistOpen;
    private bool isEqualizerOpen;
    private bool isVisualizerOpen;
    private EqualizerBandViewModel? shownBand;
    private ImageSource? cover;
    private string details = "";
    private string summary = "";
    private Setting shown;
    private long hideSettingAt;
    private long nextSummary;

    /// <param name="folder">Where to keep the settings and the playlist for next time.</param>
    public PlayerViewModel(string folder)
    {
        this.folder = folder;
        player = new Player(WindowsOutput.GetSampleRate(), (after, skip) => playlist.Order.Next(after, skip));
        output = new WindowsOutput(player);
        Spectrum = new SpectrumMeter(19, player.WaveFormat.SampleRate);
        output.Stopped += ex => ShowOutputProblem(ex);
        var settings = PlayerSettings.Load(SettingsPath);
        Equalizer = new EqualizerViewModel(EqualizerSettings.Repair(settings.Equalizer), player.WaveFormat.SampleRate, OnEqualizerChanged);
        Visualizer = new VisualizerViewModel(player, () => IsPlaying);
        Load(settings);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Update(), Dispatcher.CurrentDispatcher);
        ((System.Collections.Specialized.INotifyCollectionChanged)Tracks).CollectionChanged += (_, _) => nextSummary = 0;
    }

    public ReadOnlyObservableCollection<Track> Tracks => playlist.Tracks;

    public Track? Current => playlist.Current;

    /// <summary>True when there is something to hear, so not when it is paused.</summary>
    public bool IsPlaying
    {
        get => isPlaying;
        private set => Set(ref isPlaying, value);
    }

    public string Title => Current == null ? "NAudio Media Player" : $"{Current.DisplayName} - NAudio Media Player";

    /// <summary>In seconds. While it is being dragged, it is where the track will move to.</summary>
    public double Position
    {
        get => position;
        set
        {
            if (Set(ref position, value))
                Notify(nameof(ClockText));
        }
    }

    public double Duration => Current?.Duration?.TotalSeconds ?? 0;

    public bool CanSeek => Duration > 0;

    /// <summary>The slider's length, which can't be zero or it would be at both ends at once.</summary>
    public double PositionMaximum => CanSeek ? Duration : 1;

    /// <summary>The time so far or the time left, with a minus sign.</summary>
    public string ClockText => ShowsTimeLeft && CanSeek
        ? "-" + Track.FormatTime(TimeSpan.FromSeconds(Math.Max(0, Duration - Position)))
        : Track.FormatTime(TimeSpan.FromSeconds(Position));

    public bool ShowsTimeLeft
    {
        get => showsTimeLeft;
        set
        {
            if (Set(ref showsTimeLeft, value))
                Notify(nameof(ClockText));
        }
    }

    public bool IsPaused => player.IsPaused && player.Status is { Track: not null, IsFinished: false };

    public string StateSymbol => IsPlaying ? "▶" : IsPaused ? "❚❚" : "■";

    /// <summary>The title, or a setting while it is being changed.</summary>
    public string Marquee => shown switch
    {
        Setting.Volume => $"Volume: {Volume:P0}",
        Setting.Equalizer => shownBand == null ? $"Preamp: {FormatGain(Equalizer.Preamp)}" : $"{shownBand.Name}: {FormatGain(shownBand.Gain)}",
        _ when Current == null => "NAudio Media Player",
        _ => IsPlaying || IsPaused || Current.Error == null ? $"{Current.DisplayName}" : $"Can't play {Current.DisplayName}",
    };

    /// <summary>The format of the current track.</summary>
    public string Details
    {
        get => details;
        private set => Set(ref details, value);
    }

    /// <summary>The picture for the current track, or null.</summary>
    public ImageSource? Cover
    {
        get => cover;
        private set => Set(ref cover, value);
    }

    public SpectrumMeter Spectrum { get; }

    public EqualizerViewModel Equalizer { get; }

    public bool IsEqualizerOpen
    {
        get => isEqualizerOpen;
        set => Set(ref isEqualizerOpen, value);
    }

    public VisualizerViewModel Visualizer { get; }

    public bool IsVisualizerOpen
    {
        get => isVisualizerOpen;
        set => Set(ref isVisualizerOpen, value);
    }

    public bool IsPlaylistOpen
    {
        get => isPlaylistOpen;
        set => Set(ref isPlaylistOpen, value);
    }

    /// <summary>Where the windows were last time, and where to put them next time.</summary>
    public WindowLayout? Layout { get; set; }

    /// <summary>From 0 to 1. It is squared, as loudness isn't proportional to level.</summary>
    public double Volume
    {
        get => Math.Sqrt(player.Volume);
        set
        {
            player.Volume = (float)(value * value);
            Notify();
            Notify(nameof(Marquee));
        }
    }

    public bool IsShuffled
    {
        get => playlist.IsShuffled;
        set
        {
            playlist.IsShuffled = value;
            Notify();
        }
    }

    public LoopMode Loop
    {
        get => playlist.Loop;
        set
        {
            playlist.Loop = value;
            Notify();
            Notify(nameof(LoopText));
            Notify(nameof(IsLooping));
        }
    }

    public bool IsLooping => Loop != LoopMode.Off;

    public string LoopText => Loop switch
    {
        LoopMode.All => "Loop all",
        LoopMode.One => "Loop track",
        _ => "Loop off",
    };

    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    /// <summary>How many tracks there are, and how long they last.</summary>
    public string Summary
    {
        get => summary;
        private set => Set(ref summary, value);
    }

    public ICommand PlayCommand => new Command(Play);

    public ICommand PauseCommand => new Command(Pause);

    public ICommand StopCommand => new Command(Stop);

    public ICommand NextCommand => new Command(Next);

    public ICommand PreviousCommand => new Command(Previous);

    public ICommand LoopCommand => new Command(ChangeLoop);

    /// <summary>Moves the spectrum on by some seconds. Returns false if it looks the same.</summary>
    public bool UpdateSpectrum(double seconds) => Spectrum.Update(IsPlaying ? player : null, WindowsOutput.Latency, seconds);

    /// <summary>Shows a setting in place of the title, until it is told to stop.</summary>
    public void ShowSetting(Setting setting)
    {
        shown = setting;
        hideSettingAt = long.MaxValue;
        Notify(nameof(Marquee));
    }

    /// <summary>Shows the level of one of the equalizer's bands in place of the title, or the preamp if it is null.</summary>
    public void ShowBand(EqualizerBandViewModel? band)
    {
        shownBand = band;
        ShowSetting(Setting.Equalizer);
    }

    /// <summary>Shows a setting for a moment.</summary>
    public void ShowSettingBriefly(Setting setting)
    {
        ShowSetting(setting);
        hideSettingAt = Environment.TickCount64 + 1200;
    }

    /// <summary>Carries on from a pause, or starts the current track from the beginning.</summary>
    public void Play()
    {
        if (player is { IsPaused: true, Status: { Track: not null, IsFinished: false } })
        {
            player.IsPaused = false;
            StartOutput();
        }
        else if ((Current ?? playlist.Order.Next(null, true)) is { } track)
        {
            Play(track);
        }
    }

    public void Play(Track track)
    {
        SetCurrent(track);
        player.Play(track);
        StartOutput();
    }

    /// <summary>Pauses, or carries on if it is already paused.</summary>
    public void Pause()
    {
        if (player.Status is { Track: null } or { IsFinished: true })
            return;
        if (player.IsPaused)
            Play();
        else
            player.IsPaused = true;
        Update();
    }

    public void PlayOrPause()
    {
        if (IsPlaying)
            Pause();
        else
            Play();
    }

    public void Stop()
    {
        player.Stop();
        Update();
    }

    public void Next() => MoveTo(playlist.Order.Next(Current, true));

    public void Previous() => MoveTo(playlist.Order.Previous(Current));

    public void ChangeLoop() => Loop = Loop == LoopMode.One ? LoopMode.Off : Loop + 1;

    /// <summary>Stops the position from moving, while it is dragged.</summary>
    public void StartScrub() => isScrubbing = true;

    public void FinishScrub()
    {
        if (!isScrubbing)
            return;
        isScrubbing = false;
        Seek(Position);
    }

    public void SeekBy(double seconds) => Seek(player.Status.Position.TotalSeconds + seconds);

    /// <summary>Adds files, folders and playlists.</summary>
    /// <param name="paths">What to add.</param>
    /// <param name="index">The track to put them before, or null for the end.</param>
    public async Task AddAsync(IReadOnlyList<string> paths, int? index = null)
    {
        Message = "Looking for tracks...";
        try
        {
            var found = await Task.Run(() => FileFinder.Find(paths));
            playlist.Insert(Math.Min(index ?? Tracks.Count, Tracks.Count), found);
            scanner.Add(found);
            Message = found.Count == 0 ? "There was nothing to play there." : "";
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    /// <summary>Replaces the list with a playlist file.</summary>
    public async Task OpenPlaylistAsync(string path)
    {
        try
        {
            var tracks = await Task.Run(() => PlaylistFile.Read(path));
            playlist.Clear();
            playlist.Add(tracks);
            scanner.Add(tracks);
            Message = "";
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    public void SavePlaylist(string path)
    {
        try
        {
            PlaylistFile.Write(path, Tracks);
            Message = $"Saved {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    public void Remove(IEnumerable<Track> tracks) => playlist.Remove(tracks);

    public void Move(IEnumerable<Track> tracks, int index) => playlist.Move(tracks, index);

    public void SortByName() => playlist.Sort(Comparer<Track>.Create((a, b) => NaturalComparer.Instance.Compare(a.DisplayName, b.DisplayName)));

    public void SortByFile() => playlist.Sort(Comparer<Track>.Create((a, b) => NaturalComparer.Instance.Compare(a.Path, b.Path)));

    public void Clear() => playlist.Clear();

    public void Dispose()
    {
        timer.Stop();
        Save();
        output.Dispose();
        player.Dispose();
        scanner.Dispose();
    }

    private string SettingsPath => Path.Combine(folder, "settings.json");

    private string SessionPath => Path.Combine(folder, "playlist.m3u8");

    private static bool IsFileProblem(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private void MoveTo(Track? track)
    {
        if (track == null)
            return;
        // If it isn't playing, only choose the track, as with the buttons on a CD player.
        if (IsPlaying)
        {
            Play(track);
            return;
        }
        player.Stop();
        SetCurrent(track);
        Position = 0;
    }

    private void Seek(double seconds)
    {
        player.Seek(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, Duration))));
        // It could have been at the end, with the output closed.
        if (player.Status.Track != null && !player.IsPaused)
            StartOutput();
        Update();
    }

    private async void StartOutput()
    {
        lastActive = Environment.TickCount64;
        Message = "";
        Update();
        try
        {
            await output.StartAsync();
        }
        catch (Exception ex)
        {
            // Drivers can throw anything.
            ShowOutputProblem(ex);
        }
    }

    private void ShowOutputProblem(Exception? ex)
    {
        player.IsPaused = true;
        Update();
        Message = ex == null ? "The audio output stopped." : $"The audio output isn't working: {ex.Message}";
    }

    private void Update()
    {
        var status = player.Status;
        if (status.Track != null)
            SetCurrent(status.Track);
        var isActive = status is { Track: not null, IsFinished: false } && !player.IsPaused;
        IsPlaying = isActive;
        if (!isScrubbing)
            Position = status.IsFinished ? 0 : status.Position.TotalSeconds;
        Notify(nameof(PositionMaximum));
        Notify(nameof(CanSeek));
        Notify(nameof(Title));
        Notify(nameof(StateSymbol));
        Notify(nameof(IsPaused));
        Notify(nameof(ClockText));
        Notify(nameof(Marquee));
        Details = Describe(Current);
        var now = Environment.TickCount64;
        if (now >= hideSettingAt)
            ShowSetting(Setting.None);
        // The lengths are still being found for a while after tracks are added.
        if (now >= nextSummary)
        {
            nextSummary = now + 1000;
            Summary = Summarize();
        }
        if (isActive)
            lastActive = now;
        else if (now - lastActive > IdleMs)
            output.Stop();
    }

    private void SetCurrent(Track? track)
    {
        if (track == Current)
            return;
        if (Current != null)
            Current.IsCurrent = false;
        playlist.Current = track;
        if (track != null)
            track.IsCurrent = true;
        Notify(nameof(Current));
        LoadCover(track);
    }

    private async void LoadCover(Track? track)
    {
        var image = track == null ? null : await Task.Run(() => MakeImage(CoverArt.Find(track.Path)));
        // It could have moved on by now.
        if (track == Current)
            Cover = image;
    }

    private static BitmapImage? MakeImage(byte[]? data)
    {
        if (data == null)
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(data);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 600;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            // It isn't a picture, or not one that Windows knows.
            return null;
        }
    }

    private static string Describe(Track? track)
    {
        if (track == null)
            return "Press F1 for keys";
        if (track.Error != null)
            return track.Error;
        var parts = new List<string> { Path.GetExtension(track.Path).TrimStart('.').ToUpperInvariant() };
        if (track.SampleRate is { } rate)
            parts.Add($"{rate / 1000.0:0.#} kHz");
        if (track.Album != null)
            parts.Add(track.Album);
        return string.Join("  ·  ", parts);
    }

    private static string FormatGain(double decibels) => $"{decibels:+0.0;-0.0;0.0} dB";

    private void OnEqualizerChanged(EqualizerSettings settings)
    {
        player.SetEqualizer(settings);
        Notify(nameof(Marquee));
    }

    private string Summarize()
    {
        if (Tracks.Count == 0)
            return "Drop files or folders here";
        var total = TimeSpan.Zero;
        foreach (var track in Tracks)
            total += track.Duration ?? TimeSpan.Zero;
        return $"{Tracks.Count:N0} {(Tracks.Count == 1 ? "track" : "tracks")}, {Track.FormatTime(total)}";
    }

    private void Load(PlayerSettings settings)
    {
        Volume = Math.Clamp(settings.Volume, 0, 1);
        ShowsTimeLeft = settings.ShowsTimeLeft;
        IsPlaylistOpen = settings.IsPlaylistOpen;
        IsEqualizerOpen = settings.IsEqualizerOpen;
        IsVisualizerOpen = settings.IsVisualizerOpen;
        Visualizer.Name = settings.Visual ?? Visualizer.Name;
        Visualizer.IsAutomatic = settings.IsVisualAutomatic;
        Layout = settings.Layout;
        try
        {
            if (File.Exists(SessionPath))
            {
                playlist.Add(PlaylistFile.Read(SessionPath));
                scanner.Add(Tracks);
            }
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
        if (settings.Current >= 0 && settings.Current < Tracks.Count)
            SetCurrent(Tracks[settings.Current]);
        Loop = settings.Loop;
        IsShuffled = settings.IsShuffled;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(folder);
            PlaylistFile.Write(SessionPath, Tracks);
            var current = Current == null ? -1 : Tracks.IndexOf(Current);
            new PlayerSettings
            {
                Volume = Volume,
                IsShuffled = IsShuffled,
                Loop = Loop,
                Current = current,
                ShowsTimeLeft = ShowsTimeLeft,
                IsPlaylistOpen = IsPlaylistOpen,
                IsEqualizerOpen = IsEqualizerOpen,
                Equalizer = Equalizer.Settings,
                IsVisualizerOpen = IsVisualizerOpen,
                Visual = Visualizer.Name,
                IsVisualAutomatic = Visualizer.IsAutomatic,
                Layout = Layout,
            }.Save(SettingsPath);
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            // It will start as it did last time.
        }
    }
}
