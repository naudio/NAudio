using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NAudioDaw.Plugins;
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
        if (sender is not ContextMenu { DataContext: TrackViewModel track } || e.OriginalSource is not MenuItem { DataContext: string type })
            return;
        if (type != TrackViewModel.PluginChoice)
        {
            track.AddEffect(type);
            return;
        }
        using var picker = new PluginPicker(((StudioViewModel)DataContext).Catalog) { Owner = Window.GetWindow(this) };
        if (picker.ShowDialog() != true || picker.Chosen is not { } plugin)
            return;
        // Some take a few seconds to load.
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            track.AddPlugin(plugin);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }
}
