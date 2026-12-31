using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

/// <summary>Finds a track as you type, and plays it.</summary>
public partial class JumpWindow : Window
{
    private readonly PlayerViewModel player;

    public JumpWindow(PlayerViewModel player)
    {
        this.player = player;
        InitializeComponent();
        Find();
        Loaded += (_, _) => Words.Focus();
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Find();

    private void Find()
    {
        Found.ItemsSource = TrackSearch.Find(player.Tracks, Words.Text).ToArray();
        Found.SelectedIndex = 0;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Enter:
                Play();
                break;
            case Key.Down:
                Select(1);
                break;
            case Key.Up:
                Select(-1);
                break;
            case Key.PageDown:
                Select(10);
                break;
            case Key.PageUp:
                Select(-10);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element && ItemsControl.ContainerFromElement(Found, element) is ListBoxItem)
            Play();
    }

    private void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => DragMove();

    private void Select(int step)
    {
        if (Found.Items.Count == 0)
            return;
        Found.SelectedIndex = int.Clamp(Found.SelectedIndex + step, 0, Found.Items.Count - 1);
        Found.ScrollIntoView(Found.SelectedItem);
    }

    private void Play()
    {
        if (Found.SelectedItem is not Track track)
            return;
        player.Play(track);
        Close();
    }
}
