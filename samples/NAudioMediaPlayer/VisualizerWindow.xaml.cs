using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

/// <summary>The visuals, which can fill the screen. It belongs to the main window, and hides rather than closing until that does.</summary>
public partial class VisualizerWindow : Window
{
    private readonly MainWindow main;
    private readonly DispatcherTimer pointerTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Point pointer;

    public VisualizerWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        DataContext = main.Player.Visualizer;
        pointerTimer.Tick += (_, _) =>
        {
            pointerTimer.Stop();
            Cursor = Cursors.None;
        };
    }

    public bool IsFullScreen { get; private set; }

    private VisualizerViewModel Visualizer => (VisualizerViewModel)DataContext;

    public void SetFullScreen(bool isFullScreen)
    {
        if (isFullScreen == IsFullScreen)
            return;
        IsFullScreen = isFullScreen;
        Header.Visibility = Footer.Visibility = isFullScreen ? Visibility.Collapsed : Visibility.Visible;
        if (isFullScreen)
        {
            Body.Margin = Edge.BorderThickness = Screen.BorderThickness = default;
            WindowState = WindowState.Maximized;
            pointerTimer.Start();
            // The keys only work in the window that is in use.
            Activate();
        }
        else
        {
            Body.Margin = new Thickness(8, 2, 8, 6);
            Edge.ClearValue(BorderThicknessProperty);
            Screen.ClearValue(BorderThicknessProperty);
            WindowState = WindowState.Normal;
            pointerTimer.Stop();
            Cursor = null;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (main.IsClosing)
            return;
        e.Cancel = true;
        main.Player.IsVisualizerOpen = false;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsFullScreen)
        {
            SetFullScreen(false);
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        // This is also raised when the pointer changes, without the mouse moving.
        var place = e.GetPosition(this);
        if (!IsFullScreen || place == pointer)
            return;
        pointer = place;
        Cursor = null;
        pointerTimer.Stop();
        pointerTimer.Start();
    }

    private void OnViewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            SetFullScreen(!IsFullScreen);
    }

    private void OnFullScreen(object sender, RoutedEventArgs e) => SetFullScreen(true);

    private void OnNext(object sender, RoutedEventArgs e) => Visualizer.Next();

    private void OnPrevious(object sender, RoutedEventArgs e) => Visualizer.Previous();

    private void OnHide(object sender, RoutedEventArgs e) => main.Player.IsVisualizerOpen = false;
}
