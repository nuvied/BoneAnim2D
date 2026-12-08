using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BoneAnim2D.Controls;

public enum SlicerToolMode
{
    Rectangle,
    Lasso
}

public record SlicedRegionOverlay(Int32Rect Rect, string Label);

public class TextureSlicerCanvas : FrameworkElement
{
    public BitmapSource? Texture { get; private set; }
    public SlicerToolMode ToolMode { get; set; } = SlicerToolMode.Rectangle;
    public Int32Rect Selection { get; set; } = Int32Rect.Empty;
    public List<Point> LassoPoints { get; } = new();
    public List<SlicedRegionOverlay> ExistingRegions { get; } = new();

    public event Action<Int32Rect>? SelectionChanged;

    private double _zoom = 1.0;
    private double _panX = 0.0;
    private double _panY = 0.0;

    private enum DragMode { None, SelectRect, SelectLasso, Pan }
    private DragMode _dragMode = DragMode.None;
    private Point _dragStartTex;
    private Point _lastMouseScreen;

    private readonly DrawingBrush _checkerBrush;

    public TextureSlicerCanvas()
    {
        Focusable = true;
        ClipToBounds = true;

        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(36, 40, 48)), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var lightSquares = new GeometryGroup();
        lightSquares.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
        lightSquares.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(48, 53, 64)), null, lightSquares));
        _checkerBrush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute
        };
        _checkerBrush.Freeze();
    }

    public void SetTexture(BitmapSource? texture)
    {
        Texture = texture;
        Selection = Int32Rect.Empty;
        LassoPoints.Clear();
        FitToView();
        InvalidateVisual();
    }

    public void ClearLasso()
    {
        LassoPoints.Clear();
        InvalidateVisual();
    }

    public void FitToView()
    {
        if (Texture == null || ActualWidth <= 20 || ActualHeight <= 20)
        {
            _zoom = 1.0;
            _panX = 0;
            _panY = 0;
            InvalidateVisual();
            return;
        }

        double sx = (ActualWidth - 32) / Texture.PixelWidth;
        double sy = (ActualHeight - 32) / Texture.PixelHeight;
        _zoom = Math.Clamp(Math.Min(sx, sy), 0.1, 8.0);
        _panX = (ActualWidth - Texture.PixelWidth * _zoom) / 2.0;
        _panY = (ActualHeight - Texture.PixelHeight * _zoom) / 2.0;
        InvalidateVisual();
    }

    public void Refresh() => InvalidateVisual();

    /// <summary>
    /// Extracts the current selection as a Bgra32 byte buffer. If a Lasso polygon is active,
    /// pixels outside the lasso are masked out to transparent.
    /// </summary>
    public byte[]? ExtractSelectedPixelsBgra(out int width, out int height)
    {
        width = 0;
        height = 0;
        if (Texture == null || Selection.Width <= 0 || Selection.Height <= 0)
            return null;

        if (Selection.X < 0 || Selection.Y < 0 ||
            Selection.X + Selection.Width > Texture.PixelWidth ||
            Selection.Y + Selection.Height > Texture.PixelHeight)
            return null;

        width = Selection.Width;
        height = Selection.Height;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        Texture.CopyPixels(Selection, pixels, stride, 0);

        if (LassoPoints.Count >= 3)
        {
            int ox = Selection.X;
            int oy = Selection.Y;
            for (int py = 0; py < height; py++)
            {
                double ty = oy + py + 0.5;
                int rowOff = py * stride;
                for (int px = 0; px < width; px++)
                {
                    double tx = ox + px + 0.5;
                    if (!IsPointInPolygon(tx, ty, LassoPoints))
                    {
                        int idx = rowOff + px * 4;
                        pixels[idx] = 0;
                        pixels[idx + 1] = 0;
                        pixels[idx + 2] = 0;
                        pixels[idx + 3] = 0;
                    }
                }
            }
        }

        return pixels;
    }

    public BitmapSource? ExtractSelectedBitmap()
    {
        var pixels = ExtractSelectedPixelsBgra(out int w, out int h);
        if (pixels == null || w <= 0 || h <= 0) return null;
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static bool IsPointInPolygon(double x, double y, List<Point> poly)
    {
        bool inside = false;
        int n = poly.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = poly[i].X, yi = poly[i].Y;
            double xj = poly[j].X, yj = poly[j].Y;

            bool intersect = ((yi > y) != (yj > y)) &&
                             (x < (xj - xi) * (y - yi) / ((yj - yi) + 1e-12) + xi);
            if (intersect)
                inside = !inside;
        }
        return inside;
    }

    private Point ScreenToTexture(Point screen) => new((screen.X - _panX) / _zoom, (screen.Y - _panY) / _zoom);
    private Point TextureToScreen(Point tex) => new(tex.X * _zoom + _panX, tex.Y * _zoom + _panY);

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (Texture != null && _panX == 0 && _panY == 0)
            FitToView();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 22, 27)), null, new Rect(0, 0, ActualWidth, ActualHeight));

        if (Texture == null)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var ft = new FormattedText(
                "Click 'Load Packed Texture...' to open a sprite sheet,\nthen use Rectangle or Lasso to pick pieces for your bones.",
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                13,
                new SolidColorBrush(Color.FromRgb(157, 165, 180)),
                dpi)
            { TextAlignment = TextAlignment.Center };

            dc.DrawText(ft, new Point(ActualWidth / 2.0, ActualHeight / 2.0 - 20));
            return;
        }

        var texRectScreen = new Rect(_panX, _panY, Texture.PixelWidth * _zoom, Texture.PixelHeight * _zoom);

        dc.DrawRectangle(_checkerBrush, new Pen(new SolidColorBrush(Color.FromRgb(70, 78, 92)), 1.0), texRectScreen);

        RenderOptions.SetBitmapScalingMode(this, _zoom >= 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        dc.DrawImage(Texture, texRectScreen);

        var labelDpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI SemiBold");

        // Previously sliced regions
        var existingPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 152, 195, 121)), 1.5)
        {
            DashStyle = DashStyles.Dash
        };
        var existingFill = new SolidColorBrush(Color.FromArgb(30, 152, 195, 121));

        foreach (var reg in ExistingRegions)
        {
            var r = new Rect(
                _panX + reg.Rect.X * _zoom,
                _panY + reg.Rect.Y * _zoom,
                reg.Rect.Width * _zoom,
                reg.Rect.Height * _zoom);
            dc.DrawRectangle(existingFill, existingPen, r);

            var ft = new FormattedText(reg.Label, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, typeface, 10.5, Brushes.White, labelDpi);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(180, 35, 55, 40)), null,
                new Rect(r.X, Math.Max(0, r.Y - ft.Height - 2), ft.Width + 6, ft.Height + 2));
            dc.DrawText(ft, new Point(r.X + 3, Math.Max(0, r.Y - ft.Height - 1)));
        }

        // Active Lasso Polygon
        if (LassoPoints.Count >= 2)
        {
            var geo = new StreamGeometry();
            bool closed = _dragMode != DragMode.SelectLasso && LassoPoints.Count >= 3;
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(TextureToScreen(LassoPoints[0]), closed, closed);
                for (int i = 1; i < LassoPoints.Count; i++)
                    ctx.LineTo(TextureToScreen(LassoPoints[i]), true, false);
            }
            geo.Freeze();

            dc.DrawGeometry(
                closed ? new SolidColorBrush(Color.FromArgb(55, 74, 158, 255)) : null,
                new Pen(new SolidColorBrush(Color.FromRgb(255, 224, 102)), 2.0),
                geo);
        }

        // Active selection bounding rectangle
        if (Selection.Width > 0 && Selection.Height > 0)
        {
            var selScreen = new Rect(
                _panX + Selection.X * _zoom,
                _panY + Selection.Y * _zoom,
                Selection.Width * _zoom,
                Selection.Height * _zoom);

            bool hasLasso = LassoPoints.Count >= 3;
            var rectPen = hasLasso
                ? new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 224, 102)), 1.0) { DashStyle = DashStyles.Dash }
                : new Pen(new SolidColorBrush(Color.FromRgb(255, 224, 102)), 2.0);
            var rectFill = hasLasso ? null : new SolidColorBrush(Color.FromArgb(45, 74, 158, 255));

            dc.DrawRectangle(rectFill, rectPen, selScreen);

            string badge = hasLasso
                ? $"Lasso: {Selection.Width} × {Selection.Height} px"
                : $"{Selection.Width} × {Selection.Height} px";
            var ft = new FormattedText(badge, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, typeface, 11, Brushes.White, labelDpi);
            double bx = selScreen.X;
            double by = selScreen.Bottom + 4;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(210, 30, 35, 45)), null,
                new Rect(bx, by, ft.Width + 10, ft.Height + 4), 3, 3);
            dc.DrawText(ft, new Point(bx + 5, by + 2));
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (Texture == null) return;

        var pos = e.GetPosition(this);
        _lastMouseScreen = pos;

        if (e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle ||
            (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            _dragMode = DragMode.Pan;
            CaptureMouse();
            Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left)
        {
            var startTex = ClampToTexture(ScreenToTexture(pos));
            if (ToolMode == SlicerToolMode.Lasso)
            {
                _dragMode = DragMode.SelectLasso;
                LassoPoints.Clear();
                LassoPoints.Add(startTex);
                Selection = Int32Rect.Empty;
            }
            else
            {
                _dragMode = DragMode.SelectRect;
                LassoPoints.Clear();
                _dragStartTex = startTex;
                Selection = new Int32Rect((int)_dragStartTex.X, (int)_dragStartTex.Y, 0, 0);
            }

            CaptureMouse();
            Cursor = Cursors.Cross;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Texture == null) return;

        var pos = e.GetPosition(this);

        if (_dragMode == DragMode.Pan)
        {
            var delta = pos - _lastMouseScreen;
            _panX += delta.X;
            _panY += delta.Y;
            _lastMouseScreen = pos;
            InvalidateVisual();
        }
        else if (_dragMode == DragMode.SelectRect)
        {
            var curTex = ClampToTexture(ScreenToTexture(pos));
            int x1 = (int)Math.Floor(Math.Min(_dragStartTex.X, curTex.X));
            int y1 = (int)Math.Floor(Math.Min(_dragStartTex.Y, curTex.Y));
            int x2 = (int)Math.Ceiling(Math.Max(_dragStartTex.X, curTex.X));
            int y2 = (int)Math.Ceiling(Math.Max(_dragStartTex.Y, curTex.Y));

            x1 = Math.Clamp(x1, 0, Texture.PixelWidth);
            y1 = Math.Clamp(y1, 0, Texture.PixelHeight);
            x2 = Math.Clamp(x2, 0, Texture.PixelWidth);
            y2 = Math.Clamp(y2, 0, Texture.PixelHeight);

            Selection = new Int32Rect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
            SelectionChanged?.Invoke(Selection);
            InvalidateVisual();
        }
        else if (_dragMode == DragMode.SelectLasso)
        {
            var curTex = ClampToTexture(ScreenToTexture(pos));
            if (LassoPoints.Count == 0 || (curTex - LassoPoints[^1]).Length >= 1.2)
            {
                LassoPoints.Add(curTex);
                UpdateLassoBoundingRect();
                InvalidateVisual();
            }
        }

        _lastMouseScreen = pos;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragMode == DragMode.SelectLasso)
        {
            UpdateLassoBoundingRect();
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            SelectionChanged?.Invoke(Selection);
            InvalidateVisual();
            return;
        }

        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            SelectionChanged?.Invoke(Selection);
        }
    }

    private void UpdateLassoBoundingRect()
    {
        if (Texture == null || LassoPoints.Count < 3)
        {
            Selection = Int32Rect.Empty;
            return;
        }

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var p in LassoPoints)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }

        int x1 = Math.Clamp((int)Math.Floor(minX), 0, Texture.PixelWidth);
        int y1 = Math.Clamp((int)Math.Floor(minY), 0, Texture.PixelHeight);
        int x2 = Math.Clamp((int)Math.Ceiling(maxX), 0, Texture.PixelWidth);
        int y2 = Math.Clamp((int)Math.Ceiling(maxY), 0, Texture.PixelHeight);

        Selection = new Int32Rect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Texture == null) return;

        var mouse = e.GetPosition(this);
        var texBefore = ScreenToTexture(mouse);

        double factor = e.Delta > 0 ? 1.18 : 1.0 / 1.18;
        _zoom = Math.Clamp(_zoom * factor, 0.1, 16.0);

        var screenAfter = TextureToScreen(texBefore);
        _panX += mouse.X - screenAfter.X;
        _panY += mouse.Y - screenAfter.Y;

        InvalidateVisual();
        e.Handled = true;
    }

    private Point ClampToTexture(Point pt)
    {
        if (Texture == null) return pt;
        return new Point(
            Math.Clamp(pt.X, 0, Texture.PixelWidth),
            Math.Clamp(pt.Y, 0, Texture.PixelHeight));
    }
}
