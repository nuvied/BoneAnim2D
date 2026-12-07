using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BoneAnim2D.Models;

namespace BoneAnim2D.Controls;

public record SelectedKeyRef(string BoneId, BoneKeyframe Keyframe);

public class TimelineControl : FrameworkElement
{
    public ProjectData? Project { get; set; }
    public AnimationClip? ActiveClip { get; set; }
    public double CurrentTime { get; set; }
    public string? SelectedBoneId { get; set; }

    public List<SelectedKeyRef> SelectedKeyframes { get; } = new();
    public BoneKeyframe? SelectedKeyframe => SelectedKeyframes.LastOrDefault()?.Keyframe;

    public event Action<double>? TimeScrubbed;
    public event Action<string?>? BoneSelected;
    public event Action<string?, BoneKeyframe?>? KeyframeSelectionChanged;
    public event Action? KeyframeDragStarted;
    public event Action? KeyframesModified;

    private const double HeaderWidth = 140.0;
    private const double RulerHeight = 24.0;
    private const double RowHeight = 22.0;
    private const double RightMargin = 16.0;

    private double _scrollY;

    private enum DragMode { None, Scrub, MoveKeys, Marquee }
    private DragMode _dragMode = DragMode.None;
    private Point _dragStartScreen;
    private Point _dragCurrentScreen;
    private double _dragAnchorStartTime;
    private List<(BoneTrack Track, BoneKeyframe Key, double OrigTime)> _dragInitialKeys = new();
    private bool _dragUndoRecorded;

    public TimelineControl()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public void Refresh() => InvalidateVisual();

    public void ClearKeySelection()
    {
        SelectedKeyframes.Clear();
        InvalidateVisual();
    }

    public void SetSingleKeySelection(string boneId, BoneKeyframe kf)
    {
        SelectedKeyframes.Clear();
        SelectedKeyframes.Add(new SelectedKeyRef(boneId, kf));
        InvalidateVisual();
    }

    private bool IsKeySelected(BoneKeyframe kf)
    {
        return SelectedKeyframes.Any(s => ReferenceEquals(s.Keyframe, kf));
    }

    private double TrackAreaWidth => Math.Max(40.0, ActualWidth - HeaderWidth - RightMargin);
    private double Duration => Math.Max(0.01, ActiveClip?.Duration ?? 1.0);

    private double TimeToX(double time)
    {
        return HeaderWidth + (Math.Clamp(time, 0.0, Duration) / Duration) * TrackAreaWidth;
    }

    private double XToTime(double x)
    {
        double ratio = Math.Clamp((x - HeaderWidth) / TrackAreaWidth, 0.0, 1.0);
        double t = ratio * Duration;
        if (ActiveClip != null && ActiveClip.Fps > 0)
        {
            double frameStep = 1.0 / ActiveClip.Fps;
            t = Math.Round(t / frameStep) * frameStep;
        }
        return Math.Clamp(Math.Round(t, 4), 0.0, Duration);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        // Background
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 26, 31)), null, new Rect(0, 0, w, h));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI");

        // Header column background
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(33, 37, 43)), null, new Rect(0, 0, HeaderWidth, h));

        // Ruler background
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(38, 43, 51)), null, new Rect(0, 0, w, RulerHeight));

        // Ruler label
        var headerText = new FormattedText("BONES / TRACKS", System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI SemiBold"), 10.5,
            new SolidColorBrush(Color.FromRgb(157, 165, 180)), dpi);
        dc.DrawText(headerText, new Point(10, 5));

        // Loop Section Highlight (Ruler + Track Area)
        if (ActiveClip != null && ActiveClip.UseLoopRange)
        {
            int startF = Math.Clamp(ActiveClip.LoopStartFrame, 0, ActiveClip.TotalFrames);
            int endF = Math.Clamp(ActiveClip.LoopEndFrame, startF, ActiveClip.TotalFrames);
            double x1 = TimeToX(ActiveClip.FrameToTime(startF));
            double x2 = TimeToX(ActiveClip.FrameToTime(endF));

            if (x2 > x1)
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(65, 152, 195, 121)), null,
                    new Rect(x1, 0, x2 - x1, RulerHeight));
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(20, 152, 195, 121)), null,
                    new Rect(x1, RulerHeight, x2 - x1, Math.Max(0, h - RulerHeight)));
            }

            var loopEdgePen = new Pen(new SolidColorBrush(Color.FromRgb(152, 195, 121)), 2.0);
            dc.DrawLine(loopEdgePen, new Point(x1, 0), new Point(x1, h));
            dc.DrawLine(loopEdgePen, new Point(x2, 0), new Point(x2, h));
        }

        // Ruler ticks
        int fps = ActiveClip?.Fps ?? 24;
        int totalFrames = ActiveClip?.TotalFrames ?? 24;
        int tickStep = totalFrames > 120 ? 20 : totalFrames > 60 ? 10 : totalFrames > 30 ? 5 : totalFrames > 15 ? 2 : 1;

        var tickPen = new Pen(new SolidColorBrush(Color.FromRgb(90, 98, 115)), 1.0);
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 120, 130, 150)), 1.0);

        for (int f = 0; f <= totalFrames; f++)
        {
            double t = Math.Min(Duration, f / (double)fps);
            double x = TimeToX(t);
            bool major = (f % tickStep == 0) || f == totalFrames;

            dc.DrawLine(tickPen, new Point(x, major ? 6 : 14), new Point(x, RulerHeight));
            if (major)
            {
                dc.DrawLine(gridPen, new Point(x, RulerHeight), new Point(x, h));
                var ft = new FormattedText($"{f}", System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, typeface, 9.5,
                    new SolidColorBrush(Color.FromRgb(170, 178, 194)), dpi);
                dc.DrawText(ft, new Point(x + 3, 2));
            }
        }

        // Draw bone rows clipped below ruler
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, w, Math.Max(0, h - RulerHeight))));

        if (Project != null)
        {
            var rowBorderPen = new Pen(new SolidColorBrush(Color.FromRgb(40, 45, 54)), 1.0);

            for (int i = 0; i < Project.Bones.Count; i++)
            {
                var bone = Project.Bones[i];
                double y = RulerHeight + i * RowHeight - _scrollY;
                if (y + RowHeight < RulerHeight || y > h) continue;

                bool isSelectedBone = bone.Id == SelectedBoneId;
                var rowBg = isSelectedBone
                    ? new SolidColorBrush(Color.FromArgb(55, 74, 158, 255))
                    : (i % 2 == 0
                        ? new SolidColorBrush(Color.FromArgb(140, 26, 29, 35))
                        : new SolidColorBrush(Color.FromArgb(140, 22, 24, 29)));

                dc.DrawRectangle(rowBg, null, new Rect(HeaderWidth, y, w - HeaderWidth, RowHeight));
                dc.DrawRectangle(isSelectedBone
                        ? new SolidColorBrush(Color.FromRgb(48, 62, 84))
                        : new SolidColorBrush(Color.FromRgb(33, 37, 43)),
                    null, new Rect(0, y, HeaderWidth, RowHeight));
                dc.DrawLine(rowBorderPen, new Point(0, y + RowHeight), new Point(w, y + RowHeight));

                // Bone name
                var nameFt = new FormattedText(bone.Name, System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, typeface, 11,
                    isSelectedBone ? Brushes.White : new SolidColorBrush(Color.FromRgb(205, 212, 224)), dpi);
                dc.DrawText(nameFt, new Point(10, y + 3));

                // Keyframe diamonds
                var track = ActiveClip?.FindTrack(bone.Id);
                if (track != null)
                {
                    foreach (var kf in track.Keyframes)
                    {
                        double kx = TimeToX(kf.Time);
                        double ky = y + RowHeight / 2.0;
                        bool isSelKey = IsKeySelected(kf);

                        DrawDiamond(dc, kx, ky, isSelKey ? 6.0 : 5.0,
                            isSelKey ? Color.FromRgb(255, 224, 102) : Color.FromRgb(74, 158, 255),
                            isSelKey ? Colors.White : Color.FromRgb(24, 26, 31));
                    }
                }
            }

            // Marquee selection box
            if (_dragMode == DragMode.Marquee)
            {
                var marqueeRect = GetMarqueeRect();
                if (marqueeRect.Width > 2 || marqueeRect.Height > 2)
                {
                    dc.DrawRectangle(
                        new SolidColorBrush(Color.FromArgb(45, 74, 158, 255)),
                        new Pen(new SolidColorBrush(Color.FromRgb(74, 158, 255)), 1.2) { DashStyle = DashStyles.Dash },
                        marqueeRect);
                }
            }
        }

        dc.Pop();

        // Separator lines
        var sepPen = new Pen(new SolidColorBrush(Color.FromRgb(58, 64, 76)), 1.0);
        dc.DrawLine(sepPen, new Point(HeaderWidth, 0), new Point(HeaderWidth, h));
        dc.DrawLine(sepPen, new Point(0, RulerHeight), new Point(w, RulerHeight));

        // Playhead line
        double px = TimeToX(CurrentTime);
        var playheadPen = new Pen(new SolidColorBrush(Color.FromRgb(224, 108, 117)), 2.0);
        dc.DrawLine(playheadPen, new Point(px, 0), new Point(px, h));

        // Playhead top cap
        var capGeo = new StreamGeometry();
        using (var ctx = capGeo.Open())
        {
            ctx.BeginFigure(new Point(px - 6, 0), true, true);
            ctx.LineTo(new Point(px + 6, 0), true, false);
            ctx.LineTo(new Point(px + 6, 9), true, false);
            ctx.LineTo(new Point(px, 15), true, false);
            ctx.LineTo(new Point(px - 6, 9), true, false);
        }
        capGeo.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(224, 108, 117)), null, capGeo);
    }

    private Rect GetMarqueeRect()
    {
        double x = Math.Min(_dragStartScreen.X, _dragCurrentScreen.X);
        double y = Math.Min(_dragStartScreen.Y, _dragCurrentScreen.Y);
        double w = Math.Abs(_dragCurrentScreen.X - _dragStartScreen.X);
        double h = Math.Abs(_dragCurrentScreen.Y - _dragStartScreen.Y);
        return new Rect(x, y, w, h);
    }

    private static void DrawDiamond(DrawingContext dc, double cx, double cy, double r, Color fill, Color stroke)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(cx, cy - r), true, true);
            ctx.LineTo(new Point(cx + r, cy), true, false);
            ctx.LineTo(new Point(cx, cy + r), true, false);
            ctx.LineTo(new Point(cx - r, cy), true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(new SolidColorBrush(fill), new Pen(new SolidColorBrush(stroke), 1.2), geo);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton != MouseButton.Left) return;

        var pos = e.GetPosition(this);
        _dragStartScreen = pos;
        _dragCurrentScreen = pos;

        // Clicked on ruler -> scrub
        if (pos.Y <= RulerHeight && pos.X >= HeaderWidth)
        {
            _dragMode = DragMode.Scrub;
            CaptureMouse();
            ScrubTo(pos.X);
            e.Handled = true;
            return;
        }

        if (Project == null) return;

        int rowIdx = (int)Math.Floor((pos.Y - RulerHeight + _scrollY) / RowHeight);
        Bone? clickedBone = (rowIdx >= 0 && rowIdx < Project.Bones.Count) ? Project.Bones[rowIdx] : null;

        // Clicked on bone name header column -> select bone
        if (pos.X < HeaderWidth)
        {
            if (clickedBone != null)
            {
                SelectedBoneId = clickedBone.Id;
                BoneSelected?.Invoke(clickedBone.Id);
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }

        // Check if clicked on a keyframe diamond in the clicked row
        if (clickedBone != null && ActiveClip != null)
        {
            var track = ActiveClip.FindTrack(clickedBone.Id);
            if (track != null)
            {
                foreach (var kf in track.Keyframes)
                {
                    double kx = TimeToX(kf.Time);
                    if (Math.Abs(pos.X - kx) <= 7.0)
                    {
                        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
                        bool alreadySelected = IsKeySelected(kf);

                        if (ctrl)
                        {
                            if (alreadySelected)
                                SelectedKeyframes.RemoveAll(s => ReferenceEquals(s.Keyframe, kf));
                            else
                                SelectedKeyframes.Add(new SelectedKeyRef(clickedBone.Id, kf));
                        }
                        else if (!alreadySelected)
                        {
                            SelectedKeyframes.Clear();
                            SelectedKeyframes.Add(new SelectedKeyRef(clickedBone.Id, kf));
                        }

                        SelectedBoneId = clickedBone.Id;
                        KeyframeSelectionChanged?.Invoke(clickedBone.Id, SelectedKeyframe);

                        // Prepare multi-key drag
                        _dragMode = DragMode.MoveKeys;
                        _dragAnchorStartTime = kf.Time;
                        _dragUndoRecorded = false;
                        _dragInitialKeys = new List<(BoneTrack, BoneKeyframe, double)>();
                        foreach (var sel in SelectedKeyframes)
                        {
                            var tr = ActiveClip.FindTrack(sel.BoneId);
                            if (tr != null)
                                _dragInitialKeys.Add((tr, sel.Keyframe, sel.Keyframe.Time));
                        }

                        CaptureMouse();
                        InvalidateVisual();
                        e.Handled = true;
                        return;
                    }
                }
            }
        }

        // Clicked empty track area -> start marquee (or scrub on click-release if no drag)
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SelectedKeyframes.Clear();
            KeyframeSelectionChanged?.Invoke(clickedBone?.Id, null);
        }

        if (clickedBone != null)
        {
            SelectedBoneId = clickedBone.Id;
            BoneSelected?.Invoke(clickedBone.Id);
        }

        _dragMode = DragMode.Marquee;
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        _dragCurrentScreen = pos;

        if (_dragMode == DragMode.Scrub)
        {
            ScrubTo(pos.X);
        }
        else if (_dragMode == DragMode.MoveKeys && ActiveClip != null && _dragInitialKeys.Count > 0)
        {
            double targetTime = XToTime(pos.X);
            double delta = targetTime - _dragAnchorStartTime;

            // Clamp delta so no selected keyframe leaves [0, Duration]
            double minOrig = _dragInitialKeys.Min(k => k.OrigTime);
            double maxOrig = _dragInitialKeys.Max(k => k.OrigTime);
            delta = Math.Clamp(delta, -minOrig, Duration - maxOrig);

            if (Math.Abs(delta) > 1e-5)
            {
                if (!_dragUndoRecorded)
                {
                    _dragUndoRecorded = true;
                    KeyframeDragStarted?.Invoke();
                }

                double frameStep = 1.0 / Math.Max(1, ActiveClip.Fps);
                var touchedTracks = new HashSet<BoneTrack>();

                foreach (var (track, key, origTime) in _dragInitialKeys)
                {
                    double nt = Math.Round((origTime + delta) / frameStep) * frameStep;
                    key.Time = Math.Clamp(Math.Round(nt, 4), 0.0, Duration);
                    touchedTracks.Add(track);
                }

                foreach (var tr in touchedTracks)
                    tr.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));

                CurrentTime = Math.Clamp(_dragAnchorStartTime + delta, 0.0, Duration);
                TimeScrubbed?.Invoke(CurrentTime);
                KeyframesModified?.Invoke();
                InvalidateVisual();
            }
        }
        else if (_dragMode == DragMode.Marquee)
        {
            UpdateMarqueeSelection();
            InvalidateVisual();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragMode == DragMode.Marquee)
        {
            double dist = (_dragCurrentScreen - _dragStartScreen).Length;
            if (dist < 4.0)
            {
                // Simple click on empty track -> scrub playhead
                ScrubTo(_dragCurrentScreen.X);
            }
            else
            {
                UpdateMarqueeSelection();
                KeyframeSelectionChanged?.Invoke(SelectedBoneId, SelectedKeyframe);
            }
        }

        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _dragInitialKeys.Clear();
            ReleaseMouseCapture();
            InvalidateVisual();
        }
    }

    private void UpdateMarqueeSelection()
    {
        if (Project == null || ActiveClip == null) return;
        var rect = GetMarqueeRect();
        if (rect.Width < 3 && rect.Height < 3) return;

        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            SelectedKeyframes.Clear();

        for (int i = 0; i < Project.Bones.Count; i++)
        {
            var bone = Project.Bones[i];
            double cy = RulerHeight + i * RowHeight - _scrollY + RowHeight / 2.0;
            if (cy < rect.Top - 5 || cy > rect.Bottom + 5) continue;

            var track = ActiveClip.FindTrack(bone.Id);
            if (track == null) continue;

            foreach (var kf in track.Keyframes)
            {
                double cx = TimeToX(kf.Time);
                if (cx >= rect.Left - 5 && cx <= rect.Right + 5)
                {
                    if (!IsKeySelected(kf))
                        SelectedKeyframes.Add(new SelectedKeyRef(bone.Id, kf));
                }
            }
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Project == null) return;
        double maxScroll = Math.Max(0, Project.Bones.Count * RowHeight - (ActualHeight - RulerHeight));
        _scrollY = Math.Clamp(_scrollY - e.Delta * 0.3, 0, maxScroll);
        InvalidateVisual();
        e.Handled = true;
    }

    private void ScrubTo(double x)
    {
        double t = XToTime(x);
        CurrentTime = t;
        TimeScrubbed?.Invoke(t);
        InvalidateVisual();
    }
}
