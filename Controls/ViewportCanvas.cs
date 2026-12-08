using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BoneAnim2D.Engine;
using BoneAnim2D.Models;

namespace BoneAnim2D.Controls;

public class ViewportCanvas : FrameworkElement
{
    public ProjectData? Project { get; set; }
    public AnimationClip? ActiveClip { get; set; }
    public double CurrentTime { get; set; }
    public bool IsSetupMode { get; set; } = true;
    public string? SelectedBoneId { get; set; }
    public string? SelectedSpriteId { get; set; }

    public bool ShowBones { get; set; } = true;
    public bool ShowGrid { get; set; } = true;
    public bool ShowBoneNames { get; set; } = true;
    public bool TextureFiltering { get; set; } = false;
    public bool LivePixelArtFx { get; set; } = false;
    public bool ShowOnionSkin { get; set; } = false;
    public bool ShowGroundLine { get; set; } = true;
    public bool ShowExportFrame { get; set; } = true;
    public bool ShowSpriteSelectionBox { get; set; } = true;
    public double SpriteSelectionBoxPadding { get; set; } = 0.0;
    public bool EditSpriteGizmo { get; set; } = false;
    public System.Windows.Media.Imaging.BitmapSource? ReferenceImage { get; set; }
    public double ReferenceOpacity { get; set; } = 0.35;
    public string? SelectedIkId { get; set; }

    // Mesh & Weight visualization + painting
    public bool ShowMeshOverlay { get; set; } = true;
    public bool IsWeightPaintMode { get; set; } = false;
    public string? ActiveWeightBoneId { get; set; }
    public double WeightBrushRadius { get; set; } = 32.0;
    public double WeightBrushStrength { get; set; } = 0.25;

    // Camera state (world coordinates at center of viewport)
    public double CameraX { get; set; } = 0;
    public double CameraY { get; set; } = -40;
    public double Zoom { get; set; } = 1.6;

    public event Action<string?>? BoneSelected;
    public event Action? PoseDragStarted;
    public event Action<Bone, LocalPose, double?>? BonePoseChanged;
    public event Action<IkConstraint, Point>? IkTargetChanged;
    public event Action<string?>? IkSelected;
    public event Action<SpriteAttachment, double, double, bool>? SpriteTransformChanged;
    public event Action? WeightPaintStarted;
    public event Action? WeightsChanged;

    private Dictionary<string, WorldBoneTransform> _cachedTransforms = new();
    private DeformedMeshResult? _selectedSpriteMesh;

    private enum DragMode { None, Pan, MoveBone, RotateBone, PaintWeight, DragIkTarget, MoveSpriteOffset, MoveSpritePivot }
    private DragMode _dragMode = DragMode.None;
    private Point _lastMouseScreen;
    private Point _hoverMouseScreen;
    private bool _isMouseInside;
    private IkConstraint? _dragIk;
    private SpriteAttachment? _dragSprite;
    private Point _dragSpriteStartOffset;
    private Point _dragSpriteStartBoneLocalMouse;
    private Matrix _dragSpriteInvBoneWorld;
    private Bone? _dragBone;
    private WorldBoneTransform? _dragStartTransform;
    private double _dragStartMouseAngle;
    private double _dragStartLocalRotation;
    private Point _dragStartLocalPos;
    private Point _dragStartParentLocalMouse;

    public ViewportCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public void ResetCamera()
    {
        CameraX = 0;
        CameraY = -40;
        Zoom = 1.6;
        InvalidateVisual();
    }

    public void Refresh()
    {
        InvalidateVisual();
    }

    private Matrix GetWorldToScreenMatrix()
    {
        var m = Matrix.Identity;
        m.Translate(-CameraX, -CameraY);
        m.Scale(Zoom, Zoom);
        m.Translate(ActualWidth / 2.0, ActualHeight / 2.0);
        return m;
    }

    private Point ScreenToWorld(Point screenPt)
    {
        var m = GetWorldToScreenMatrix();
        if (m.HasInverse)
        {
            m.Invert();
            return m.Transform(screenPt);
        }
        return screenPt;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        // Background
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22, 24, 29)), null, new Rect(0, 0, ActualWidth, ActualHeight));

        if (ActualWidth <= 0 || ActualHeight <= 0)
            return;

        var worldToScreen = GetWorldToScreenMatrix();

        if (ShowGrid)
        {
            DrawGrid(dc, worldToScreen);
        }

        if (Project == null)
            return;

        // Reference background image overlay
        if (ReferenceImage != null)
        {
            dc.PushOpacity(Math.Clamp(ReferenceOpacity, 0.05, 1.0));
            dc.PushTransform(new MatrixTransform(worldToScreen));
            double rw = ReferenceImage.PixelWidth;
            double rh = ReferenceImage.PixelHeight;
            dc.DrawImage(ReferenceImage, new Rect(-rw / 2.0, -rh / 2.0 - 40.0, rw, rh));
            dc.Pop();
            dc.Pop();
        }

        // Ground line
        if (ShowGroundLine)
        {
            DrawGroundLine(dc, worldToScreen);
        }

        // Export Frame Reference Box
        if (ShowExportFrame)
        {
            DrawExportFrameOverlay(dc, worldToScreen);
        }

        // Onion Skinning (previous & next ghost frames in Animate Mode)
        if (ShowOnionSkin && !IsSetupMode && ActiveClip != null)
        {
            DrawOnionSkins(dc, worldToScreen);
        }

        _cachedTransforms = SkeletonSolver.Solve(Project, ActiveClip, CurrentTime, IsSetupMode);

        // Draw Sprites in world space
        if (!TextureFiltering || LivePixelArtFx)
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            var crisp = CrispSpriteRasterizer.RenderWorldSpacePixelArt(Project, ActiveClip, CurrentTime, IsSetupMode, LivePixelArtFx);
            if (crisp.HasValue)
            {
                dc.PushTransform(new MatrixTransform(worldToScreen));
                dc.DrawImage(crisp.Value.Bitmap, crisp.Value.WorldRect);
                dc.Pop();
            }
        }
        else
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            dc.PushTransform(new MatrixTransform(worldToScreen));
            SpritesheetExporter.DrawSprites(dc, Project, _cachedTransforms, null, true, ActiveClip, CurrentTime, IsSetupMode);
            dc.Pop();
        }

        // Draw constant-thickness screen-space selection indicator (never scales with sprite scale!)
        if (ShowSpriteSelectionBox)
        {
            DrawSelectedSpriteIndicator(dc, worldToScreen);
        }

        // Draw Mesh Wireframe, Weight Heatmap & Influence Capsule for selected mesh sprite
        _selectedSpriteMesh = null;
        if (ShowMeshOverlay || IsWeightPaintMode)
        {
            DrawSelectedSpriteMeshOverlay(dc, worldToScreen);
        }

        // Draw Direct Sprite Offset & Pivot Gizmo
        if (EditSpriteGizmo)
        {
            DrawSpriteEditGizmo(dc, worldToScreen);
        }

        // Draw Bones in screen space (constant crisp stroke thickness regardless of zoom)
        if (ShowBones)
        {
            DrawBones(dc, worldToScreen);
            DrawIkTargets(dc, worldToScreen);
        }

        // Draw Weight Paint Brush cursor
        if (IsWeightPaintMode && _isMouseInside)
        {
            double rScreen = WeightBrushRadius * Zoom;
            bool erase = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            var brushPen = new Pen(new SolidColorBrush(erase ? Color.FromRgb(224, 108, 117) : Color.FromRgb(255, 224, 102)), 1.5)
            {
                DashStyle = DashStyles.Dash
            };
            dc.DrawEllipse(null, brushPen, _hoverMouseScreen, rScreen, rScreen);
        }

        // Mode indicator badge in top-left
        DrawModeBadge(dc);
    }

    private void DrawGrid(DrawingContext dc, Matrix worldToScreen)
    {
        var topLeft = ScreenToWorld(new Point(0, 0));
        var bottomRight = ScreenToWorld(new Point(ActualWidth, ActualHeight));

        double step = 50.0;
        if (Zoom < 0.5) step = 100.0;
        else if (Zoom > 3.0) step = 25.0;

        var minorPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 130, 145, 170)), 1.0);
        var axisXPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 224, 108, 117)), 1.2);
        var axisYPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 152, 195, 121)), 1.2);

        double startX = Math.Floor(topLeft.X / step) * step;
        for (double x = startX; x <= bottomRight.X; x += step)
        {
            var p1 = worldToScreen.Transform(new Point(x, topLeft.Y));
            var p2 = worldToScreen.Transform(new Point(x, bottomRight.Y));
            dc.DrawLine(Math.Abs(x) < 0.001 ? axisYPen : minorPen, p1, p2);
        }

        double startY = Math.Floor(topLeft.Y / step) * step;
        for (double y = startY; y <= bottomRight.Y; y += step)
        {
            var p1 = worldToScreen.Transform(new Point(topLeft.X, y));
            var p2 = worldToScreen.Transform(new Point(bottomRight.X, y));
            dc.DrawLine(Math.Abs(y) < 0.001 ? axisXPen : minorPen, p1, p2);
        }
    }

    private void DrawGroundLine(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null) return;
        double gy = worldToScreen.Transform(new Point(0, Project.GroundY)).Y;
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(160, 229, 192, 123)), 1.5)
        {
            DashStyle = DashStyles.Dash
        };
        dc.DrawLine(pen, new Point(0, gy), new Point(ActualWidth, gy));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText("GROUND", System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI SemiBold"), 9.5,
            new SolidColorBrush(Color.FromArgb(180, 229, 192, 123)), dpi);
        dc.DrawText(ft, new Point(8, gy - 14));
    }

    private void DrawExportFrameOverlay(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project?.ExportSettings == null) return;
        var s = Project.ExportSettings;

        double zoom = Math.Max(0.05, s.Zoom);
        double fw = Math.Clamp(s.FrameWidth, 16, 2048);
        double fh = Math.Clamp(s.FrameHeight, 16, 2048);
        double camX = s.CameraX - s.CharacterOffsetX;
        double camY = s.CameraY - s.CharacterOffsetY;

        double worldW = fw / zoom;
        double worldH = fh / zoom;
        var tl = worldToScreen.Transform(new Point(camX - worldW / 2.0, camY - worldH / 2.0));
        var br = worldToScreen.Transform(new Point(camX + worldW / 2.0, camY + worldH / 2.0));
        var rect = new Rect(
            Math.Min(tl.X, br.X),
            Math.Min(tl.Y, br.Y),
            Math.Max(2.0, Math.Abs(br.X - tl.X)),
            Math.Max(2.0, Math.Abs(br.Y - tl.Y)));

        var framePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 198, 120, 221)), 1.5)
        {
            DashStyle = DashStyles.Dash
        };
        var cornerPen = new Pen(new SolidColorBrush(Color.FromRgb(198, 120, 221)), 2.5);
        dc.DrawRectangle(null, framePen, rect);

        // Crisp corner L-brackets
        double cl = Math.Min(12.0, Math.Min(rect.Width, rect.Height) * 0.25);
        dc.DrawLine(cornerPen, rect.TopLeft, new Point(rect.Left + cl, rect.Top));
        dc.DrawLine(cornerPen, rect.TopLeft, new Point(rect.Left, rect.Top + cl));
        dc.DrawLine(cornerPen, rect.TopRight, new Point(rect.Right - cl, rect.Top));
        dc.DrawLine(cornerPen, rect.TopRight, new Point(rect.Right, rect.Top + cl));
        dc.DrawLine(cornerPen, rect.BottomLeft, new Point(rect.Left + cl, rect.Bottom));
        dc.DrawLine(cornerPen, rect.BottomLeft, new Point(rect.Left, rect.Bottom - cl));
        dc.DrawLine(cornerPen, rect.BottomRight, new Point(rect.Right - cl, rect.Bottom));
        dc.DrawLine(cornerPen, rect.BottomRight, new Point(rect.Right, rect.Bottom - cl));

        var pa = s.PixelArt ?? new PixelArtSettings();
        string label = pa.Enabled && pa.PixelScale > 1
            ? $"EXPORT FRAME  {s.FrameWidth}×{s.FrameHeight}  (Pixel Grid: {Math.Max(8, s.FrameWidth / pa.PixelScale)}×{Math.Max(8, s.FrameHeight / pa.PixelScale)})"
            : $"EXPORT FRAME  {s.FrameWidth}×{s.FrameHeight}";

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(label, System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI SemiBold"), 10.0,
            new SolidColorBrush(Color.FromRgb(220, 165, 240)), dpi);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(180, 24, 26, 31)), null,
            new Rect(rect.Left, rect.Top - ft.Height - 4, ft.Width + 8, ft.Height + 2));
        dc.DrawText(ft, new Point(rect.Left + 4, rect.Top - ft.Height - 3));
    }

    private void DrawOnionSkins(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null || ActiveClip == null) return;
        double frameStep = 1.0 / Math.Max(1, ActiveClip.Fps);

        var offsets = new[]
        {
            (-2, 0.14, Color.FromArgb(120, 224, 108, 117)),
            (-1, 0.26, Color.FromArgb(170, 224, 108, 117)),
            ( 1, 0.26, Color.FromArgb(170, 152, 195, 121)),
            ( 2, 0.14, Color.FromArgb(120, 152, 195, 121))
        };

        foreach (var (df, opacity, boneTint) in offsets)
        {
            double t = CurrentTime + df * frameStep;
            if (t < 0.0 || t > ActiveClip.Duration) continue;

            var ghostTransforms = SkeletonSolver.Solve(Project, ActiveClip, t, isSetupMode: false);

            dc.PushOpacity(opacity);
            dc.PushTransform(new MatrixTransform(worldToScreen));
            SpritesheetExporter.DrawSprites(dc, Project, ghostTransforms, null, TextureFiltering, ActiveClip, t, isSetupMode: false);
            dc.Pop();
            dc.Pop();

            // Subtle tinted ghost bones so prev (red) vs next (green) is unmistakable
            var ghostPen = new Pen(new SolidColorBrush(boneTint), 1.4);
            foreach (var bone in Project.Bones)
            {
                if (!ghostTransforms.TryGetValue(bone.Id, out var tf)) continue;
                var p0 = worldToScreen.Transform(tf.WorldOrigin);
                var p1 = worldToScreen.Transform(tf.WorldTip);
                dc.DrawLine(ghostPen, p0, p1);
            }
        }
    }

    private void DrawIkTargets(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null || Project.IkConstraints.Count == 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI SemiBold");

        foreach (var ik in Project.IkConstraints)
        {
            if (!ik.Enabled) continue;
            var (targetWorld, _) = SkeletonSolver.EvaluateIkTarget(ik, ActiveClip, CurrentTime, IsSetupMode);
            var st = worldToScreen.Transform(targetWorld);
            bool isSel = ik.Id == SelectedIkId;

            if (_cachedTransforms.TryGetValue(ik.LowerBoneId, out var loTf))
            {
                var tipScreen = worldToScreen.Transform(loTf.WorldTip);
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(130, 86, 182, 194)), 1.2) { DashStyle = DashStyles.Dot },
                    tipScreen, st);
            }

            Color strokeCol = isSel ? Color.FromRgb(255, 224, 102) : Color.FromRgb(86, 182, 194);
            var pen = new Pen(new SolidColorBrush(strokeCol), 2.0);
            double r = isSel ? 9.0 : 7.5;

            // Crosshair diamond
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(st.X, st.Y - r), true, true);
                ctx.LineTo(new Point(st.X + r, st.Y), true, false);
                ctx.LineTo(new Point(st.X, st.Y + r), true, false);
                ctx.LineTo(new Point(st.X - r, st.Y), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(90, strokeCol.R, strokeCol.G, strokeCol.B)), pen, geo);
            dc.DrawLine(pen, new Point(st.X - r - 3, st.Y), new Point(st.X + r + 3, st.Y));
            dc.DrawLine(pen, new Point(st.X, st.Y - r - 3), new Point(st.X, st.Y + r + 3));

            var ft = new FormattedText($"IK:{ik.Name}", System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, typeface, 10.5, new SolidColorBrush(strokeCol), dpi);
            dc.DrawText(ft, new Point(st.X + r + 5, st.Y - 7));
        }
    }

    private void DrawSelectedSpriteIndicator(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null || string.IsNullOrEmpty(SelectedSpriteId)) return;
        var spr = Project.Sprites.FirstOrDefault(s => s.Id == SelectedSpriteId);
        if (spr == null || !SkeletonSolver.EvaluateSpriteVisibility(spr, ActiveClip, CurrentTime, IsSetupMode)) return;
        var img = ProjectSerializer.GetSpriteImage(spr);
        if (img == null) return;

        // Constant 1.5px screen-space stroke thickness — completely independent of sprite scale or zoom!
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(229, 192, 123)), 1.5)
        {
            DashStyle = DashStyles.Dash
        };
        double pad = SpriteSelectionBoxPadding;

        if (spr.UseMeshDeform && spr.Bindings.Count > 0)
        {
            var mesh = MeshDeformer.ComputeDeformedMesh(spr, img, _cachedTransforms);
            var tl = worldToScreen.Transform(mesh.WorldBounds.TopLeft);
            var br = worldToScreen.Transform(mesh.WorldBounds.BottomRight);
            var rect = new Rect(
                Math.Min(tl.X, br.X) - pad,
                Math.Min(tl.Y, br.Y) - pad,
                Math.Max(2, Math.Abs(br.X - tl.X) + pad * 2),
                Math.Max(2, Math.Abs(br.Y - tl.Y) + pad * 2));
            dc.DrawRectangle(null, pen, rect);
            return;
        }

        // Compute oriented 4 corners in screen space, then offset outward by constant screen-pixel padding
        var sprScreen = Matrix.Multiply(SpritesheetExporter.GetSpriteWorldMatrix(spr, img, _cachedTransforms, ActiveClip, CurrentTime, IsSetupMode), worldToScreen);
        var p0 = sprScreen.Transform(new Point(0, 0));
        var p1 = sprScreen.Transform(new Point(img.PixelWidth, 0));
        var p2 = sprScreen.Transform(new Point(img.PixelWidth, img.PixelHeight));
        var p3 = sprScreen.Transform(new Point(0, img.PixelHeight));

        if (Math.Abs(pad) > 0.01)
        {
            var uAxis = p1 - p0;
            if (uAxis.Length > 1e-4) uAxis.Normalize();
            var vAxis = p3 - p0;
            if (vAxis.Length > 1e-4) vAxis.Normalize();

            p0 = p0 - uAxis * pad - vAxis * pad;
            p1 = p1 + uAxis * pad - vAxis * pad;
            p2 = p2 + uAxis * pad + vAxis * pad;
            p3 = p3 - uAxis * pad + vAxis * pad;
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(p0, false, true);
            ctx.LineTo(p1, true, false);
            ctx.LineTo(p2, true, false);
            ctx.LineTo(p3, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    private void DrawSpriteEditGizmo(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null || string.IsNullOrEmpty(SelectedSpriteId)) return;
        var spr = Project.Sprites.FirstOrDefault(s => s.Id == SelectedSpriteId);
        if (spr == null) return;
        var img = ProjectSerializer.GetSpriteImage(spr);
        if (img == null) return;

        var sprWorld = SpritesheetExporter.GetSpriteWorldMatrix(spr, img, _cachedTransforms, ActiveClip, CurrentTime, IsSetupMode);
        var pivotWorld = sprWorld.Transform(new Point(spr.PivotX * img.PixelWidth, spr.PivotY * img.PixelHeight));
        var pivotScreen = worldToScreen.Transform(pivotWorld);

        var pen = new Pen(new SolidColorBrush(Color.FromRgb(239, 125, 87)), 2.0);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(120, 239, 125, 87)), pen, pivotScreen, 7, 7);
        dc.DrawLine(pen, new Point(pivotScreen.X - 11, pivotScreen.Y), new Point(pivotScreen.X + 11, pivotScreen.Y));
        dc.DrawLine(pen, new Point(pivotScreen.X, pivotScreen.Y - 11), new Point(pivotScreen.X, pivotScreen.Y + 11));
    }

    private void DrawBones(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null) return;

        var typeface = new Typeface("Segoe UI");
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Draw parent-child dashed connector lines first
        var linkPen = new Pen(new SolidColorBrush(Color.FromArgb(90, 180, 190, 210)), 1.0)
        {
            DashStyle = DashStyles.Dot
        };
        foreach (var bone in Project.Bones)
        {
            if (!bone.Visible || string.IsNullOrEmpty(bone.ParentId)) continue;
            var parentBone = Project.Bones.FirstOrDefault(b => b.Id == bone.ParentId);
            if (parentBone != null && !parentBone.Visible) continue;
            if (!_cachedTransforms.TryGetValue(bone.Id, out var tf)) continue;
            if (!_cachedTransforms.TryGetValue(bone.ParentId, out var parentTf)) continue;

            var pOrigin = worldToScreen.Transform(parentTf.WorldOrigin);
            var cOrigin = worldToScreen.Transform(tf.WorldOrigin);
            dc.DrawLine(linkPen, pOrigin, cOrigin);
        }

        // Draw bones
        foreach (var bone in Project.Bones)
        {
            if (!bone.Visible) continue;
            if (!_cachedTransforms.TryGetValue(bone.Id, out var tf)) continue;

            bool isSelected = bone.Id == SelectedBoneId;
            var sOrigin = worldToScreen.Transform(tf.WorldOrigin);
            var sTip = worldToScreen.Transform(tf.WorldTip);

            Color baseColor = ParseColor(bone.ColorHex, Color.FromRgb(74, 158, 255));
            Color strokeColor = isSelected ? Color.FromRgb(255, 224, 102) : baseColor;
            Color fillColor = isSelected
                ? Color.FromArgb(130, 255, 224, 102)
                : Color.FromArgb(85, baseColor.R, baseColor.G, baseColor.B);

            var dir = sTip - sOrigin;
            double len = dir.Length;
            if (len > 2.0)
            {
                var unit = dir / len;
                var perp = new Vector(-unit.Y, unit.X);
                double width = Math.Clamp(len * 0.14, 4.0, 10.0);
                var shoulder = sOrigin + unit * Math.Min(len * 0.22, 16.0);

                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(sOrigin, true, true);
                    ctx.LineTo(shoulder + perp * width, true, false);
                    ctx.LineTo(sTip, true, false);
                    ctx.LineTo(shoulder - perp * width, true, false);
                }
                geo.Freeze();

                dc.DrawGeometry(
                    new SolidColorBrush(fillColor),
                    new Pen(new SolidColorBrush(strokeColor), isSelected ? 2.2 : 1.5),
                    geo);
            }

            // Origin joint handle (drag to move)
            double jointRadius = isSelected ? 6.0 : 4.5;
            dc.DrawEllipse(
                new SolidColorBrush(isSelected ? Color.FromRgb(255, 224, 102) : Color.FromRgb(30, 34, 42)),
                new Pen(new SolidColorBrush(strokeColor), 2.0),
                sOrigin, jointRadius, jointRadius);

            // Tip handle (drag to rotate)
            if (isSelected)
            {
                dc.DrawEllipse(
                    new SolidColorBrush(Color.FromRgb(74, 158, 255)),
                    new Pen(Brushes.White, 1.5),
                    sTip, 5.0, 5.0);
            }

            // Bone name label
            if (ShowBoneNames)
            {
                var ft = new FormattedText(
                    bone.Name,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    11,
                    isSelected ? Brushes.White : new SolidColorBrush(Color.FromArgb(190, 220, 225, 235)),
                    dpi);
                dc.DrawText(ft, new Point(sOrigin.X + 8, sOrigin.Y - 16));
            }
        }
    }

    private void DrawSelectedSpriteMeshOverlay(DrawingContext dc, Matrix worldToScreen)
    {
        if (Project == null || string.IsNullOrEmpty(SelectedSpriteId)) return;
        var spr = Project.Sprites.FirstOrDefault(s => s.Id == SelectedSpriteId);
        if (spr == null || !spr.UseMeshDeform || spr.Bindings.Count == 0) return;

        var img = ProjectSerializer.GetSpriteImage(spr);
        if (img == null) return;

        var mesh = MeshDeformer.ComputeDeformedMesh(spr, img, _cachedTransforms);
        _selectedSpriteMesh = mesh;

        string? weightBoneId = ActiveWeightBoneId ?? SelectedBoneId ?? spr.Bindings[0].BoneId;
        int activeBindingIdx = spr.Bindings.FindIndex(b => b.BoneId == weightBoneId);
        if (activeBindingIdx < 0) activeBindingIdx = 0;

        // 1. Draw Weight Area Influence Capsule for active bound bone
        var activeBinding = spr.Bindings[activeBindingIdx];
        if (_cachedTransforms.TryGetValue(activeBinding.BoneId, out var boneTf))
        {
            var p0 = worldToScreen.Transform(boneTf.WorldOrigin);
            var p1 = worldToScreen.Transform(boneTf.WorldTip);
            double rScreen = Math.Max(4.0, activeBinding.InfluenceRadius * Zoom);

            var capsulePen = new Pen(new SolidColorBrush(Color.FromArgb(140, 86, 182, 194)), rScreen * 2.0)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var capsuleOutlinePen = new Pen(new SolidColorBrush(Color.FromArgb(190, 86, 182, 194)), 1.5)
            {
                DashStyle = DashStyles.Dash
            };
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(24, 86, 182, 194)), rScreen * 2.0)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            }, p0, p1);

            dc.DrawEllipse(null, capsuleOutlinePen, p0, rScreen, rScreen);
            dc.DrawEllipse(null, capsuleOutlinePen, p1, rScreen, rScreen);
            _ = capsulePen;
        }

        // 2. Draw Deformed Wireframe Grid
        var wirePen = new Pen(new SolidColorBrush(Color.FromArgb(115, 230, 233, 239)), 0.9);
        int cols = mesh.Cols;
        int rows = mesh.Rows;
        int stride = cols + 1;

        for (int r = 0; r <= rows; r++)
        {
            for (int c = 0; c <= cols; c++)
            {
                int i = r * stride + c;
                var sp = worldToScreen.Transform(mesh.Positions[i]);
                if (c < cols)
                {
                    var spRight = worldToScreen.Transform(mesh.Positions[i + 1]);
                    dc.DrawLine(wirePen, sp, spRight);
                }
                if (r < rows)
                {
                    var spDown = worldToScreen.Transform(mesh.Positions[i + stride]);
                    dc.DrawLine(wirePen, sp, spDown);
                }
            }
        }

        // 3. Draw Vertex Weight Heatmap Dots
        for (int i = 0; i < mesh.Positions.Length; i++)
        {
            double w = Math.Clamp(mesh.Weights[i, activeBindingIdx], 0.0, 1.0);
            var sp = worldToScreen.Transform(mesh.Positions[i]);
            Color heat = WeightToHeatColor(w);
            double dotR = IsWeightPaintMode ? 4.0 : 3.0;
            dc.DrawEllipse(new SolidColorBrush(heat), new Pen(Brushes.Black, 0.7), sp, dotR, dotR);
        }
    }

    private static Color WeightToHeatColor(double w)
    {
        // Blue (0) -> Cyan/Green (0.5) -> Yellow/Red (1.0)
        if (w < 0.5)
        {
            double t = w * 2.0;
            return Color.FromRgb((byte)(50 * t), (byte)(120 + 135 * t), (byte)(255 * (1.0 - t * 0.5)));
        }
        else
        {
            double t = (w - 0.5) * 2.0;
            return Color.FromRgb((byte)(50 + 205 * t), (byte)(255 * (1.0 - t * 0.55)), (byte)(120 * (1.0 - t)));
        }
    }

    private void DrawModeBadge(DrawingContext dc)
    {
        string text = IsWeightPaintMode
            ? "WEIGHT PAINT MODE  (Drag: Add Weight | Shift+Drag: Erase)"
            : EditSpriteGizmo
                ? "SPRITE GIZMO MODE  (Drag Orange Crosshair: Pivot | Drag Sprite: Offset)"
                : (IsSetupMode
                    ? "SETUP MODE  (Edit Rest Pose & Rig)"
                    : "ANIMATE MODE  (Pose & Keyframe)");
        var bg = IsWeightPaintMode
            ? new SolidColorBrush(Color.FromArgb(220, 168, 98, 200))
            : EditSpriteGizmo
                ? new SolidColorBrush(Color.FromArgb(220, 210, 110, 60))
                : (IsSetupMode
                    ? new SolidColorBrush(Color.FromArgb(200, 52, 101, 164))
                    : new SolidColorBrush(Color.FromArgb(200, 196, 77, 86)));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI SemiBold"),
            11.5,
            Brushes.White,
            dpi);

        var rect = new Rect(12, 10, ft.Width + 18, ft.Height + 8);
        dc.DrawRoundedRectangle(bg, null, rect, 4, 4);
        dc.DrawText(ft, new Point(rect.X + 9, rect.Y + 4));
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var pos = e.GetPosition(this);
        _lastMouseScreen = pos;

        if (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Right ||
            (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            _dragMode = DragMode.Pan;
            CaptureMouse();
            Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && IsWeightPaintMode && Project != null)
        {
            _dragMode = DragMode.PaintWeight;
            WeightPaintStarted?.Invoke();
            ApplyWeightBrushAt(pos);
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // Direct Sprite Pivot / Offset Gizmo interaction
        if (e.ChangedButton == MouseButton.Left && EditSpriteGizmo && Project != null && !string.IsNullOrEmpty(SelectedSpriteId))
        {
            var spr = Project.Sprites.FirstOrDefault(s => s.Id == SelectedSpriteId);
            var img = spr != null ? ProjectSerializer.GetSpriteImage(spr) : null;
            if (spr != null && img != null)
            {
                var worldToScreen = GetWorldToScreenMatrix();
                var sprWorld = SpritesheetExporter.GetSpriteWorldMatrix(spr, img, _cachedTransforms, ActiveClip, CurrentTime, IsSetupMode);
                var pivotScreen = worldToScreen.Transform(sprWorld.Transform(new Point(spr.PivotX * img.PixelWidth, spr.PivotY * img.PixelHeight)));

                _dragSprite = spr;
                var (curOffX, curOffY, _, _) = SkeletonSolver.EvaluateSpriteTransform(spr, ActiveClip, CurrentTime, IsSetupMode);
                _dragSpriteStartOffset = new Point(curOffX, curOffY);
                Matrix boneWorld = (!string.IsNullOrEmpty(spr.BoneId) && _cachedTransforms.TryGetValue(spr.BoneId, out var btf))
                    ? btf.WorldMatrix : Matrix.Identity;
                _dragSpriteInvBoneWorld = boneWorld;
                if (_dragSpriteInvBoneWorld.HasInverse) _dragSpriteInvBoneWorld.Invert();
                _dragSpriteStartBoneLocalMouse = _dragSpriteInvBoneWorld.Transform(ScreenToWorld(pos));

                _dragMode = (pos - pivotScreen).Length <= 14.0 ? DragMode.MoveSpritePivot : DragMode.MoveSpriteOffset;
                PoseDragStarted?.Invoke();
                CaptureMouse();
                e.Handled = true;
                return;
            }
        }

        // Check IK target handles first when bones are visible
        if (e.ChangedButton == MouseButton.Left && Project != null && ShowBones && Project.IkConstraints.Count > 0)
        {
            var worldToScreen = GetWorldToScreenMatrix();
            foreach (var ik in Project.IkConstraints)
            {
                if (!ik.Enabled) continue;
                var (tWorld, _) = SkeletonSolver.EvaluateIkTarget(ik, ActiveClip, CurrentTime, IsSetupMode);
                var tScreen = worldToScreen.Transform(tWorld);
                if ((pos - tScreen).Length <= 13.0)
                {
                    SelectedIkId = ik.Id;
                    IkSelected?.Invoke(ik.Id);
                    _dragIk = ik;
                    _dragMode = DragMode.DragIkTarget;
                    PoseDragStarted?.Invoke();
                    CaptureMouse();
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
        }

        if (e.ChangedButton == MouseButton.Left && Project != null && ShowBones)
        {
            var hit = HitTestBone(pos);
            if (hit.bone != null)
            {
                SelectedBoneId = hit.bone.Id;
                BoneSelected?.Invoke(hit.bone.Id);

                _dragBone = hit.bone;
                _dragStartTransform = _cachedTransforms[hit.bone.Id];
                _dragMode = hit.mode;
                PoseDragStarted?.Invoke();

                var worldMouse = ScreenToWorld(pos);
                var origin = _dragStartTransform.WorldOrigin;
                _dragStartMouseAngle = Math.Atan2(worldMouse.Y - origin.Y, worldMouse.X - origin.X) * 180.0 / Math.PI;
                _dragStartLocalRotation = _dragStartTransform.Local.Rotation;
                _dragStartLocalPos = new Point(_dragStartTransform.Local.X, _dragStartTransform.Local.Y);

                // Mouse position in parent's local space for clean translation dragging
                var invParent = _dragStartTransform.ParentWorldMatrix;
                if (invParent.HasInverse) invParent.Invert();
                _dragStartParentLocalMouse = invParent.Transform(worldMouse);

                CaptureMouse();
                InvalidateVisual();
                e.Handled = true;
            }
            else
            {
                SelectedBoneId = null;
                BoneSelected?.Invoke(null);
                InvalidateVisual();
            }
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _isMouseInside = true;
        if (IsWeightPaintMode) InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _isMouseInside = false;
        if (IsWeightPaintMode) InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        _hoverMouseScreen = pos;

        if (_dragMode == DragMode.PaintWeight)
        {
            ApplyWeightBrushAt(pos);
            InvalidateVisual();
            return;
        }

        if (_dragMode == DragMode.DragIkTarget && _dragIk != null)
        {
            var wm = ScreenToWorld(pos);
            IkTargetChanged?.Invoke(_dragIk, new Point(Math.Round(wm.X, 2), Math.Round(wm.Y, 2)));
            InvalidateVisual();
            return;
        }

        if ((_dragMode == DragMode.MoveSpriteOffset || _dragMode == DragMode.MoveSpritePivot) && _dragSprite != null)
        {
            var img = ProjectSerializer.GetSpriteImage(_dragSprite);
            if (img != null)
            {
                var wm = ScreenToWorld(pos);
                if (_dragMode == DragMode.MoveSpriteOffset)
                {
                    var curBoneLocal = _dragSpriteInvBoneWorld.Transform(wm);
                    var delta = curBoneLocal - _dragSpriteStartBoneLocalMouse;
                    double newOffX = Math.Round(_dragSpriteStartOffset.X + delta.X, 2);
                    double newOffY = Math.Round(_dragSpriteStartOffset.Y + delta.Y, 2);
                    SpriteTransformChanged?.Invoke(_dragSprite, newOffX, newOffY, true);
                }
                else
                {
                    // Convert mouse world pos into sprite pixel UV space (0..1)
                    var sprWorld = SpritesheetExporter.GetSpriteWorldMatrix(_dragSprite, img, _cachedTransforms, ActiveClip, CurrentTime, IsSetupMode);
                    if (sprWorld.HasInverse)
                    {
                        var invSpr = sprWorld;
                        invSpr.Invert();
                        var px = invSpr.Transform(wm);
                        double newPx = Math.Clamp(Math.Round(px.X / img.PixelWidth, 3), 0.0, 1.0);
                        double newPy = Math.Clamp(Math.Round(px.Y / img.PixelHeight, 3), 0.0, 1.0);

                        // Compensate OffsetX/Y so the sprite stays visually stationary as pivot moves
                        var newWorldPivot = sprWorld.Transform(new Point(newPx * img.PixelWidth, newPy * img.PixelHeight));
                        var newBoneLocalPivot = _dragSpriteInvBoneWorld.Transform(newWorldPivot);
                        _dragSprite.PivotX = newPx;
                        _dragSprite.PivotY = newPy;
                        double newOffX = Math.Round(newBoneLocalPivot.X, 2);
                        double newOffY = Math.Round(newBoneLocalPivot.Y, 2);
                        SpriteTransformChanged?.Invoke(_dragSprite, newOffX, newOffY, false);
                    }
                }
                InvalidateVisual();
            }
            return;
        }

        if (_dragMode == DragMode.Pan)
        {
            var delta = pos - _lastMouseScreen;
            CameraX -= delta.X / Zoom;
            CameraY -= delta.Y / Zoom;
            _lastMouseScreen = pos;
            InvalidateVisual();
            return;
        }

        if (_dragBone != null && _dragStartTransform != null)
        {
            var worldMouse = ScreenToWorld(pos);

            if (_dragMode == DragMode.MoveBone)
            {
                var invParent = _dragStartTransform.ParentWorldMatrix;
                if (invParent.HasInverse) invParent.Invert();
                var curParentLocal = invParent.Transform(worldMouse);
                var delta = curParentLocal - _dragStartParentLocalMouse;

                var newPose = _dragStartTransform.Local;
                newPose.X = Math.Round(_dragStartLocalPos.X + delta.X, 2);
                newPose.Y = Math.Round(_dragStartLocalPos.Y + delta.Y, 2);

                BonePoseChanged?.Invoke(_dragBone, newPose, null);
                InvalidateVisual();
            }
            else if (_dragMode == DragMode.RotateBone)
            {
                var origin = _dragStartTransform.WorldOrigin;
                double curAngle = Math.Atan2(worldMouse.Y - origin.Y, worldMouse.X - origin.X) * 180.0 / Math.PI;
                double deltaAngle = curAngle - _dragStartMouseAngle;

                var newPose = _dragStartTransform.Local;
                newPose.Rotation = Math.Round(NormalizeAngle(_dragStartLocalRotation + deltaAngle), 2);

                double? newLen = null;
                if (IsSetupMode && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    var invParent = _dragStartTransform.ParentWorldMatrix;
                    if (invParent.HasInverse) invParent.Invert();
                    var localOrigin = invParent.Transform(origin);
                    var localMouse = invParent.Transform(worldMouse);
                    newLen = Math.Max(8.0, Math.Round((localMouse - localOrigin).Length, 1));
                }

                BonePoseChanged?.Invoke(_dragBone, newPose, newLen);
                InvalidateVisual();
            }
        }

        _lastMouseScreen = pos;
        if (IsWeightPaintMode) InvalidateVisual();
    }

    private void ApplyWeightBrushAt(Point screenPt)
    {
        if (Project == null || string.IsNullOrEmpty(SelectedSpriteId) || _selectedSpriteMesh == null) return;
        var spr = Project.Sprites.FirstOrDefault(s => s.Id == SelectedSpriteId);
        if (spr == null || !spr.UseMeshDeform || spr.Bindings.Count == 0) return;

        string? boneId = ActiveWeightBoneId ?? SelectedBoneId ?? spr.Bindings[0].BoneId;
        int bIdx = spr.Bindings.FindIndex(b => b.BoneId == boneId);
        if (bIdx < 0) return;

        var worldMouse = ScreenToWorld(screenPt);
        bool erase = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        double radius = Math.Max(4.0, WeightBrushRadius);
        double strength = Math.Clamp(WeightBrushStrength, 0.02, 1.0);
        bool anyChanged = false;

        for (int i = 0; i < _selectedSpriteMesh.Positions.Length; i++)
        {
            double dist = (_selectedSpriteMesh.Positions[i] - worldMouse).Length;
            if (dist > radius) continue;

            double falloff = 1.0 - (dist / radius);
            double curW = _selectedSpriteMesh.Weights[i, bIdx];
            double delta = strength * falloff * (erase ? -1.0 : 1.0);
            double nextW = Math.Clamp(curW + delta, 0.0, 1.0);

            var existing = spr.PaintedWeights.FirstOrDefault(p => p.VertexIndex == i && p.BoneId == boneId);
            if (existing != null)
            {
                existing.Weight = Math.Round(nextW, 4);
            }
            else
            {
                spr.PaintedWeights.Add(new VertexWeightPaint
                {
                    VertexIndex = i,
                    BoneId = boneId!,
                    Weight = Math.Round(nextW, 4)
                });
            }
            anyChanged = true;
        }

        if (anyChanged)
        {
            WeightsChanged?.Invoke();
            InvalidateVisual();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _dragBone = null;
            _dragIk = null;
            _dragSprite = null;
            _dragStartTransform = null;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var mouseScreen = e.GetPosition(this);
        var worldBefore = ScreenToWorld(mouseScreen);

        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        Zoom = Math.Clamp(Zoom * factor, 0.15, 12.0);

        var worldAfter = ScreenToWorld(mouseScreen);
        CameraX += worldBefore.X - worldAfter.X;
        CameraY += worldBefore.Y - worldAfter.Y;

        InvalidateVisual();
        e.Handled = true;
    }

    private (Bone? bone, DragMode mode) HitTestBone(Point screenPt)
    {
        if (Project == null) return (null, DragMode.None);

        var worldToScreen = GetWorldToScreenMatrix();

        // Check selected bone handles first so it's easy to manipulate
        if (!string.IsNullOrEmpty(SelectedBoneId))
        {
            var selBone = Project.Bones.FirstOrDefault(b => b.Id == SelectedBoneId);
            if (selBone != null && selBone.Visible && _cachedTransforms.TryGetValue(selBone.Id, out var stf))
            {
                var sOrigin = worldToScreen.Transform(stf.WorldOrigin);
                var sTip = worldToScreen.Transform(stf.WorldTip);

                if ((screenPt - sTip).Length <= 11.0)
                    return (selBone, DragMode.RotateBone);
                if ((screenPt - sOrigin).Length <= 11.0)
                    return (selBone, DragMode.MoveBone);
            }
        }

        // Check all bone origins, tips, and bodies (reverse order so children on top hit first)
        Bone? bestBone = null;
        DragMode bestMode = DragMode.None;
        double bestDist = 14.0;

        for (int i = Project.Bones.Count - 1; i >= 0; i--)
        {
            var bone = Project.Bones[i];
            if (!bone.Visible) continue;
            if (!_cachedTransforms.TryGetValue(bone.Id, out var tf)) continue;

            var sOrigin = worldToScreen.Transform(tf.WorldOrigin);
            var sTip = worldToScreen.Transform(tf.WorldTip);

            double dOrigin = (screenPt - sOrigin).Length;
            if (dOrigin < 10.0)
                return (bone, DragMode.MoveBone);

            double dTip = (screenPt - sTip).Length;
            if (dTip < 10.0)
                return (bone, DragMode.RotateBone);

            double dSeg = DistanceToSegment(screenPt, sOrigin, sTip);
            if (dSeg < bestDist)
            {
                bestDist = dSeg;
                bestBone = bone;
                bestMode = DragMode.RotateBone;
            }
        }

        return (bestBone, bestMode);
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        double lenSq = ab.LengthSquared;
        if (lenSq < 1e-6) return (p - a).Length;
        double t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lenSq, 0.0, 1.0);
        var proj = new Point(a.X + t * ab.X, a.Y + t * ab.Y);
        return (p - proj).Length;
    }

    private static double NormalizeAngle(double deg)
    {
        deg %= 360.0;
        if (deg > 180.0) deg -= 360.0;
        if (deg < -180.0) deg += 360.0;
        return deg;
    }

    private static Color ParseColor(string hex, Color fallback)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return fallback;
        }
    }
}
