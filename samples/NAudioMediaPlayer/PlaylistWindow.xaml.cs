using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;
using Track = NAudioMediaPlayer.Engine.Track;

namespace NAudioMediaPlayer;

/// <summary>The list of tracks. It belongs to the main window, and hides rather than closing until that does.</summary>
public partial class PlaylistWindow : Window
{
    private readonly MainWindow main;
    private Point? dragStart;
    private Track? pressed;
    private Track[]? dragged;

    public PlaylistWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        DataContext = main.Player;
        Player.PropertyChanged += OnPlayerChanged;
    }

    private PlayerViewModel Player => (PlayerViewModel)DataContext;

    /// <summary>In the order of the list, rather than the order they were clicked.</summary>
    private Track[] Selected => [.. Player.Tracks.Where(List.SelectedItems.Contains)];

    /// <summary>Plays the selected track.</summary>
    public void PlaySelected()
    {
        if (List.SelectedItem is Track track)
            Player.Play(track);
    }

    /// <summary>Plays the selected tracks after this one, or not if they were going to be.</summary>
    public void QueueSelected() => Player.PlayNext(Selected);

    public void RemoveSelected() => Player.Remove(Selected);

    /// <summary>Opens the menu that has the recent lists.</summary>
    public void ShowOpenMenu()
    {
        FillOpenMenu();
        OnMenuButtonClick(OpenButton, new RoutedEventArgs());
    }

    internal void FillOpenMenu()
    {
        var items = OpenButton.ContextMenu.Items;
        items.Clear();
        AddItem("Folder...", "", main.OpenFolder);
        AddItem("Playlist...", "", main.OpenPlaylist);
        if (Player.RecentLists.Count > 0)
            items.Add(new Separator());
        foreach (var list in Player.RecentLists)
            AddItem(list.Name, $"{list.Count:N0} {(list.Count == 1 ? "track" : "tracks")}, {DescribeDay(list.LastUsed.ToLocalTime())}", async () => await Player.OpenAsync(list), list.Source);

        void AddItem(string name, string details, Action open, string? toolTip = null)
        {
            // In a text block, underscores aren't taken for shortcuts.
            var item = new MenuItem { Header = new TextBlock { Text = name }, InputGestureText = details, ToolTip = toolTip };
            item.Click += (_, _) => open();
            items.Add(item);
        }
    }

    private static string DescribeDay(DateTime time) => (DateTime.Today - time.Date).Days switch
    {
        <= 0 => $"{time:t}",
        1 => "yesterday",
        _ => $"{time:d MMM}",
    };

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (main.IsClosing)
            return;
        e.Cancel = true;
        Player.IsPlaylistOpen = false;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Follow the music, unless somebody could be looking at another part of the list.
        if (e.PropertyName == nameof(PlayerViewModel.Current) && Player.Current != null && !List.IsMouseOver)
            List.ScrollIntoView(Player.Current);
    }

    private void OnHide(object sender, RoutedEventArgs e) => Player.IsPlaylistOpen = false;

    private void OnAddFiles(object sender, RoutedEventArgs e) => main.AddFiles();

    private void OnAddFolder(object sender, RoutedEventArgs e) => main.AddFolder();

    private void OnSavePlaylist(object sender, RoutedEventArgs e) => main.SavePlaylist();

    private void OnFind(object sender, RoutedEventArgs e) => main.FindTrack();

    private void OnSortByName(object sender, RoutedEventArgs e) => Player.SortByName();

    private void OnSortByFile(object sender, RoutedEventArgs e) => Player.SortByFile();

    private void OnRowStyle(object sender, RoutedEventArgs e) => Player.Rows = (RowStyle)((MenuItem)sender).Tag;

    private void OnRowsMenuOpened(object sender, RoutedEventArgs e)
    {
        foreach (var item in RowsMenu.Items.OfType<MenuItem>())
            item.IsChecked = (RowStyle)item.Tag == Player.Rows;
    }

    private void OnRemove(object sender, RoutedEventArgs e) => RemoveSelected();

    private void OnNewList(object sender, RoutedEventArgs e) => Player.NewList();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await Player.RefreshAsync();

    private void OnPlay(object sender, RoutedEventArgs e) => PlaySelected();

    private void OnPlayNext(object sender, RoutedEventArgs e) => QueueSelected();

    private void OnShowInExplorer(object sender, RoutedEventArgs e) => main.ShowInExplorer(List.SelectedItem as Track);

    private void OnTrackMenuOpened(object sender, RoutedEventArgs e)
    {
        // There is nothing to do to an empty list.
        if (List.SelectedItem == null)
            ((ContextMenu)sender).IsOpen = false;
        PlayNextItem.Header = Selected.All(t => t.QueueNumber != null) ? "Don't play next" : "Play next";
    }

    private void OnOpenMenu(object sender, RoutedEventArgs e) => ShowOpenMenu();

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
        if (List.Template.FindName("Scroller", List) is not ScrollViewer viewer)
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
