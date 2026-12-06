using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

internal static partial class ViewerChecks
{
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder buffer, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, StringBuilder buffer, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wp, string lp);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);

    // Reply only to a standard dialog owned by this test's WPF window.
    static Func<bool> AnswerDialog(IntPtr owner, string expectedTitle, string folder, bool cancel)
    {
        int answered = 0;
        var responder = new Thread(() =>
        {
            for (int attempt = 0; attempt < 100; ++attempt)
            {
                Thread.Sleep(100);
                var popup = GetLastActivePopup(owner);
                if (popup == owner || GetWindow(popup, 4) != owner) continue;
                var text = new StringBuilder(240);
                GetClassName(popup, text, text.Capacity);
                if (text.ToString() != "#32770") continue;
                GetWindowText(popup, text, text.Capacity);
                if (expectedTitle != null && text.ToString() != expectedTitle) continue;
                if (folder != null) SendMessage(popup, 0x0467, new IntPtr(1), folder); // BFFM_SETSELECTIONW
                Interlocked.Exchange(ref answered, 1);
                if (expectedTitle != null) PostMessage(popup, 0x0010, IntPtr.Zero, IntPtr.Zero);
                else PostMessage(popup, 0x0111, new IntPtr(cancel ? 2 : 1), IntPtr.Zero);
                return;
            }
        }) { IsBackground = true };
        responder.Start();
        return () => Volatile.Read(ref answered) != 0;
    }

    static partial void CheckPicking(object viewer, Window window, FrameworkElement surface, string originals)
    {
        var scratch = Path.Combine(Path.GetFullPath("work"), "pick-check-" + Guid.NewGuid().ToString("N"));
        var source = Directory.CreateDirectory(Path.Combine(scratch, "source")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(scratch, "target")).FullName;
        string[] names = { "frame1.png", "frame2.png", "frame10.png" };
        try
        {
            foreach (var name in names) File.Copy(Path.Combine(originals, name), Path.Combine(source, name));
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = 46;
            window.Top = 58;
            window.Width = 884;
            window.Height = 567;
            window.Show();
            window.Activate();
            var handle = new WindowInteropHelper(window).Handle;
            var counter = (TextBlock)window.FindName("Counter");
            var title = (TextBlock)window.FindName("FileName");
            var previous = (Button)window.FindName("Prev");
            var next = (Button)window.FindName("Next");
            var pickFolder = (Button)window.FindName("PickFolder");
            Action<string[]> open = paths => Invoke(viewer, "OpenInput", (object)paths);
            Action<string> drawn = name => Wait(() => (string)Prop(surface, "DrawnPath") == Path.Combine(source, name));
            Func<string, bool> intact = name => File.ReadAllBytes(Path.Combine(target, name))
                .SequenceEqual(File.ReadAllBytes(Path.Combine(originals, name)));
            Action<System.Windows.Input.Key> press = key => Key(window, key);
            open(new[] { Path.Combine(source, names[1]) });
            drawn(names[1]);
            Invoke(surface, "ZoomAt", new Point(230, 160), 2.5);
            Invoke(surface, "PanFrom", (Point)Prop(surface, "Center"), new Vector(18, -6));
            var center = (Point)Prop(surface, "Center");
            var albumField = viewer.GetType().GetField("album", Fields);
            var initialAlbum = albumField.GetValue(viewer);

            var answer = AnswerDialog(handle, null, target, false);
            press(System.Windows.Input.Key.Space);
            Check(answer() && ((TextBlock)pickFolder.ToolTip).Text.Contains(target) &&
                Directory.GetFiles(target).Length == 0 && title.Text == names[1] && counter.Text == "2 / 3" &&
                albumField.GetValue(viewer) == initialAlbum && (Point)Prop(surface, "Center") == center &&
                (double)Prop(surface, "Zoom") == 2.5, "first Space only chooses destination and preserves view");
            answer = AnswerDialog(handle, null, source, true);
            pickFolder.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(answer() && ((TextBlock)pickFolder.ToolTip).Text.Contains(target), "cancel retains destination");

            next.Focus();
            var keyArgs = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0,
                System.Windows.Input.Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            next.RaiseEvent(keyArgs);
            Check(next.IsKeyboardFocused && Directory.GetFiles(target).Length == 0 &&
                !(bool)viewer.GetType().GetField("moving", Fields).GetValue(viewer), "button focus cannot move a file");
            surface.Focus();
            press(System.Windows.Input.Key.Right);
            press(System.Windows.Input.Key.Space);
            drawn(names[2]);
            Check(Directory.GetFiles(source).Length == 3 && Directory.GetFiles(target).Length == 0,
                "Space before the navigation frame is drawn moves neither file");
            press(System.Windows.Input.Key.Left);
            drawn(names[1]);
            Bounds normal;
            GetWindowRect(handle, out normal);
            var screen = Forms.Screen.FromHandle(handle).Bounds;
            press(System.Windows.Input.Key.F11);
            window.UpdateLayout();
            Bounds full;
            GetWindowRect(handle, out full);
            var bottomRight = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
            Check(full.Left == screen.Left && full.Top == screen.Top && full.Right == screen.Right &&
                full.Bottom == screen.Bottom && surface.PointToScreen(new Point()) == new Point(screen.Left, screen.Top) &&
                bottomRight == new Point(screen.Right, screen.Bottom) && !pickFolder.IsVisible &&
                !counter.IsVisible && !((Grid)window.FindName("Overlays")).IsVisible &&
                (Point)Prop(surface, "Center") == center && (double)Prop(surface, "Zoom") == 2.5,
                "fullscreen canvas covers the monitor including taskbar, with camera intact and chrome hidden");
            drawn(names[1]);
            press(System.Windows.Input.Key.Space);
            press(System.Windows.Input.Key.Right);
            press(System.Windows.Input.Key.Space);
            drawn(names[2]);
            Check(intact(names[1]) && !File.Exists(Path.Combine(source, names[1])) &&
                Variant(surface) == "9EB8EA" && counter.Text == "2 / 2" && (Point)Prop(surface, "Center") == center &&
                (double)Prop(surface, "Zoom") == 2.5, "frame2 original moved once, frame10 drawn at 2 / 2");
            // A callback already queued by the old loader revision must be ignored.
            Invoke(viewer, "Present", initialAlbum, 1, null, "stale");
            Check((string)Prop(surface, "DrawnPath") == Path.Combine(source, names[2]), "old album callback ignored at reused index");
            bool drained = false;
            var hwndSource = HwndSource.FromHwnd(handle);
            HwndSourceHook marker = delegate(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
            {
                if (msg == 0x8001) drained = true;
                return IntPtr.Zero;
            };
            hwndSource.AddHook(marker);
            for (int i = 0; i < 8; ++i)
                PostMessage(handle, 0x0100, new IntPtr(0x20), new IntPtr(0x40390001));
            PostMessage(handle, 0x8001, IntPtr.Zero, IntPtr.Zero);
            Wait(() => drained && !(bool)viewer.GetType().GetField("moving", Fields).GetValue(viewer));
            hwndSource.RemoveHook(marker);
            Check(Directory.GetFiles(target).Length == 1 && File.Exists(Path.Combine(source, names[2])),
                "held Space repeat messages leave frame10 in source");
            press(System.Windows.Input.Key.Escape);
            window.UpdateLayout();
            Bounds restored;
            GetWindowRect(handle, out restored);
            Check(restored.Equals(normal) && window.WindowState == WindowState.Normal && pickFolder.IsVisible &&
                counter.IsVisible && (Point)Prop(surface, "Center") == center && (double)Prop(surface, "Zoom") == 2.5,
                "Escape restores normal window coordinates, dimensions, controls and camera after picking");

            // Use different content at the conflicting destination to detect any overwrite.
            var conflict = Path.Combine(target, names[2]);
            File.Copy(Path.Combine(originals, names[0]), conflict);
            answer = AnswerDialog(handle, "无法移动图片", null, false);
            press(System.Windows.Input.Key.Space);
            Wait(answer);
            Check(File.ReadAllBytes(conflict).SequenceEqual(File.ReadAllBytes(Path.Combine(originals, names[0]))) &&
                File.ReadAllBytes(Path.Combine(source, names[2])).SequenceEqual(File.ReadAllBytes(Path.Combine(originals, names[2]))) &&
                counter.Text == "2 / 2" && Variant(surface) == "9EB8EA", "name conflict preserves both originals and selection");
            File.Delete(conflict);
            answer = AnswerDialog(handle, null, source, false);
            pickFolder.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(answer() && ((TextBlock)pickFolder.ToolTip).Text.Contains(source), "toolbar changes destination");
            answer = AnswerDialog(handle, "无法移动图片", null, false);
            press(System.Windows.Input.Key.Space);
            Wait(answer);
            Check(File.Exists(Path.Combine(source, names[2])) && counter.Text == "2 / 2", "already in target stays selected");
            Invoke(viewer, "SetPickDirectory", target);
            using (File.Open(Path.Combine(source, names[2]), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                answer = AnswerDialog(handle, "无法移动图片", null, false);
                press(System.Windows.Input.Key.Space);
                Wait(answer);
                Check(!File.Exists(conflict) && counter.Text == "2 / 2", "sharing violation keeps selection");
            }
            Invoke(viewer, "SetPickDirectory", Path.Combine(scratch, "absent"));
            answer = AnswerDialog(handle, "无法移动图片", null, false);
            press(System.Windows.Input.Key.Space);
            Wait(answer);
            Check(File.Exists(Path.Combine(source, names[2])) && counter.Text == "2 / 2", "unavailable destination keeps selection");
            Invoke(viewer, "SetPickDirectory", target);

            File.Copy(Path.Combine(originals, names[1]), Path.Combine(source, names[1]));
            open(new[] { Path.Combine(source, names[2]), Path.Combine(source, names[0]) });
            drawn(names[0]);
            press(System.Windows.Input.Key.Right);
            drawn(names[2]);
            window.WindowState = WindowState.Maximized;
            window.UpdateLayout();
            Bounds maximized;
            GetWindowRect(handle, out maximized);
            var restoreBounds = window.RestoreBounds;
            press(System.Windows.Input.Key.F11);
            window.UpdateLayout();
            press(System.Windows.Input.Key.D1);
            Check((double)Prop(surface, "Zoom") == 1, "actual size in fullscreen");
            press(System.Windows.Input.Key.F);
            var bitmap = (System.Windows.Media.Imaging.BitmapSource)surface.GetType().GetField("frame", Fields).GetValue(surface);
            var expectedZoom = Math.Min((double)screen.Width / bitmap.PixelWidth, (double)screen.Height / bitmap.PixelHeight);
            Check((Point)Prop(surface, "Center") == new Point(bitmap.PixelWidth / 2.0, bitmap.PixelHeight / 2.0) &&
                Math.Abs((double)Prop(surface, "Zoom") - expectedZoom) < 1e-8, "fit in fullscreen");
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.MouseWheelEvent };
            surface.RaiseEvent(wheel);
            Check(wheel.Handled && Math.Abs((double)Prop(surface, "Zoom") - expectedZoom / 1.25) < 1e-8,
                "wheel zoom in fullscreen");
            press(System.Windows.Input.Key.Left);
            drawn(names[0]);
            press(System.Windows.Input.Key.Right);
            drawn(names[2]);
            Check(counter.Text == "2 / 2", "arrow navigation in fullscreen");
            press(System.Windows.Input.Key.Space);
            drawn(names[0]);
            Check(intact(names[2]) && counter.Text == "1 / 1" && !previous.IsEnabled && !next.IsEnabled &&
                File.Exists(Path.Combine(source, names[1])), "last selected item wraps within original multi-selection");
            press(System.Windows.Input.Key.F11);
            window.UpdateLayout();
            GetWindowRect(handle, out restored);
            Check(restored.Equals(maximized) && window.WindowState == WindowState.Maximized &&
                restoreBounds == window.RestoreBounds, "maximized window and its restore bounds survive fullscreen picking");
            window.WindowState = WindowState.Normal;
            GetWindowRect(handle, out restored);
            Check(restored.Equals(normal), "unmaximize returns to original normal bounds");
            PostMessage(handle, 0x0100, new IntPtr(0x20), new IntPtr(0x00390001));
            PostMessage(handle, 0x0101, new IntPtr(0x20), new IntPtr(unchecked((int)0xC0390001)));
            Wait(() => counter.Text == "0 / 0");
            Check(intact(names[0]) && ((Button)window.FindName("Empty")).IsVisible && !previous.IsEnabled && !next.IsEnabled &&
                (string)Prop(surface, "DrawnPath") == null, "only remaining selection moves to empty state");
            open(new[] { source });
            drawn(names[1]);
            Check(counter.Text == "1 / 1", "empty viewer reopens the excluded file");
        }
        finally
        {
            foreach (var dir in new[] { target, source })
            {
                foreach (var name in names) File.Delete(Path.Combine(dir, name));
                Directory.Delete(dir);
            }
            Directory.Delete(scratch);
        }
    }
}
