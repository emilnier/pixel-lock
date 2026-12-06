using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static partial class ViewerChecks
{
    static partial void CheckPicking(object viewer, Window window, FrameworkElement surface, string originals);
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private sealed class InputSource : PresentationSource
    {
        public override Visual RootVisual { get; set; }
        public override bool IsDisposed { get { return false; } }
        protected override CompositionTarget GetCompositionTargetCore() { return null; }
    }

    static object Invoke(object obj, string method, params object[] arguments)
    { return obj.GetType().GetMethod(method, Fields).Invoke(obj, arguments); }
    static object Prop(object obj, string name)
    { return obj.GetType().GetProperty(name, Fields).GetValue(obj, null); }
    static void Check(bool condition, string label)
    { if (!condition) throw new Exception(label); Console.WriteLine("PASS " + label); }
    static void Wait(Func<bool> until)
    {
        var start = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            if (until()) return;
            Thread.Sleep(5);
        } while (start.ElapsedMilliseconds < 10000);
        throw new Exception("Timed out waiting for viewer");
    }
    static void Key(Window window, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, new InputSource(), 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        window.RaiseEvent(args);
        if (!args.Handled) throw new Exception("Unhandled key " + key);
    }
    static RenderTargetBitmap Render(FrameworkElement view)
    {
        view.UpdateLayout();
        var bm = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bm.Render(view);
        return bm;
    }
    static Point Marker(FrameworkElement view)
    {
        var bm = Render(view);
        var px = new byte[bm.PixelWidth * bm.PixelHeight * 4];
        bm.CopyPixels(px, bm.PixelWidth * 4, 0);
        for (int i=0; i<px.Length; i+=4)
            if (px[i] == 137 && px[i+1] == 238 && px[i+2] == 194)
                return new Point(i / 4 % bm.PixelWidth, i / 4 / bm.PixelWidth);
        throw new Exception("Color marker missing from rendered pixels");
    }
    static string Variant(FrameworkElement surface)
    {
        var frame = (BitmapSource)surface.GetType().GetField("frame", Fields).GetValue(surface);
        var rgb = new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
        var pixel = new byte[4];
        rgb.CopyPixels(new Int32Rect(20, 20, 1, 1), pixel, 4, 0);
        return string.Format("{0:X2}{1:X2}{2:X2}", pixel[2], pixel[1], pixel[0]);
    }

    [STAThread]
    static int Main()
    {
        try { Run(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void Run()
    {
        new Application();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var assembly = Assembly.LoadFrom(Path.GetFullPath("outputs/PixelLock.exe"));
        var t = assembly.GetType("PixelLock.Viewer", true);
        var viewer = Activator.CreateInstance(t, true);
        var window = (Window)t.GetField("Window", Fields).GetValue(viewer);
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(1120, 706));
        root.Arrange(new Rect(0, 0, 1120, 706));
        root.UpdateLayout();
        var surface = (FrameworkElement)t.GetField("surface", Fields).GetValue(viewer);
        var label = (TextBlock)window.FindName("SizeLabel");
        var title = (TextBlock)window.FindName("FileName");
        var counter = (TextBlock)window.FindName("Counter");
        var notice = (Border)window.FindName("Notice");
        var zoomText = (Button)window.FindName("ZoomLabel");
        var fitButton = (Button)window.FindName("Fit");
        var prevButton = (Button)window.FindName("Prev");
        Check(!fitButton.IsEnabled && !prevButton.IsEnabled && surface.ActualWidth == 1120, "empty window layout");
        string folder = Path.GetFullPath("work/fixtures/album"), formats = Path.GetFullPath("work/fixtures/formats");
        Action<string[]> open = paths => Invoke(viewer, "OpenInput", (object)paths);
        Action<string> waitImage = name => Wait(() => title.Text == name && notice.Visibility != Visibility.Visible && fitButton.IsEnabled);
        open(new[] { Path.Combine(folder, "frame2.png") });
        waitImage("frame2.png");
        Check(counter.Text == "2 / 3" && label.Text.StartsWith("640"), "single file selects item in naturally sorted folder");
        Key(window, System.Windows.Input.Key.Left);
        waitImage("frame1.png");
        double originalZoom = (double)Prop(surface, "Zoom");
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = Mouse.MouseWheelEvent };
        surface.RaiseEvent(wheel);
        Check(wheel.Handled && Math.Abs((double)Prop(surface, "Zoom") / originalZoom - 1.25) < 1e-10, "wheel event scales by 1.25");
        Key(window, System.Windows.Input.Key.F);
        var cursor = new Point(310, 200);
        var anchor = (Point)Invoke(surface, "ImageAt", cursor);
        Invoke(surface, "ZoomAt", cursor, 4.0);
        Check(((Point)Invoke(surface, "ImageAt", cursor) - anchor).Length < 1e-9, "pointer anchor preserved");
        var oldCenter = (Point)Prop(surface, "Center");
        Invoke(surface, "PanFrom", oldCenter, new Vector(-54, 16));
        var center = (Point)Prop(surface, "Center");
        Check(center == oldCenter + new Vector(13.5, -4), "drag delta accounts for zoom");
        var reference = Marker(surface);
        var variants = new[] { "DA90BC", "9EB8EA", "CB814B" };
        int variant = 0;
        foreach (var name in new[] { "frame2.png", "frame10.png", "frame1.png" })
        {
            Key(window, System.Windows.Input.Key.Right);
            waitImage(name);
            Check(Variant(surface) == variants[variant++] && (Point)Prop(surface, "Center") == center &&
                zoomText.Content.ToString() == "400%" && Marker(surface) == reference,
                "same rendered landmark, center and scale on " + name + " (" + reference + ")");
        }
        for (int i = 0; i < 40; i++) Key(window, System.Windows.Input.Key.Right);
        waitImage("frame2.png");
        Check(Variant(surface) == "DA90BC" && (Point)Prop(surface, "Center") == center && Marker(surface) == reference,
            "rapid navigation keeps the final selection and camera");
        Key(window, System.Windows.Input.Key.D1);
        Check((double)Prop(surface, "Zoom") == 1 && (Point)Prop(surface, "Center") == center, "actual size about view center");
        open(new[] { Path.Combine(formats, "broken.png"), Path.Combine(folder, "frame2.png") });
        Wait(() => counter.Text == "1 / 2");
        waitImage("frame2.png");
        Key(window, System.Windows.Input.Key.Right);
        Wait(() => title.Text == "broken.png" && label.Text == "读取失败");
        Key(window, System.Windows.Input.Key.Left);
        waitImage("frame2.png");
        Check(counter.Text == "1 / 2", "explicit multi-selection, damaged file and recovery");
        open(new[] { formats });
        Wait(() => title.Text == "broken.png" && label.Text == "读取失败");
        Key(window, System.Windows.Input.Key.Right);
        waitImage("oriented.jpg");
        Check(label.Text == "60 × 80 px", "EXIF orientation and recovery from first-file failure");
        foreach (string ext in new[] { "bmp", "gif", "tiff", "webp" })
        {
            Key(window, System.Windows.Input.Key.Right);
            waitImage("sample." + ext);
            Check(label.Text == "80 × 60 px", ext + " decode");
        }
        open(new[] { folder });
        waitImage("frame1.png");
        Check(counter.Text == "1 / 3", "open folder");
        CheckPicking(viewer, window, surface, folder);
        window.Close();
    }
}
