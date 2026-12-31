using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;
using Track = NAudioMediaPlayer.Engine.Track;

namespace NAudioMediaPlayer;

public partial class MainWindow : Window
{
    private const double SeekStep = 5;
    private const double VolumeStep = 0.05;

    private Point? dragStart;
    private Track? pressed;
    private Track[]? dragged;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new PlayerViewModel(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioMediaPlayer"));
    }

    private PlayerViewModel Player => (PlayerViewModel)DataContext;

    private System.Windows.Controls.Primitives.Track? PositionTrack =>
        PositionSlider.Template.FindName("PART_Track", PositionSlider) as System.Windows.Controls.Primitives.Track;

    private Thumb? PositionThumb => PositionTrack?.Thumb;

    /// <summary>In the order of the list, rather than the order they were clicked.</summary>
    private Track[] Selected => [.. Player.Tracks.Where(List.SelectedItems.Contains)];

    protected override void OnClosed(EventArgs e)
    {
        Player.Dispose();
        base.OnClosed(e);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = Keyboard.Modifiers switch
        {
            ModifierKeys.None => HandleKey(e.Key),
            ModifierKeys.Control => HandleControlKey(e.Key),
            ModifierKeys.Control | ModifierKeys.Shift when e.Key == Key.O => Do(AddFolder),
            _ => false,
        };
    }

    private bool HandleKey(Key key) => key switch
    {
        Key.Z => Do(Player.Previous),
        Key.X => Do(Player.Play),
        Key.C => Do(Player.Pause),
        Key.V => Do(Player.Stop),
        Key.B => Do(Player.Next),
        Key.Space => Do(Player.PlayOrPause),
        Key.S => Do(() => Player.IsShuffled = !Player.IsShuffled),
        Key.R => Do(Player.ChangeLoop),
        Key.Left => Do(() => Player.SeekBy(-SeekStep)),
        Key.Right => Do(() => Player.SeekBy(SeekStep)),
        Key.Delete => Do(() => Player.Remove(Selected)),
        Key.Enter when List.SelectedItem is Track track => Do(() => Player.Play(track)),
        _ => false,
    };

    private bool HandleControlKey(Key key) => key switch
    {
        Key.O => Do(AddFiles),
        Key.S => Do(SavePlaylist),
        Key.Up => Do(() => Player.Volume = Math.Min(1, Player.Volume + VolumeStep)),
        Key.Down => Do(() => Player.Volume = Math.Max(0, Player.Volume - VolumeStep)),
        _ => false,
    };

    private static bool Do(Action action)
    {
        action();
        return true;
    }

    private void OnScrubStart(object sender, MouseButtonEventArgs e)
    {
        Player.StartScrub();
        // The thumb can be dragged already. Anywhere else, jump there and then follow the mouse.
        if (e.OriginalSource is Visual source && PositionThumb is { } thumb && (source == thumb || thumb.IsAncestorOf(source)))
            return;
        PositionSlider.CaptureMouse();
        ScrubTo(e);
        e.Handled = true;
    }

    private void OnScrubMove(object sender, MouseEventArgs e)
    {
        if (PositionSlider.IsMouseCaptured)
            ScrubTo(e);
    }

    private void OnScrubEnd(object sender, MouseEventArgs e)
    {
        Player.FinishScrub();
        PositionSlider.ReleaseMouseCapture();
    }

    private void ScrubTo(MouseEventArgs e) => ScrubTo(e.GetPosition(PositionTrack).X);

    /// <summary>
    /// Moves the middle of the thumb to the mouse. The track's own ValueFromPoint measures from where the thumb was last
    /// drawn, so it goes wrong when the mouse moves twice before that is brought up to date.
    /// </summary>
    private void ScrubTo(double x)
    {
        if (PositionTrack is not { } track || PositionThumb is not { } thumb)
            return;
        var travel = Math.Max(1, track.ActualWidth - thumb.ActualWidth);
        PositionSlider.Value = Math.Clamp((x - thumb.ActualWidth / 2) / travel, 0, 1) * PositionSlider.Maximum;
    }

    private void OnAddFiles(object sender, RoutedEventArgs e) => AddFiles();

    private void OnAddFolder(object sender, RoutedEventArgs e) => AddFolder();

    private async void AddFiles()
    {
        var extensions = AudioFiles.Extensions.Concat(PlaylistFile.Extensions).Select(x => "*" + x);
        var dialog = new OpenFileDialog { Title = "Add files", Filter = $"Audio and playlists|{string.Join(';', extensions)}|All files|*.*", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            await Player.AddAsync(dialog.FileNames);
    }

    private async void AddFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Add a folder", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            await Player.AddAsync(dialog.FolderNames);
    }

    private async void OnOpenPlaylist(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open a playlist", Filter = "Playlists|*.m3u8;*.m3u" };
        if (dialog.ShowDialog(this) == true)
            await Player.OpenPlaylistAsync(dialog.FileName);
    }

    private void OnSavePlaylist(object sender, RoutedEventArgs e) => SavePlaylist();

    private void SavePlaylist()
    {
        var dialog = new SaveFileDialog { Title = "Save the playlist", Filter = "Playlist|*.m3u8|Old playlist|*.m3u" };
        if (dialog.ShowDialog(this) == true)
            Player.SavePlaylist(dialog.FileName);
    }

    private void OnSortByName(object sender, RoutedEventArgs e) => Player.SortByName();

    private void OnSortByFile(object sender, RoutedEventArgs e) => Player.SortByFile();

    private void OnRemove(object sender, RoutedEventArgs e) => Player.Remove(Selected);

    private void OnClear(object sender, RoutedEventArgs e) => Player.Clear();

    private void OnMenuButtonClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Top;
        button.ContextMenu.IsOpen = true;
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && FindItem(e.OriginalSource)?.DataContext is Track track)
            Player.Play(track);
    }

    private void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        pressed = null;
        dragStart = null;
        if (FindItem(e.OriginalSource) is not { DataContext: Track track } item)
            return;
        dragStart = e.GetPosition(List);
        // Pressing one of several selected tracks could be the start of dragging them all, so leave them selected until
        // the button comes up.
        if (item.IsSelected && List.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1)
        {
            pressed = track;
            item.Focus();
            e.Handled = true;
        }
    }

    private void OnListMouseUp(object sender, MouseButtonEventArgs e)
    {
        dragStart = null;
        if (pressed == null)
            return;
        List.SelectedItem = pressed;
        pressed = null;
    }

    private void OnListMouseMove(object sender, MouseEventArgs e)
    {
        if (dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var distance = e.GetPosition(List) - start;
        if (Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance)
            return;
        dragStart = null;
        pressed = null;
        dragged = Selected;
        if (dragged.Length > 0)
            DragDrop.DoDragDrop(List, new DataObject(typeof(Track[]), dragged), DragDropEffects.Move);
        dragged = null;
        DropLine.Visibility = Visibility.Collapsed;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = dragged != null ? DragDropEffects.Move : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (e.Effects == DragDropEffects.None)
            return;
        ScrollNearEdge(e.GetPosition(List).Y);
        ShowDropLine(FindDropIndex(e));
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropLine.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropLine.Visibility = Visibility.Collapsed;
        e.Handled = true;
        var index = FindDropIndex(e);
        if (dragged != null)
            Player.Move(dragged, index);
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            await Player.AddAsync([.. files.Order(NaturalComparer.Instance)], index);
    }

    /// <summary>The track that dropping here would put things before. Below the list, or away from it, is the end.</summary>
    private int FindDropIndex(DragEventArgs e)
    {
        var y = e.GetPosition(List).Y;
        for (var i = 0; i < List.Items.Count; i++)
        {
            // Tracks that are scrolled out of view have no item.
            if (List.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem item && y >= 0 && y < GetTop(item) + item.ActualHeight / 2)
                return i;
        }
        return List.Items.Count;
    }

    private void ShowDropLine(int index)
    {
        double y = 0;
        if (List.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item)
            y = GetTop(item);
        else if (index > 0 && List.ItemContainerGenerator.ContainerFromIndex(index - 1) is ListBoxItem last)
            y = GetTop(last) + last.ActualHeight;
        DropLine.Margin = new Thickness(1, Math.Clamp(y - 1, 0, Math.Max(0, List.ActualHeight - 2)), 1, 0);
        DropLine.Visibility = Visibility.Visible;
    }

    private void ScrollNearEdge(double y)
    {
        const double edge = 20;
        if (List.Template.FindName("Bd", List) is not Border { Child: ScrollViewer viewer })
            return;
        if (y >= 0 && y < edge)
            viewer.LineUp();
        else if (y > List.ActualHeight - edge && y <= List.ActualHeight)
            viewer.LineDown();
    }

    private double GetTop(ListBoxItem item) => item.TranslatePoint(default, List).Y;

    private static ListBoxItem? FindItem(object source) =>
        source is DependencyObject element ? ItemsControl.ContainerFromElement(null, element) as ListBoxItem : null;
}
