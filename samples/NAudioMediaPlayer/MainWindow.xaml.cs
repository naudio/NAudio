using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NAudioMediaPlayer.Docking;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

/// <summary>The player itself. The other windows belong to it.</summary>
public partial class MainWindow : Window
{
    private const double SeekStep = 5;
    private const double VolumeStep = 0.05;

    private readonly DockManager docks;
    private readonly Shortcut[] shortcuts;
    private PlaylistWindow? playlist;
    private EqualizerWindow? equalizer;
    private bool isEqualizerPlaced;
    private JumpWindow? jump;
    private KeysWindow? keys;

    public MainWindow(PlayerViewModel player)
    {
        InitializeComponent();
        DataContext = player;
        shortcuts = [.. MakeShortcuts()];
        docks = new DockManager(this);
        docks.Register(this, TitleBar);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (player.Layout is { } layout)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top) = (layout.Main.Left, layout.Main.Top);
        }
        Loaded += OnLoaded;
        player.PropertyChanged += OnPlayerChanged;
    }

    internal PlayerViewModel Player => (PlayerViewModel)DataContext;

    internal bool IsClosing { get; private set; }

    internal PlaylistWindow? Playlist => playlist;

    public void AddFiles()
    {
        var extensions = AudioFiles.Extensions.Concat(PlaylistFile.Extensions).Select(x => "*" + x);
        var dialog = new OpenFileDialog { Title = "Add files", Filter = $"Audio and playlists|{string.Join(';', extensions)}|All files|*.*", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            Add(dialog.FileNames);
    }

    public void AddFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Add a folder", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            Add(dialog.FolderNames);
    }

    public async void OpenPlaylist()
    {
        var dialog = new OpenFileDialog { Title = "Open a playlist", Filter = "Playlists|*.m3u8;*.m3u" };
        if (dialog.ShowDialog(this) == true)
            await Player.OpenPlaylistAsync(dialog.FileName);
    }

    public void SavePlaylist()
    {
        var dialog = new SaveFileDialog { Title = "Save the playlist", Filter = "Playlist|*.m3u8|Old playlist|*.m3u" };
        if (dialog.ShowDialog(this) == true)
            Player.SavePlaylist(dialog.FileName);
    }

    public void FindTrack()
    {
        if (jump == null)
        {
            jump = new JumpWindow(Player) { Owner = this };
            jump.Closed += (_, _) => jump = null;
            jump.Show();
        }
        jump.Activate();
    }

    public void ShowKeys()
    {
        if (keys == null)
        {
            keys = new KeysWindow(shortcuts) { Owner = this };
            keys.Closed += (_, _) => keys = null;
            keys.Show();
        }
        keys.Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        IsClosing = true;
        // Not where Windows puts it while it is minimized.
        if (playlist == null || equalizer == null)
            return;
        var (left, top) = (RestoreBounds.Left, RestoreBounds.Top);
        Player.Layout = new WindowLayout(new Area(left, top, ActualWidth, ActualHeight), docks.GetPlace(playlist, left, top),
            isEqualizerPlaced ? docks.GetPlace(equalizer, left, top) : null);
    }

    protected override void OnClosed(EventArgs e)
    {
        Player.Dispose();
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var screens = Desktop.GetScreens(this);
        if (!Snap.IsReachable(DockManager.GetArea(this), screens))
        {
            // It was on a screen that isn't there now.
            var main = SystemParameters.WorkArea;
            Left = main.Left + (main.Width - ActualWidth) / 2;
            Top = main.Top + (main.Height - ActualHeight) / 3;
        }
        playlist = new PlaylistWindow(this) { Owner = this, Left = Left, Top = Top + ActualHeight };
        if (GetSaved(Player.Layout?.Playlist) is { } area && Snap.IsReachable(area, screens))
        {
            docks.Restore(playlist, area);
            (playlist.Width, playlist.Height) = (Math.Max(playlist.MinWidth, area.Width), Math.Max(playlist.MinHeight, area.Height));
        }
        playlist.PreviewKeyDown += OnPreviewKeyDown;
        docks.Register(playlist, playlist.TitleBar);
        docks.RegisterCorner(playlist, playlist.Corner);
        equalizer = new EqualizerWindow(this) { Owner = this };
        if (GetSaved(Player.Layout?.Equalizer) is { } place && Snap.IsReachable(place, screens))
        {
            docks.Restore(equalizer, place);
            isEqualizerPlaced = true;
        }
        equalizer.PreviewKeyDown += OnPreviewKeyDown;
        docks.Register(equalizer, equalizer.TitleBar);
        ShowPlaylist();
        ShowEqualizer();
    }

    /// <summary>Where another window was, moved if this one isn't the height it was when that was saved.</summary>
    private Area? GetSaved(Area? saved) => saved is { } area && Player.Layout is { Main: var old } && area.Top >= old.Bottom - 1
        ? area.Offset(0, ActualHeight - old.Height)
        : saved;

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.IsPlaylistOpen))
            ShowPlaylist();
        else if (e.PropertyName == nameof(PlayerViewModel.IsEqualizerOpen))
            ShowEqualizer();
    }

    private void ShowPlaylist()
    {
        if (playlist == null)
            return;
        if (Player.IsPlaylistOpen)
            docks.Show(playlist);
        else
            docks.Hide(playlist);
    }

    private void ShowEqualizer()
    {
        if (equalizer == null)
            return;
        if (!Player.IsEqualizerOpen)
        {
            docks.Hide(equalizer);
            return;
        }
        if (!isEqualizerPlaced)
        {
            var others = docks.Visible.Where(w => w != this).Select(DockManager.GetArea).ToArray();
            var space = Snap.FindSpace(DockManager.GetArea(this), others, equalizer.Width, equalizer.Height, Desktop.GetScreens(this));
            (equalizer.Left, equalizer.Top) = (space.Left, space.Top);
            isEqualizerPlaced = true;
        }
        docks.Show(equalizer);
    }

    private IEnumerable<Shortcut> MakeShortcuts()
    {
        const string playing = "Playing", list = "Playlist", windows = "Windows";
        const ModifierKeys none = ModifierKeys.None, control = ModifierKeys.Control;
        var player = Player;
        return
        [
            new(playing, "Z", "Previous track", Key.Z, none, player.Previous),
            new(playing, "X", "Play", Key.X, none, player.Play),
            new(playing, "C", "Pause", Key.C, none, player.Pause),
            new(playing, "V", "Stop", Key.V, none, player.Stop),
            new(playing, "B", "Next track", Key.B, none, player.Next),
            new(playing, "Space", "Play or pause", Key.Space, none, player.PlayOrPause),
            new(playing, "Left", "Back 5 seconds", Key.Left, none, () => player.SeekBy(-SeekStep), true),
            new(playing, "Right", "Forward 5 seconds", Key.Right, none, () => player.SeekBy(SeekStep), true),
            new(playing, "Ctrl+Up", "Louder", Key.Up, control, () => ChangeVolume(VolumeStep), true),
            new(playing, "Ctrl+Down", "Quieter", Key.Down, control, () => ChangeVolume(-VolumeStep), true),
            new(playing, "S", "Shuffle", Key.S, none, () => player.IsShuffled = !player.IsShuffled),
            new(playing, "R", "Loop off, all or one track", Key.R, none, player.ChangeLoop),
            new(list, "J", "Find a track", Key.J, none, FindTrack),
            new(list, "Enter", "Play the selected track", Key.Enter, none, () => playlist?.PlaySelected()),
            new(list, "Delete", "Remove the selected tracks", Key.Delete, none, () => playlist?.RemoveSelected()),
            new(list, "Ctrl+O", "Add files", Key.O, control, AddFiles),
            new(list, "Ctrl+Shift+O", "Add a folder", Key.O, control | ModifierKeys.Shift, AddFolder),
            new(list, "Ctrl+S", "Save the playlist", Key.S, control, SavePlaylist),
            new(windows, "P", "Show or hide the playlist", Key.P, none, () => player.IsPlaylistOpen = !player.IsPlaylistOpen),
            new(windows, "E", "Show or hide the equalizer", Key.E, none, () => player.IsEqualizerOpen = !player.IsEqualizerOpen),
            new(windows, "F1", "Show these keys", Key.F1, none, ShowKeys),
        ];
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (shortcuts.FirstOrDefault(s => s.Key == e.Key && s.Modifiers == Keyboard.Modifiers) is not { } shortcut)
            return;
        e.Handled = true;
        if (shortcut.CanRepeat || !e.IsRepeat)
            shortcut.Run();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e) => ChangeVolume(Math.Sign(e.Delta) * VolumeStep);

    private void ChangeVolume(double change)
    {
        Player.Volume = Math.Clamp(Player.Volume + change, 0, 1);
        Player.ShowSettingBriefly(Setting.Volume);
    }

    private void OnScrubStart(object? sender, EventArgs e) => Player.StartScrub();

    private void OnScrubEnd(object? sender, EventArgs e) => Player.FinishScrub();

    private void OnVolumeScrubStart(object? sender, EventArgs e) => Player.ShowSetting(Setting.Volume);

    private void OnVolumeScrubEnd(object? sender, EventArgs e) => Player.ShowSetting(Setting.None);

    private void OnClockClick(object sender, MouseButtonEventArgs e) => Player.ShowsTimeLeft = !Player.ShowsTimeLeft;

    private void OnAddFiles(object sender, RoutedEventArgs e) => AddFiles();

    private void OnShowKeys(object sender, RoutedEventArgs e) => ShowKeys();

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            Add([.. files.Order(NaturalComparer.Instance)]);
    }

    private async void Add(string[] paths) => await Player.AddAsync(paths);
}
