using System;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioMediaPlayer");
        var player = new PlayerViewModel(folder);
        MainWindow = new MainWindow(player);
        MainWindow.Show();
        try
        {
            var nowPlaying = new NowPlaying(player, new WindowInteropHelper(MainWindow).Handle);
            Exit += (_, _) => nowPlaying.Dispose();
        }
        catch (Exception)
        {
            // Some editions of Windows don't have the media features. Everything else still works.
        }
    }
}
