using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BoneAnim2D.Engine;
using BoneAnim2D.Models;

namespace BoneAnim2D.Dialogs;

public partial class PreviewWindow : Window
{
    private ProjectData _project;
    private AnimationClip? _activeClip;
    private double _currentTime;
    private double _speed = 1.0;
    private bool _isPlaying = true;
    private bool _suppressEvents = true;

    private double _camX = 0;
    private double _camY = -40;
    private double _zoom = 1.8;
    private bool _isPanning;
    private Point _lastMouse;

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _stopwatch = new();
    private double _lastTick;
    private readonly DrawingBrush _checkerBrush;

    public PreviewWindow(ProjectData project, AnimationClip? initialClip, double initialTime)
    {
        InitializeComponent();

        _project = project;
        _activeClip = initialClip ?? project.Animations.FirstOrDefault();
        _currentTime = initialTime;

        // Checkerboard brush
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(36, 40, 48)), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var light = new GeometryGroup();
        light.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
        light.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(48, 53, 64)), null, light));
        _checkerBrush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute
        };
        _checkerBrush.Freeze();

        BgModeCombo.ItemsSource = new[] { "Checker", "Dark", "Light", "Green" };
        BgModeCombo.SelectedIndex = 0;
        ApplyBackground();

        SpeedSpinner.SetValueSilent(_speed);
        ZoomSpinner.SetValueSilent(_zoom);
        PixelScaleSpinner.SetValueSilent(_project.ExportSettings.PixelArt.PixelScale);
        PixelScaleSpinner.IsEnabled = PixelArtFxCheck.IsChecked == true;
        RefreshClips();

        _suppressEvents = false;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Timer_Tick;
        _stopwatch.Start();
        _timer.Start();

        SizeChanged += (_, _) => RenderFrame();
        Closed += (_, _) => _timer.Stop();
    }

    public void UpdateProjectContext(ProjectData project, AnimationClip? mainClip, double mainTime)
    {
        _project = project;
        PixelScaleSpinner.SetValueSilent(_project.ExportSettings.PixelArt.PixelScale);
        RefreshClips(keepSelection: true, fallbackClip: mainClip);

        if (SyncMainCheck.IsChecked == true)
        {
            if (mainClip != null)
            {
                _activeClip = mainClip;
                _suppressEvents = true;
                ClipCombo.SelectedItem = _activeClip;
                _suppressEvents = false;
            }
            _currentTime = mainTime;
        }

        RenderFrame();
    }

    private void RefreshClips(bool keepSelection = false, AnimationClip? fallbackClip = null)
    {
        _suppressEvents = true;
        string? prevId = keepSelection ? _activeClip?.Id : null;
        ClipCombo.ItemsSource = null;
        ClipCombo.ItemsSource = _project.Animations;

        _activeClip = _project.Animations.FirstOrDefault(c => c.Id == prevId)
                      ?? fallbackClip
                      ?? _project.Animations.FirstOrDefault();
        ClipCombo.SelectedItem = _activeClip;
        _suppressEvents = false;
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        double now = _stopwatch.Elapsed.TotalSeconds;
        double dt = (now - _lastTick) * _speed;
        _lastTick = now;

        if (_activeClip != null && _isPlaying && SyncMainCheck.IsChecked != true)
        {
            double rangeStart = _activeClip.UseLoopRange ? _activeClip.FrameToTime(_activeClip.LoopStartFrame) : 0.0;
            double rangeEnd = _activeClip.UseLoopRange
                ? Math.Min(_activeClip.Duration, Math.Max(rangeStart + 1.0 / Math.Max(1, _activeClip.Fps), _activeClip.FrameToTime(_activeClip.LoopEndFrame)))
                : _activeClip.Duration;

            _currentTime += dt;
            if (_currentTime >= rangeEnd)
            {
                double span = Math.Max(0.001, rangeEnd - rangeStart);
                _currentTime = rangeStart + ((_currentTime - rangeStart) % span);
            }
        }

        RenderFrame();
    }

    private void RenderFrame()
    {
        int w = Math.Clamp((int)Math.Floor(PreviewBgBorder.ActualWidth), 32, 1600);
        int h = Math.Clamp((int)Math.Floor(PreviewBgBorder.ActualHeight), 32, 1600);
        if (w <= 32 || h <= 32) return;

        int fps = _activeClip?.Fps ?? 24;
        int totalFrames = _activeClip?.TotalFrames ?? 1;
        int curFrame = (int)Math.Round(_currentTime * fps);
        FrameReadoutText.Text = $"{curFrame}f / {totalFrames}f";

        bool usePixelFx = PixelArtFxCheck.IsChecked == true;
        bool crisp = CrispCheck.IsChecked == true;

        var viewMat = Matrix.Identity;
        viewMat.Translate(-_camX, -_camY);
        viewMat.Scale(_zoom, _zoom);
        viewMat.Translate(w / 2.0, h / 2.0);

        if (usePixelFx)
        {
            var pa = _project.ExportSettings.PixelArt ?? new PixelArtSettings();
            int scale = Math.Clamp(pa.PixelScale, 1, 16);
            int lowW = Math.Max(8, w / scale);
            int lowH = Math.Max(8, h / scale);

            var lowMat = Matrix.Identity;
            lowMat.Translate(-_camX, -_camY);
            lowMat.Scale(_zoom / scale, _zoom / scale);
            lowMat.Translate(lowW / 2.0, lowH / 2.0);

            Color partCol = PixelArtProcessor.TryParseHexColor(pa.OutlineColorHex, out var c)
                ? c : Color.FromRgb(20, 16, 28);

            byte[] lowBuf = CrispSpriteRasterizer.RenderCrispFrame(
                _project, _activeClip, _currentTime, isSetupMode: false,
                lowW, lowH, lowMat,
                alphaThreshold: pa.AlphaThreshold,
                outlineEachPart: pa.OutlineEachPart,
                partOutlineColor: partCol,
                cleanupSettings: pa);

            List<Color>? palette = pa.PaletteMode switch
            {
                PixelPaletteMode.AutoExtract => PixelArtProcessor.ExtractAdaptivePalette(new List<byte[]> { lowBuf }, pa.MaxColors),
                PixelPaletteMode.Preset or PixelPaletteMode.Custom => PixelArtProcessor.GetPreviewPaletteColors(pa),
                _ => null
            };

            PixelArtProcessor.ApplyQuantizationAndOutline(lowBuf, lowW, lowH, pa, palette);
            byte[] upscaled = PixelArtProcessor.UpscaleNearest(lowBuf, lowW, lowH, w, h);

            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, upscaled, w * 4);
            bmp.Freeze();
            PreviewImage.Source = bmp;
            return;
        }

        if (crisp)
        {
            byte[] buf = CrispSpriteRasterizer.RenderCrispFrame(
                _project, _activeClip, _currentTime, isSetupMode: false,
                w, h, viewMat, alphaThreshold: 128,
                cleanupSettings: _project.ExportSettings.PixelArt);
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buf, w * 4);
            bmp.Freeze();
            PreviewImage.Source = bmp;
        }
        else
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new MatrixTransform(viewMat));
                var transforms = SkeletonSolver.Solve(_project, _activeClip, _currentTime, isSetupMode: false);
                SpritesheetExporter.DrawSprites(dc, _project, transforms, null, textureFiltering: true, _activeClip, _currentTime, isSetupMode: false);
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            PreviewImage.Source = rtb;
        }
    }

    private void ApplyBackground()
    {
        string mode = BgModeCombo.SelectedItem as string ?? "Checker";
        PreviewBgBorder.Background = mode switch
        {
            "Dark" => new SolidColorBrush(Color.FromRgb(22, 24, 29)),
            "Light" => new SolidColorBrush(Color.FromRgb(226, 230, 236)),
            "Green" => new SolidColorBrush(Color.FromRgb(0, 177, 64)),
            _ => _checkerBrush
        };
    }

    private void ClipCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (ClipCombo.SelectedItem is AnimationClip clip)
        {
            _activeClip = clip;
            _currentTime = 0.0;
            RenderFrame();
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        _isPlaying = !_isPlaying;
        PlayPauseBtn.Content = _isPlaying ? "⏸ Pause" : "▶ Play";
        _lastTick = _stopwatch.Elapsed.TotalSeconds;
    }

    private void SpeedSpinner_ValueChanged(double val)
    {
        if (_suppressEvents) return;
        _speed = Math.Clamp(val, 0.1, 4.0);
    }

    private void ZoomSpinner_ValueChanged(double val)
    {
        if (_suppressEvents) return;
        _zoom = Math.Clamp(val, 0.25, 10.0);
        RenderFrame();
    }

    private void ResetView_Click(object sender, RoutedEventArgs e)
    {
        _camX = 0;
        _camY = -40;
        _zoom = 1.8;
        ZoomSpinner.SetValueSilent(_zoom);
        RenderFrame();
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        PixelScaleSpinner.IsEnabled = PixelArtFxCheck.IsChecked == true;
        RenderFrame();
    }

    private void PixelScaleSpinner_ValueChanged(double val)
    {
        if (_suppressEvents) return;
        _project.ExportSettings.PixelArt.PixelScale = Math.Clamp((int)Math.Round(val), 1, 16);
        RenderFrame();
    }

    private void TopmostCheck_Changed(object sender, RoutedEventArgs e)
    {
        Topmost = TopmostCheck.IsChecked == true;
    }

    private void BgModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        ApplyBackground();
    }

    private void PreviewBgBorder_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        _zoom = Math.Clamp(Math.Round(_zoom * factor, 2), 0.25, 10.0);
        ZoomSpinner.SetValueSilent(_zoom);
        RenderFrame();
        e.Handled = true;
    }

    private void PreviewBgBorder_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left || e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Right)
        {
            _isPanning = true;
            _lastMouse = e.GetPosition(PreviewBgBorder);
            PreviewBgBorder.CaptureMouse();
            Cursor = Cursors.Hand;
        }
    }

    private void PreviewBgBorder_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning) return;
        var pos = e.GetPosition(PreviewBgBorder);
        var delta = pos - _lastMouse;
        _camX -= delta.X / _zoom;
        _camY -= delta.Y / _zoom;
        _lastMouse = pos;
        RenderFrame();
    }

    private void PreviewBgBorder_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            PreviewBgBorder.ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
        }
    }
}
