using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PixelLock
{
    // A single camera belongs to the viewing surface, shared by every frame.
    internal sealed class ImageSurface : FrameworkElement
    {
        internal const double MinZoom = 1.0 / 1024;
        internal const double MaxZoom = 128;
        private static readonly Brush Checker = MakeChecker();
        private BitmapSource frame;
        private string framePath;
        internal string DrawnPath { get; private set; }
        private Point dragStart, dragCenter;
        internal Point Center { get; private set; }
        internal double Zoom { get; private set; }
        internal event Action ZoomChanged;

        internal ImageSurface()
        {
            ClipToBounds = true;
            Focusable = true;
            KeyboardNavigation.SetIsTabStop(this, false);
            Zoom = 1;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        private static Brush MakeChecker()
        {
            var group = new DrawingGroup();
            using (var drawing = group.Open())
            {
                var a = new SolidColorBrush(Color.FromRgb(54, 58, 63));
                var b = new SolidColorBrush(Color.FromRgb(67, 71, 76));
                drawing.DrawRectangle(a, null, new Rect(0, 0, 16, 16));
                drawing.DrawRectangle(b, null, new Rect(0, 0, 8, 8));
                drawing.DrawRectangle(b, null, new Rect(8, 8, 8, 8));
            }
            var brush = new DrawingBrush(group) { TileMode = TileMode.Tile,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 16, 16) };
            brush.Freeze();
            return brush;
        }

        internal void SetFrame(BitmapSource bitmap, string path)
        {
            frame = bitmap;
            framePath = path;
            DrawnPath = null;
            Cursor = frame == null ? Cursors.Arrow : Cursors.Hand;
            InvalidateVisual();
        }

        private Vector DeviceScale
        {
            get
            {
                var source = PresentationSource.FromVisual(this);
                var m = source == null || source.CompositionTarget == null
                    ? Matrix.Identity : source.CompositionTarget.TransformToDevice;
                return new Vector(m.M11, m.M22);
            }
        }

        internal Point ImageAt(Point screen)
        {
            var dpi = DeviceScale;
            return new Point(Center.X + (screen.X - ActualWidth / 2) * dpi.X / Zoom,
                             Center.Y + (screen.Y - ActualHeight / 2) * dpi.Y / Zoom);
        }

        internal void Fit()
        {
            if (frame == null || ActualWidth <= 0 || ActualHeight <= 0) return;
            var dpi = DeviceScale;
            Center = new Point(frame.PixelWidth / 2.0, frame.PixelHeight / 2.0);
            ApplyZoom(Math.Min(ActualWidth * dpi.X / frame.PixelWidth,
                               ActualHeight * dpi.Y / frame.PixelHeight));
        }

        private void ApplyZoom(double value)
        {
            Zoom = Math.Max(MinZoom, Math.Min(MaxZoom, value));
            RenderOptions.SetBitmapScalingMode(this, Zoom >= 1
                ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            InvalidateVisual();
            if (ZoomChanged != null) ZoomChanged();
        }

        internal void ZoomAt(Point screen, double value)
        {
            if (frame == null) return;
            var anchor = ImageAt(screen);
            ApplyZoom(value);
            var after = ImageAt(screen);
            Center += anchor - after;
            if (IsMouseCaptured) { dragStart = screen; dragCenter = Center; }
        }

        internal void PanFrom(Point origin, Vector screenDelta)
        {
            var dpi = DeviceScale;
            Center = new Point(origin.X - screenDelta.X * dpi.X / Zoom,
                               origin.Y - screenDelta.Y * dpi.Y / Zoom);
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            ZoomAt(e.GetPosition(this), Zoom * Math.Pow(1.25, e.Delta / 120.0));
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (frame == null) return;
            Focus();
            dragStart = e.GetPosition(this);
            dragCenter = Center;
            CaptureMouse();
            Cursor = Cursors.ScrollAll;
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsMouseCaptured) PanFrom(dragCenter, e.GetPosition(this) - dragStart);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            Cursor = frame == null ? Cursors.Arrow : Cursors.Hand;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (frame == null) return;
            var dpi = DeviceScale;
            var sx = Zoom / dpi.X;
            var sy = Zoom / dpi.Y;
            var rect = new Rect(ActualWidth / 2 - Center.X * sx, ActualHeight / 2 - Center.Y * sy,
                                frame.PixelWidth * sx, frame.PixelHeight * sy);
            dc.DrawRectangle(Checker, null, rect);
            dc.DrawImage(frame, rect);
            DrawnPath = framePath;
        }
    }
}
