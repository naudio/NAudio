using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace NAudioMediaPlayer.Docking;

/// <summary>
/// Moves borderless windows, sticking them to each other. Moving the main window takes any that are docked to it along.
/// Moving another one pulls it away.
/// </summary>
/// <param name="main">The main window, which has to be registered as well.</param>
public sealed class DockManager(Window main)
{
    private readonly List<Window> windows = [];

    /// <summary>Lets a window be moved by dragging part of it.</summary>
    public void Register(Window window, UIElement handle)
    {
        windows.Add(window);
        Track(handle, () =>
        {
            var visible = Visible;
            var areas = visible.Select(GetArea).ToArray();
            var first = visible.IndexOf(window);
            var moving = window == main ? Snap.FindDocked(areas, first) : [first];
            var still = areas.Where((_, i) => !moving.Contains(i)).ToArray();
            var screens = Desktop.GetScreens(window);
            return moved => MoveTo([.. moving.Select(i => visible[i])], [.. moving.Select(i => areas[i].Offset(moved.X, moved.Y))], still, screens);
        });
    }

    /// <summary>Lets a window be resized by dragging its corner.</summary>
    public void RegisterCorner(Window window, UIElement corner) => Track(corner, () =>
    {
        var start = GetArea(window);
        var still = Visible.Where(w => w != window).Select(GetArea).ToArray();
        var screens = Desktop.GetScreens(window);
        return moved =>
        {
            var wanted = start with { Width = Math.Max(window.MinWidth, start.Width + moved.X), Height = Math.Max(window.MinHeight, start.Height + moved.Y) };
            var area = Snap.Resize(wanted, still, screens);
            window.Width = Math.Max(window.MinWidth, area.Width);
            window.Height = Math.Max(window.MinHeight, area.Height);
        };
    });

    public static Area GetArea(Window window) => new(window.Left, window.Top, window.ActualWidth, window.ActualHeight);

    private List<Window> Visible => [.. windows.Where(w => w.IsVisible && w.WindowState == WindowState.Normal)];

    internal static void MoveTo(IReadOnlyList<Window> moving, IReadOnlyList<Area> wanted, IReadOnlyList<Area> still, IReadOnlyList<Area> screens)
    {
        var (x, y) = Snap.FindOffset(wanted, still, screens);
        for (var i = 0; i < moving.Count; i++)
        {
            moving[i].Left = wanted[i].Left + x;
            moving[i].Top = wanted[i].Top + y;
        }
    }

    /// <summary>Follows the mouse while it is held down.</summary>
    /// <param name="handle">Where to press it.</param>
    /// <param name="start">Called when it is pressed. It returns what to call with the distance moved so far.</param>
    private static void Track(UIElement handle, Func<Action<Vector>> start)
    {
        Action<Vector>? move = null;
        Point from = default;
        handle.MouseLeftButtonDown += (_, e) =>
        {
            from = Desktop.GetMouse(handle);
            move = start();
            handle.CaptureMouse();
            e.Handled = true;
        };
        handle.MouseMove += (_, _) => move?.Invoke(Desktop.GetMouse(handle) - from);
        handle.MouseLeftButtonUp += (_, _) => handle.ReleaseMouseCapture();
        handle.LostMouseCapture += (_, _) => move = null;
    }
}
