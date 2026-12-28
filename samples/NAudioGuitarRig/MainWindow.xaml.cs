using System;
using System.Windows;
using NAudioGuitarRig.ViewModels;

namespace NAudioGuitarRig;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new RigViewModel();
    }

    protected override void OnClosed(EventArgs e)
    {
        ((RigViewModel)DataContext).Dispose();
        base.OnClosed(e);
    }
}
