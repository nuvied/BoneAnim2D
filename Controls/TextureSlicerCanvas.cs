using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BoneAnim2D.Controls;

public record SlicedRegionOverlay(Int32Rect Rect, string Label);

public class TextureSlicerCanvas : FrameworkElement
{
    public BitmapSource? Texture { get; private set; }
    public Int32Rect Selection { get; set; } = Int32Rect.Empty;
    public List<SlicedRegionOverlay> ExistingRegions { get; } = new();

    public event Action<Int32Rect>? SelectionChanged;

    private double _zoom = 1.0;
    private double _panX = 0.0;
    private double _panY = 0.0;

    private enum DragMode { None, Select, Pan }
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
        FitToView();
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

    private Point ScreenToTexture(Point screen)
    {
        return new Point((screen.X - _panX) / _zoom, (screen.Y - _panY) / _zoom);
    }

    private Point TextureToScreen(Point tex)
    {
        return new Point(tex.X * _zoom + _panX, tex.Y * _zoom + _panY);
    }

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
                "Click 'Load Packed Texture...' to open a sprite sheet,\nthen click & drag to select pieces for your bones.",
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

        // Checkerboard behind texture
        dc.DrawRectangle(_checkerBrush, new Pen(new SolidColorBrush(Color.FromRgb(70, 78, 92)), 1.0), texRectScreen);

        // Draw texture crisp when zoomed in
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

        // Active selection rectangle
        if (Selection.Width > 0 && Selection.Height > 0)
        {
            var selScreen = new Rect(
                _panX + Selection.X * _zoom,
                _panY + Selection.Y * _zoom,
                Selection.Width * _zoom,
                Selection.Height * _zoom);

            dc.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(45, 74, 158, 255)),
                new Pen(new SolidColorBrush(Color.FromRgb(255, 224, 102)), 2.0),
                selScreen);

            // Size badge
            string badge = $"{Selection.Width} × {Selection.Height} px";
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
            _dragMode = DragMode.Select;
            _dragStartTex = ClampToTexture(ScreenToTexture(pos));
            Selection = new Int32Rect((int)_dragStartTex.X, (int)_dragStartTex.Y, 0, 0);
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
        else if (_dragMode == DragMode.Select)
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

        _lastMouseScreen = pos;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            SelectionChanged?.Invoke(Selection);
        }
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
