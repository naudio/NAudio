using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NAudioDaw.ViewModels;

namespace NAudioDaw.Controls;

/// <summary>A strip for each track and the master, and the controls of the chosen effect.</summary>
public partial class MixerPanel : UserControl
{
    public MixerPanel() => InitializeComponent();

    private void OnAddEffectClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.DataContext = button.DataContext;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Top;
        button.ContextMenu.IsOpen = true;
    }

    private void OnEffectChosen(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu { DataContext: TrackViewModel track } && e.OriginalSource is MenuItem { DataContext: string type })
            track.AddEffect(type);
    }
}
