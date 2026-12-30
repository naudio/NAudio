using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using NAudio.Vst3;

namespace NAudioDaw.Plugins;

/// <summary>A plug-in's own window.</summary>
internal sealed class PluginWindow : Window
{
    private readonly Vst3PluginView view;

    /// <param name="view">This disposes it.</param>
    public PluginWindow(Vst3PluginView view)
    {
        this.view = view;
        // Any that can change size have their own handle for it, and this follows.
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Content = new ViewHost(view);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        ((ViewHost)Content).Dispose();
        view.Dispose();
    }

    /// <summary>Holds the plug-in's native window.</summary>
    private sealed class ViewHost : HwndHost
    {
        // Some plug-ins look at their parent, and don't like it to be one of Windows' own controls.
        private const string ClassName = "NAudioDaw.PluginWindow";
        private const uint ChildVisibleClipChildren = 0x40000000 | 0x10000000 | 0x02000000;

        private static readonly WindowProcedure Procedure = DefWindowProc; // Windows only has a pointer to it
        private static bool isRegistered;

        private readonly Vst3PluginView view;
        private double scale = 1;

        public ViewHost(Vst3PluginView view)
        {
            this.view = view;
            view.Resized += OnResized;
        }

        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            scale = GetDpiForWindow(parent.Handle) / 96.0;
            Register();
            var window = CreateWindowEx(0, ClassName, null, ChildVisibleClipChildren, 0, 0, 100, 100, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero)
                throw new InvalidOperationException($"Could not make a window for the plug-in (error {Marshal.GetLastPInvokeError()}).");
            try
            {
                view.AttachTo(window, (float)scale);
            }
            catch
            {
                DestroyWindow(window);
                throw;
            }
            SetSize(view.GetSize());
            return new HandleRef(this, window);
        }

        protected override void DestroyWindowCore(HandleRef window)
        {
            // While its parent is still there.
            view.Detach();
            DestroyWindow(window.Handle);
        }

        protected override void Dispose(bool disposing)
        {
            view.Resized -= OnResized;
            base.Dispose(disposing);
        }

        private static void Register()
        {
            if (isRegistered)
                return;
            var description = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
                Instance = GetModuleHandle(null),
                Cursor = LoadCursor(IntPtr.Zero, 32512), // the arrow
                Name = ClassName,
            };
            if (RegisterClassEx(ref description) == 0)
                throw new InvalidOperationException($"Could not get ready for the plug-in's window (error {Marshal.GetLastPInvokeError()}).");
            isRegistered = true;
        }

        private void OnResized(object? sender, Vst3ViewSize size) => SetSize(size);

        /// <summary>Plug-ins count in pixels.</summary>
        private void SetSize(Vst3ViewSize size) => (Width, Height) = (size.Width / scale, size.Height / scale);

        private delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Size;
            public uint Style;
            public IntPtr Procedure;
            public int ClassExtra;
            public int WindowExtra;
            public IntPtr Instance;
            public IntPtr Icon;
            public IntPtr Cursor;
            public IntPtr Background;
            [MarshalAs(UnmanagedType.LPWStr)] public string? MenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            public IntPtr SmallIcon;
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string? name, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClassEx(ref WindowClass description);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? name);
    }
}
