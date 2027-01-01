using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace NAudioMediaPlayer.Docking;

/// <summary>Finds the screens and the mouse, in the same units as window positions.</summary>
internal static class Desktop
{
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rectangle, IntPtr data);

    /// <summary>The part of each screen that isn't covered by the taskbar.</summary>
    public static List<Area> GetScreens(Visual visual)
    {
        var scale = GetScale(visual);
        var screens = new List<Area>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Add, IntPtr.Zero);
        return screens;

        bool Add(IntPtr monitor, IntPtr dc, IntPtr rectangle, IntPtr data)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var work = info.Work;
                screens.Add(new Area(work.Left * scale.X, work.Top * scale.Y, (work.Right - work.Left) * scale.X, (work.Bottom - work.Top) * scale.Y));
            }
            return true;
        }
    }

    public static Point GetMouse(Visual visual)
    {
        var scale = GetScale(visual);
        GetCursorPos(out var point);
        return new Point(point.X * scale.X, point.Y * scale.Y);
    }

    private static Vector GetScale(Visual visual)
    {
        var dpi = VisualTreeHelper.GetDpi(visual);
        return new Vector(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRectangle Screen;
        public NativeRectangle Work;
        public int Flags;
    }
}
