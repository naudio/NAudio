using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shell;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer;

/// <summary>The buttons that Windows shows under the preview of the window, when the mouse is over its taskbar icon.</summary>
internal sealed class TaskbarButtons
{
    private static readonly ImageSource PlayIcon = MakeIcon("M4,2 L13,8 L4,14 Z");
    private static readonly ImageSource PauseIcon = MakeIcon("M3,2 H7 V14 H3 Z M9,2 H13 V14 H9 Z");

    private readonly PlayerViewModel player;
    private readonly ThumbButtonInfo previous;
    private readonly ThumbButtonInfo playOrPause;
    private readonly ThumbButtonInfo next;

    public TaskbarButtons(Window window, PlayerViewModel player)
    {
        this.player = player;
        previous = MakeButton(player.Previous);
        previous.Description = "Previous";
        previous.ImageSource = MakeIcon("M2,2 H5 V14 H2 Z M14,2 V14 L5,8 Z");
        playOrPause = MakeButton(player.PlayOrPause);
        next = MakeButton(player.Next);
        next.Description = "Next";
        next.ImageSource = MakeIcon("M14,2 H11 V14 H14 Z M2,2 V14 L11,8 Z");
        Update();
        window.TaskbarItemInfo = new TaskbarItemInfo { ThumbButtonInfos = [previous, playOrPause, next] };
        player.PropertyChanged += OnPlayerChanged;
        ((INotifyCollectionChanged)player.Tracks).CollectionChanged += (_, _) => Update();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.IsPlaying))
            Update();
    }

    private void Update()
    {
        previous.IsEnabled = playOrPause.IsEnabled = next.IsEnabled = player.Tracks.Count > 0;
        playOrPause.Description = player.IsPlaying ? "Pause" : "Play";
        playOrPause.ImageSource = player.IsPlaying ? PauseIcon : PlayIcon;
    }

    private static ThumbButtonInfo MakeButton(Action action)
    {
        var button = new ThumbButtonInfo();
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Makes a 16 by 16 icon. It is white with a dark edge, to show up on a dark or light taskbar.</summary>
    private static DrawingImage MakeIcon(string shape)
    {
        var edge = new Pen(new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40)), 2) { LineJoin = PenLineJoin.Round };
        var geometry = Geometry.Parse(shape);
        var drawing = new DrawingGroup();
        // Without this, the narrower ones would be stretched.
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        drawing.Children.Add(new GeometryDrawing(null, edge, geometry));
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, geometry));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
