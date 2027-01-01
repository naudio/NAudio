using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // They could be relative to the folder that this one was started from.
        var paths = e.Args.Select(a => Path.GetFullPath(a)).ToArray();
        var instance = new SingleInstance("NAudioMediaPlayer");
        if (!instance.IsFirst && instance.Send(paths))
        {
            instance.Dispose();
            Shutdown();
            return;
        }
        Exit += (_, _) => instance.Dispose();
        WindowsRegistration.UseAppId();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioMediaPlayer");
        var player = new PlayerViewModel(folder);
        var window = new MainWindow(player);
        MainWindow = window;
        window.Show();
        try
        {
            var nowPlaying = new NowPlaying(player, new WindowInteropHelper(window).Handle);
            Exit += (_, _) => nowPlaying.Dispose();
        }
        catch (Exception)
        {
            // Some editions of Windows don't have the media features. Everything else still works.
        }
        var opener = new FileOpener(player);
        opener.Add(paths);
        _ = instance.ListenAsync(received => Dispatcher.BeginInvoke(() =>
        {
            opener.Add(received);
            window.BringToFront();
        }));
    }

    /// <summary>Explorer starts the player once for each file, so this waits for them all before opening them together.</summary>
    private sealed class FileOpener
    {
        private readonly List<string> waiting = [];
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };

        public FileOpener(PlayerViewModel player) => timer.Tick += async (_, _) =>
        {
            timer.Stop();
            string[] paths = [.. waiting.Order(NaturalComparer.Instance)];
            waiting.Clear();
            await player.OpenFilesAsync(paths);
        };

        public void Add(string[] paths)
        {
            if (paths.Length == 0)
                return;
            waiting.AddRange(paths);
            timer.Stop();
            timer.Start();
        }
    }
}
