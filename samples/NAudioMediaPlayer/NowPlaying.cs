using System;
using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;
using Windows.Media;
using Windows.Storage.Streams;

namespace NAudioMediaPlayer;

/// <summary>
/// Tells Windows what is playing, for the panel that opens with the volume and on the lock screen. Its buttons, and the
/// media keys on keyboards and headphones, come back here.
/// </summary>
internal sealed class NowPlaying : IDisposable
{
    /// <summary>Windows moves the position on by itself, so it only needs correcting now and then.</summary>
    private static readonly TimeSpan PositionInterval = TimeSpan.FromSeconds(5);

    private readonly PlayerViewModel player;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly SystemMediaTransportControls controls;
    private (Track? Track, string? Title, string? Artist, string? Album, byte[]? Cover) shown;
    private (double Position, double Duration, long Time, bool IsPlaying) told;

    /// <param name="player">What to show and control.</param>
    /// <param name="window">The handle of the player's window, as Windows only does this for apps that have one.</param>
    public NowPlaying(PlayerViewModel player, IntPtr window)
    {
        this.player = player;
        controls = SystemMediaTransportControlsInterop.GetForWindow(window);
        controls.IsPlayEnabled = controls.IsPauseEnabled = controls.IsStopEnabled = true;
        controls.IsNextEnabled = controls.IsPreviousEnabled = true;
        controls.ButtonPressed += OnButtonPressed;
        controls.PlaybackPositionChangeRequested += OnPositionRequested;
        player.PropertyChanged += OnPlayerChanged;
        Update();
    }

    public void Dispose()
    {
        player.PropertyChanged -= OnPlayerChanged;
        controls.ButtonPressed -= OnButtonPressed;
        controls.PlaybackPositionChangeRequested -= OnPositionRequested;
        controls.IsEnabled = false;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The player raises this one every time it looks at what is going on.
        if (e.PropertyName == nameof(PlayerViewModel.StateSymbol))
            Update();
    }

    private void Update()
    {
        var track = player.Current;
        controls.IsEnabled = track != null;
        controls.PlaybackStatus = player.IsPlaying ? MediaPlaybackStatus.Playing : player.IsPaused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Stopped;
        var wanted = (track, track?.Title ?? track?.DisplayName, track?.Artist, track?.Album, player.CoverData);
        if (wanted != shown)
        {
            shown = wanted;
            ShowTrack();
        }
        UpdatePosition();
    }

    private void ShowTrack()
    {
        var display = controls.DisplayUpdater;
        display.ClearAll();
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = shown.Title ?? "";
        display.MusicProperties.Artist = shown.Artist ?? "";
        display.MusicProperties.AlbumTitle = shown.Album ?? "";
        if (shown.Cover != null)
        {
            // Windows reads this later, so it can't be disposed here.
            var stream = new InMemoryRandomAccessStream();
            using (var writer = stream.GetOutputStreamAt(0).AsStreamForWrite())
                writer.Write(shown.Cover);
            display.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
        }
        display.Update();
    }

    private void UpdatePosition()
    {
        var now = Environment.TickCount64;
        var expected = told.Position + (told.IsPlaying ? (now - told.Time) / 1000.0 : 0);
        var isRight = told.Duration == player.Duration && told.IsPlaying == player.IsPlaying && Math.Abs(player.Position - expected) < 1;
        if (isRight && (!player.IsPlaying || now - told.Time < PositionInterval.TotalMilliseconds))
            return;
        told = (player.Position, player.Duration, now, player.IsPlaying);
        var end = TimeSpan.FromSeconds(player.Duration);
        controls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            EndTime = end,
            MaxSeekTime = end,
            Position = TimeSpan.FromSeconds(Math.Min(player.Position, player.Duration)),
        });
    }

    /// <summary>This and requests to move come from another thread.</summary>
    private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        Action? action = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => player.Play,
            SystemMediaTransportControlsButton.Pause => Pause,
            SystemMediaTransportControlsButton.Stop => player.Stop,
            SystemMediaTransportControlsButton.Next => player.Next,
            SystemMediaTransportControlsButton.Previous => player.Previous,
            _ => null,
        };
        if (action != null)
            dispatcher.BeginInvoke(action);
    }

    private void Pause()
    {
        // Pausing again would carry on.
        if (player.IsPlaying)
            player.Pause();
    }

    private void OnPositionRequested(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs args)
    {
        var position = args.RequestedPlaybackPosition;
        dispatcher.BeginInvoke(() => player.SeekTo(position.TotalSeconds));
    }
}
