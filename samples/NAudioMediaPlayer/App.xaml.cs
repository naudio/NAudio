using System;
using System.IO;
using System.Windows;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioMediaPlayer");
        MainWindow = new MainWindow(new PlayerViewModel(folder));
        MainWindow.Show();
    }
}
