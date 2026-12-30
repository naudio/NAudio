using System;
using System.Windows;
using NAudioGuitarRig.ViewModels;

namespace NAudioGuitarRig;

/// <summary>Chooses a tone from TONE3000, or shows the details of one.</summary>
public partial class ToneWindow : Window
{
    public ToneWindow(ToneBrowserViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Returned += (_, _) => Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        ((ToneBrowserViewModel)DataContext).Dispose();
        base.OnClosed(e);
    }
}
