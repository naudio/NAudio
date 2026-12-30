using System;
using System.Collections;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NAudioGuitarRig.ViewModels;

namespace NAudioGuitarRig;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new RigViewModel(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioGuitarRig"),
            new HttpClient(), ToneBrowserViewModel.OpenInBrowser);
    }

    /// <summary>Opens the menu of pedals. The button's Tag holds the choices for its side of the amp.</summary>
    private void OnAddPedal(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = (ContextMenu)FindResource("PedalMenu");
        menu.ItemsSource = (IEnumerable)button.Tag;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        ((RigViewModel)DataContext).Dispose();
        base.OnClosed(e);
    }
}
