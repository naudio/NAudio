using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
    Loop,
}

public sealed class PlayerViewModel : ObservableObject, IDisposable
{
    /// <summary>How long to leave the output running with nothing to play, which is long enough for the end to be heard.</summary>
    private const long IdleMs = 1000;

    /// <summary>How long to wait after a change before saving the list, as there are often several together.</summary>
    private const long SaveDelayMs = 1500;

    /// <summary>What to call the tracks that were opened from Explorer. Each lot replaces the last, unless it was changed.</summary>
    private const string ExplorerList = "Opened from Explorer";

    private readonly string folder;
    private readonly Playlist playlist = new();
    private readonly TrackScanner scanner = new();
    private readonly TrackDownloader downloader = new();
    private (Track Current, Track? Next)? prepared;
    private readonly Player player;
    private readonly AudioOutput output;
    private readonly DispatcherTimer timer;
    private readonly SavedLists savedLists;
    private SavedList list = SavedList.Create("");
    private long saveListAt = long.MaxValue;
    private long lastActive;
    private double position;
    private bool isScrubbing;
    private bool isPlaying;
    private string message = "";
    private bool showsTimeLeft;
    private bool downloadsNext;
    private bool keepsScreenOn;
    private bool isPlaylistOpen;
    private RowStyle rows;
    private RowLayout rowLayout = RowLayout.Default;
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
        savedLists = new SavedLists(Path.Combine(folder, "Lists"));
        player = new Player(AudioOutput.GetDefaultSampleRate(), (after, skip) => playlist.Order.Next(after, skip));
        var settings = PlayerSettings.Load(SettingsPath);
        output = new AudioOutput(player, settings.Output ?? new OutputSettings());
        Output = new OutputViewModel(output);
        Spectrum = new SpectrumMeter(19, player.WaveFormat.SampleRate);
        var dispatcher = Dispatcher.CurrentDispatcher;
        downloader.Ready += track => dispatcher.BeginInvoke(() => OnTrackReady(track));
        output.Stopped += ex => ShowOutputProblem(ex);
        Equalizer = new EqualizerViewModel(EqualizerSettings.Repair(settings.Equalizer), player.WaveFormat.SampleRate, OnEqualizerChanged);
        Visualizer = new VisualizerViewModel(player, () => IsPlaying, () => output.Latency);
        Load(settings);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Update(), Dispatcher.CurrentDispatcher);
        ((System.Collections.Specialized.INotifyCollectionChanged)Tracks).CollectionChanged += (_, _) =>
        {
            nextSummary = 0;
            SaveListSoon();
        };
    }

    public ReadOnlyObservableCollection<Track> Tracks => playlist.Tracks;

    public Track? Current => playlist.Current;

    /// <summary>The lists to go back to, with the latest first. The one that is open is left out.</summary>
    public IReadOnlyList<SavedList> RecentLists => [.. savedLists.Lists.Where(l => l.Id != list.Id)];

    /// <summary>The name of the list that is open, which is empty for a new one.</summary>
    public string ListName => list.Name;

    public bool CanRefresh => Directory.Exists(list.Source);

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
        Setting.Loop => LoopText,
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

    /// <summary>The same picture, as the bytes of an image file.</summary>
    public byte[]? CoverData { get; private set; }

    public SpectrumMeter Spectrum { get; }

    public EqualizerViewModel Equalizer { get; }

    public bool IsEqualizerOpen
    {
        get => isEqualizerOpen;
        set => Set(ref isEqualizerOpen, value);
    }

    public VisualizerViewModel Visualizer { get; }

    /// <summary>What it plays through.</summary>
    public OutputViewModel Output { get; }

    /// <summary>Whether to download the next track while one plays, if it is only online.</summary>
    public bool DownloadsNext
    {
        get => downloadsNext;
        set
        {
            prepared = null;
            Set(ref downloadsNext, value);
        }
    }

    /// <summary>Whether the screen stays on while the visuals fill it.</summary>
    public bool KeepsScreenOn
    {
        get => keepsScreenOn;
        set => Set(ref keepsScreenOn, value);
    }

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

    /// <summary>What the playlist shows for each track.</summary>
    public RowStyle Rows
    {
        get => rows;
        set
        {
            Set(ref rows, value);
            UpdateRows();
        }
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
        LoopMode.One => "Loop one track",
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
    public bool UpdateSpectrum(double seconds) => Spectrum.Update(IsPlaying ? player : null, output.Latency, seconds);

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

    public void ChangeLoop()
    {
        Loop = Loop == LoopMode.One ? LoopMode.Off : Loop + 1;
        ShowSettingBriefly(Setting.Loop);
    }

    /// <summary>Stops the position from moving, while it is dragged.</summary>
    public void StartScrub() => isScrubbing = true;

    public void FinishScrub()
    {
        if (!isScrubbing)
            return;
        isScrubbing = false;
        Seek(Position);
    }

    /// <summary>Moves to a place in the track, in seconds.</summary>
    public void SeekTo(double seconds) => Seek(seconds);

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
            if (found.Count > 0)
            {
                if (Tracks.Count == 0)
                    SetList(Describe(paths));
                else
                    MarkEdited();
            }
            playlist.Insert(Math.Min(index ?? Tracks.Count, Tracks.Count), found);
            scanner.Add(found);
            UpdateRows();
            Message = found.Count == 0 ? "There was nothing to play there." : "";
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    /// <summary>Starts a new list with a folder or a playlist file. The last one can be gone back to.</summary>
    public Task OpenAsync(string path) => OpenAsync(Describe([path]), () => FileFinder.Find([path]));

    /// <summary>Goes back to a list as it was left.</summary>
    public Task OpenAsync(SavedList saved) => OpenAsync(saved, () => savedLists.Read(saved));

    /// <summary>Opens and plays what somebody chose in Explorer.</summary>
    public Task OpenFilesAsync(IReadOnlyList<string> paths)
    {
        var opened = Describe(paths);
        // Otherwise opening tracks one at a time would push everything else out of the recent lists.
        if (opened.Source == null)
            opened = SavedList.Create(ExplorerList, ExplorerList);
        return OpenAsync(opened, () => FileFinder.Find(paths), true);
    }

    /// <summary>Starts an empty list. The last one can be gone back to.</summary>
    public void NewList()
    {
        SaveList();
        SetList(SavedList.Create(""));
        playlist.Clear();
    }

    /// <summary>Adds whatever is new in the folder that the list came from.</summary>
    public async Task RefreshAsync()
    {
        var refreshed = list;
        var known = Tracks.ToArray();
        try
        {
            var found = await Task.Run(() => SavedLists.FindNew(refreshed, known));
            if (list.Id != refreshed.Id)
                return;
            playlist.Add(found);
            scanner.Add(found);
            UpdateRows();
            Message = found.Count switch
            {
                0 => "There is nothing new.",
                1 => "Added 1 new track.",
                var count => $"Added {count:N0} new tracks.",
            };
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    /// <summary>Shows a problem or some news at the bottom of the playlist.</summary>
    public void ShowMessage(string text) => Message = text;

    public void SavePlaylist(string path)
    {
        try
        {
            PlaylistFile.Write(path, Tracks);
            SetList(list with { Name = Path.GetFileNameWithoutExtension(path) });
            SaveListSoon();
            Message = $"Saved {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    public void Remove(IEnumerable<Track> tracks)
    {
        var removed = tracks.ToArray();
        if (removed.Length == 0)
            return;
        // Taking out the last of them starts a new list, rather than leaving nothing to go back to.
        if (removed.Length == Tracks.Count)
        {
            NewList();
            return;
        }
        MarkEdited();
        list = list with { Removed = [.. list.Removed.Union(removed.Select(t => t.Path), StringComparer.OrdinalIgnoreCase)] };
        playlist.Remove(removed);
    }

    /// <summary>Plays some tracks after the current one, without moving them. Doing it again takes them out.</summary>
    public void PlayNext(IEnumerable<Track> tracks) => playlist.PlayNext(tracks);

    public void Move(IEnumerable<Track> tracks, int index)
    {
        MarkEdited();
        playlist.Move(tracks, index);
    }

    public void SortByName() => Sort((a, b) => NaturalComparer.Instance.Compare(a.DisplayName, b.DisplayName));

    public void SortByFile() => Sort((a, b) => NaturalComparer.Instance.Compare(a.Path, b.Path));

    public void Dispose()
    {
        timer.Stop();
        SaveList();
        Save();
        output.Dispose();
        player.Dispose();
        scanner.Dispose();
        downloader.Dispose();
    }

    private string SettingsPath => Path.Combine(folder, "settings.json");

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
        Message = ex == null ? "The audio output stopped." : $"The audio output isn't working: {AudioOutput.Explain(ex)}";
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
        if (now >= saveListAt)
            SaveList();
        if (now >= hideSettingAt)
            ShowSetting(Setting.None);
        // The lengths are still being found for a while after tracks are added.
        if (now >= nextSummary)
        {
            nextSummary = now + 1000;
            Summary = Summarize();
            UpdateRows();
        }
        if (isActive)
        {
            lastActive = now;
            PrepareNext();
        }
        else if (now - lastActive > IdleMs)
        {
            output.Stop();
        }
    }

    /// <summary>Downloads the next track while this one plays, if it is only online, so that there is no gap.</summary>
    private void PrepareNext()
    {
        if (Current is not { } track)
            return;
        var next = DownloadsNext ? playlist.Order.Next(track, false) : null;
        if (prepared == (track, next))
            return;
        prepared = (track, next);
        _ = downloader.Prepare(next == null || next == track ? [track] : [track, next]);
    }

    private void OnTrackReady(Track track)
    {
        // There was nothing to show if it hadn't been downloaded yet.
        if (track == Current && Cover == null)
            LoadCover(track, true);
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
        SaveListSoon();
        LoadCover(track);
    }

    private async void LoadCover(Track? track, bool canDownload = false)
    {
        var (data, image) = track == null ? default : await Task.Run(() =>
        {
            var found = CoverArt.Find(track.Path, canDownload);
            return (found, MakeImage(found));
        });
        // It could have moved on by now.
        if (track != Current)
            return;
        CoverData = image == null ? null : data;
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

    /// <summary>Tracks can change what suits the list when they are added, removed, read or downloaded.</summary>
    private void UpdateRows()
    {
        if (RowLayout.Choose(Rows, Tracks, !scanner.IsBusy) is { } chosen && chosen != rowLayout)
            rowLayout = chosen;
        foreach (var track in Tracks)
            track.Layout = rowLayout;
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

    private async Task OpenAsync(SavedList opened, Func<List<Track>> read, bool plays = false)
    {
        Message = "Looking for tracks...";
        try
        {
            var found = await Task.Run(read);
            if (found.Count == 0)
            {
                Message = "There was nothing to play there.";
                return;
            }
            SaveList();
            plays |= IsPlaying;
            player.Stop();
            playlist.Clear();
            SetList(opened);
            // What suited the last list might not suit this one.
            rowLayout = RowLayout.Default;
            playlist.Add(found);
            scanner.Add(found);
            UpdateRows();
            Message = "";
            var track = found[opened.Current >= 0 && opened.Current < found.Count ? opened.Current : 0];
            if (plays)
                Play(track);
            else
                SetCurrent(track);
            Update();
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
    }

    private void Sort(Comparison<Track> comparison)
    {
        MarkEdited();
        playlist.Sort(Comparer<Track>.Create(comparison));
    }

    /// <summary>Names a list after what is in it.</summary>
    private static SavedList Describe(IReadOnlyList<string> paths)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths[0]));
        var isFolder = Directory.Exists(path);
        if (paths.Count == 1 && (isFolder || PlaylistFile.IsPlaylist(path)))
            return SavedList.Create(isFolder ? new DirectoryInfo(path).Name : Path.GetFileNameWithoutExtension(path), path);
        return SavedList.Create(Path.GetFileName(Path.GetDirectoryName(path)) is { Length: > 0 } name ? name : path) with { IsEdited = true };
    }

    private void SetList(SavedList opened)
    {
        list = opened;
        Notify(nameof(ListName));
    }

    private void MarkEdited() => list = list with { IsEdited = true };

    private void SaveListSoon() => saveListAt = Environment.TickCount64 + SaveDelayMs;

    private void SaveList()
    {
        saveListAt = long.MaxValue;
        // An empty list isn't worth going back to, and would replace one that is.
        if (Tracks.Count == 0)
            return;
        try
        {
            list = savedLists.Save(list, Tracks, Current == null ? -1 : Tracks.IndexOf(Current));
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = $"The list couldn't be saved: {ex.Message}";
        }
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
        Rows = settings.Rows;
        DownloadsNext = settings.DownloadsNext;
        KeepsScreenOn = settings.KeepsScreenOn;
        try
        {
            if (savedLists.Lists is [var latest, ..])
            {
                SetList(latest);
                playlist.Add(savedLists.Read(latest));
            }
            scanner.Add(Tracks);
            UpdateRows();
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Message = ex.Message;
        }
        if (list.Current >= 0 && list.Current < Tracks.Count)
            SetCurrent(Tracks[list.Current]);
        Loop = settings.Loop;
        IsShuffled = settings.IsShuffled;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(folder);
            new PlayerSettings
            {
                Volume = Volume,
                IsShuffled = IsShuffled,
                Loop = Loop,
                ShowsTimeLeft = ShowsTimeLeft,
                IsPlaylistOpen = IsPlaylistOpen,
                Rows = Rows,
                IsEqualizerOpen = IsEqualizerOpen,
                Equalizer = Equalizer.Settings,
                IsVisualizerOpen = IsVisualizerOpen,
                Visual = Visualizer.Name,
                IsVisualAutomatic = Visualizer.IsAutomatic,
                Layout = Layout,
                Output = output.Settings,
                DownloadsNext = DownloadsNext,
                KeepsScreenOn = KeepsScreenOn,
            }.Save(SettingsPath);
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            // It will start as it did last time.
        }
    }
}
