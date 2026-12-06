using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PixelLock
{
    internal sealed class FullScreenMode
    {
        private readonly Window window;
        private Placement placement;
        private WindowStyle style;
        private ResizeMode resize;
        private bool topmost;
        private double minWidth, minHeight;
        internal bool Active { get; private set; }

        internal FullScreenMode(Window window) { this.window = window; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Placement
        {
            public int Size, Flags, Show;
            public NativePoint MinPosition, MaxPosition;
            public NativeRect NormalPosition;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Bounds, WorkArea;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        internal void Toggle()
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (Active)
            {
                Restore(handle);
                return;
            }
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            placement.Size = Marshal.SizeOf(typeof(Placement));
            if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref info) || !GetWindowPlacement(handle, ref placement))
                throw new Win32Exception();
            style = window.WindowStyle;
            resize = window.ResizeMode;
            topmost = window.Topmost;
            minWidth = window.MinWidth;
            minHeight = window.MinHeight;

            window.WindowState = WindowState.Normal;
            window.MinWidth = window.MinHeight = 0;
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Topmost = true;
            // Monitor bounds and SetWindowPos both use native pixels, including negative origins.
            var area = info.Bounds;
            if (!SetWindowPos(handle, IntPtr.Zero, area.Left, area.Top, area.Right - area.Left,
                area.Bottom - area.Top, 0x0014)) // SWP_NOZORDER | SWP_NOACTIVATE
            {
                var error = new Win32Exception();
                Restore(handle);
                throw error;
            }
            Active = true;
        }

        private void Restore(IntPtr handle)
        {
            window.Topmost = topmost;
            window.WindowStyle = style;
            window.ResizeMode = resize;
            window.MinWidth = minWidth;
            window.MinHeight = minHeight;
            if (!SetWindowPlacement(handle, ref placement)) throw new Win32Exception();
            Active = false;
        }
    }
}
