using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

/// <summary>The equalizer. It belongs to the main window, and hides rather than closing until that does.</summary>
public partial class EqualizerWindow : Window
{
    private readonly MainWindow main;

    public EqualizerWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        DataContext = main.Player.Equalizer;
        var menu = new ContextMenu { PlacementTarget = PresetButton, Placement = PlacementMode.Bottom };
        foreach (var preset in EqualizerPreset.All)
        {
            var item = new MenuItem { Header = preset.Name };
            item.Click += (_, _) => main.Player.Equalizer.Use(preset);
            menu.Items.Add(item);
        }
        PresetButton.ContextMenu = menu;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (main.IsClosing)
            return;
        e.Cancel = true;
        main.Player.IsEqualizerOpen = false;
    }

    private void OnHide(object sender, RoutedEventArgs e) => main.Player.IsEqualizerOpen = false;

    private void OnPresets(object sender, RoutedEventArgs e) => PresetButton.ContextMenu.IsOpen = true;

    private void OnScrubStart(object? sender, EventArgs e) => main.Player.ShowBand(((FrameworkElement)sender!).DataContext as EqualizerBandViewModel);

    private void OnScrubEnd(object? sender, EventArgs e) => main.Player.ShowSetting(Setting.None);
}
