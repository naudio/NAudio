using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NAudioMediaPlayer.Controls;

/// <summary>
/// Draws small text as pixels that are either on or off. WPF always smooths text that it draws to a bitmap, so this uses
/// GDI, which also finds other fonts for characters that this one doesn't have.
/// </summary>
internal static class PixelText
{
    private const string Font = "Tahoma";
    private const int FontPixels = 11;
    private const int Transparent = 1;
    private const int DefaultCharacterSet = 1;
    private const int NotAntialiased = 3;
    private const uint SingleLine = 0x20;
    private const uint MiddleVertically = 0x4;
    private const uint Measure = 0x400;
    private const uint NoPrefix = 0x800;

    /// <summary>Returns the pixels in rows from the top, with the given value where there is text and zero elsewhere.</summary>
    public static uint[] Draw(string text, int height, uint lit, out int width)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
            throw new Win32Exception();
        var font = CreateFont(-FontPixels, 0, 0, 0, 400, 0, 0, 0, DefaultCharacterSet, 0, 0, NotAntialiased, 0, Font);
        var oldFont = SelectObject(dc, font);
        var bitmap = IntPtr.Zero;
        try
        {
            var area = new NativeRectangle();
            DrawText(dc, text, text.Length, ref area, Measure | SingleLine | NoPrefix);
            width = Math.Max(1, area.Right);
            // The height is negative for rows that start at the top.
            var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = width, Height = -height, Planes = 1, BitsPerPixel = 32 };
            bitmap = CreateDIBSection(dc, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
                throw new Win32Exception();
            var oldBitmap = SelectObject(dc, bitmap);
            SetBkMode(dc, Transparent);
            SetTextColor(dc, 0xFFFFFF);
            area = new NativeRectangle { Right = width, Bottom = height };
            DrawText(dc, text, text.Length, ref area, MiddleVertically | SingleLine | NoPrefix);
            GdiFlush();
            var drawn = new int[width * height];
            Marshal.Copy(bits, drawn, 0, drawn.Length);
            SelectObject(dc, oldBitmap);
            return Array.ConvertAll(drawn, p => (p & 0xFFFFFF) != 0 ? lit : 0);
        }
        finally
        {
            SelectObject(dc, oldFont);
            DeleteObject(font);
            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline,
        uint strikeOut, uint characterSet, uint outputPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string name);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr dc, uint color);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode)]
    private static extern int DrawText(IntPtr dc, string text, int length, ref NativeRectangle area, uint format);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitsPerPixel;
        public int Compression;
        public int ImageSize;
        public int HorizontalResolution;
        public int VerticalResolution;
        public int ColorsUsed;
        public int ColorsImportant;
    }
}
