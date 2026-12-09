using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

public record SpritesheetRenderResult(
    RenderTargetBitmap Bitmap,
    int FrameCount,
    int Columns,
    int Rows,
    int SheetWidth,
    int SheetHeight,
    int ActualFrameWidth,
    int ActualFrameHeight,
    List<Color>? ResolvedPalette = null);

public static class SpritesheetExporter
{
    /// <summary>
    /// Computes the full world transform matrix for a sprite attachment (mapping sprite pixel coords [0..W, 0..H] to world space).
    /// </summary>
    public static Matrix GetSpriteWorldMatrix(
        SpriteAttachment sprite,
        BitmapSource image,
        Dictionary<string, WorldBoneTransform> boneTransforms,
        AnimationClip? clip = null,
        double time = 0.0,
        bool isSetupMode = true)
    {
        double w = image.PixelWidth;
        double h = image.PixelHeight;
        var (offX, offY, scaleX, scaleY) = SkeletonSolver.EvaluateSpriteTransform(sprite, clip, time, isSetupMode);

        var local = Matrix.Identity;
        local.Translate(-sprite.PivotX * w, -sprite.PivotY * h);
        local.Scale(scaleX, scaleY);
        local.Rotate(sprite.Rotation);
        local.Translate(offX, offY);

        if (!string.IsNullOrEmpty(sprite.BoneId) && boneTransforms.TryGetValue(sprite.BoneId, out var boneTf))
        {
            return Matrix.Multiply(local, boneTf.WorldMatrix);
        }

        return local;
    }

    /// <summary>
    /// Draws all visible sprites in Z-order onto a DrawingContext in world coordinates.
    /// Supports both rigid bone-attached sprites and 2D skinned mesh-deformed sprites.
    /// </summary>
    public static void DrawSprites(
        DrawingContext dc,
        ProjectData project,
        Dictionary<string, WorldBoneTransform> boneTransforms,
        string? highlightSpriteId = null,
        bool textureFiltering = true,
        AnimationClip? clip = null,
        double time = 0.0,
        bool isSetupMode = true)
    {
        foreach (var sprite in project.Sprites.OrderBy(s => s.ZOrder))
        {
            if (!SkeletonSolver.EvaluateSpriteVisibility(sprite, clip, time, isSetupMode)) continue;
            double alpha = SkeletonSolver.EvaluateSpriteAlpha(sprite, clip, time, isSetupMode);
            if (alpha <= 0.001) continue;

            var img = ProjectSerializer.GetSpriteImage(sprite);
            if (img == null) continue;

            bool pushedOpacity = alpha < 0.999;
            if (pushedOpacity) dc.PushOpacity(alpha);

            if (sprite.UseMeshDeform && sprite.Bindings.Count > 0)
            {
                var mesh = MeshDeformer.ComputeDeformedMesh(sprite, img, boneTransforms);
                var raster = MeshDeformer.RasterizeMesh(sprite, mesh, img, bilinear: textureFiltering);
                if (raster.HasValue)
                {
                    dc.DrawImage(raster.Value.Bitmap, raster.Value.WorldRect);
                }
                if (pushedOpacity) dc.Pop();
                continue;
            }

            var worldMat = GetSpriteWorldMatrix(sprite, img, boneTransforms, clip, time, isSetupMode);
            dc.PushTransform(new MatrixTransform(worldMat));
            dc.DrawImage(img, new Rect(0, 0, img.PixelWidth, img.PixelHeight));
            dc.Pop();

            if (pushedOpacity) dc.Pop();
        }
    }

    /// <summary>
    /// Computes the axis-aligned world-space bounding box of all visible sprites across all exported frames.
    /// </summary>
    public static Rect ComputeAnimationBounds(ProjectData project, AnimationClip clip, List<double> sampleTimes)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        bool any = false;

        foreach (double t in sampleTimes)
        {
            var transforms = SkeletonSolver.Solve(project, clip, t, isSetupMode: false);
            foreach (var sprite in project.Sprites)
            {
                if (!SkeletonSolver.EvaluateSpriteVisibility(sprite, clip, t, isSetupMode: false)) continue;
                var img = ProjectSerializer.GetSpriteImage(sprite);
                if (img == null) continue;

                if (sprite.UseMeshDeform && sprite.Bindings.Count > 0)
                {
                    var mesh = MeshDeformer.ComputeDeformedMesh(sprite, img, transforms);
                    var b = mesh.WorldBounds;
                    if (b.Left < minX) minX = b.Left;
                    if (b.Top < minY) minY = b.Top;
                    if (b.Right > maxX) maxX = b.Right;
                    if (b.Bottom > maxY) maxY = b.Bottom;
                    any = true;
                    continue;
                }

                var mat = GetSpriteWorldMatrix(sprite, img, transforms, clip, t, isSetupMode: false);
                var corners = new[]
                {
                    mat.Transform(new Point(0, 0)),
                    mat.Transform(new Point(img.PixelWidth, 0)),
                    mat.Transform(new Point(img.PixelWidth, img.PixelHeight)),
                    mat.Transform(new Point(0, img.PixelHeight))
                };

                foreach (var c in corners)
                {
                    if (c.X < minX) minX = c.X;
                    if (c.Y < minY) minY = c.Y;
                    if (c.X > maxX) maxX = c.X;
                    if (c.Y > maxY) maxY = c.Y;
                    any = true;
                }
            }
        }

        if (!any)
            return new Rect(-64, -64, 128, 128);

        return new Rect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
    }

    public static List<double> GetSampleTimes(AnimationClip clip, int exportFps)
    {
        int fps = Math.Max(1, exportFps);
        double duration = Math.Max(0.01, clip.Duration);
        int frameCount = Math.Max(1, (int)Math.Round(duration * fps));

        var times = new List<double>(frameCount);
        for (int i = 0; i < frameCount; i++)
        {
            double t = clip.Loop
                ? (i / (double)frameCount) * duration
                : (frameCount == 1 ? 0.0 : (i / (double)(frameCount - 1)) * duration);
            times.Add(t);
        }
        return times;
    }

    /// <summary>
    /// Resolves final export frame dimensions and camera position/zoom based on FitMode and CharacterOffsetX/Y.
    /// </summary>
    public static (int FrameW, int FrameH, double CamX, double CamY, double Zoom) ResolveExportCameraAndFrame(
        ExportSettings settings,
        Rect? animationBounds)
    {
        int fw = Math.Clamp(settings.FrameWidth, 16, 2048);
        int fh = Math.Clamp(settings.FrameHeight, 16, 2048);
        double zoom = Math.Max(0.05, settings.Zoom);
        double camX = settings.CameraX;
        double camY = settings.CameraY;

        if (settings.FitMode == ExportFitMode.ScaleToFit && animationBounds.HasValue)
        {
            var b = animationBounds.Value;
            camX = b.X + b.Width / 2.0;
            camY = b.Y + b.Height / 2.0;
            double margin = 0.90;
            double sx = (fw * margin) / Math.Max(1.0, b.Width);
            double sy = (fh * margin) / Math.Max(1.0, b.Height);
            zoom = Math.Min(sx, sy);
        }
        else if (settings.FitMode == ExportFitMode.ExtendFrameToFit && animationBounds.HasValue)
        {
            var b = animationBounds.Value;
            // Never shrink character: expand FrameWidth/FrameHeight if animation exceeds frame at current zoom!
            int neededW = (int)Math.Ceiling(b.Width * zoom) + 8;
            int neededH = (int)Math.Ceiling(b.Height * zoom) + 8;

            var pa = settings.PixelArt ?? new PixelArtSettings();
            int align = pa.Enabled ? Math.Clamp(pa.PixelScale, 1, 16) : 2;
            neededW = ((neededW + align - 1) / align) * align;
            neededH = ((neededH + align - 1) / align) * align;

            fw = Math.Clamp(Math.Max(fw, neededW), 16, 2048);
            fh = Math.Clamp(Math.Max(fh, neededH), 16, 2048);
            camX = b.X + b.Width / 2.0;
            camY = b.Y + b.Height / 2.0;
        }

        // Apply independent character position tweak (positive CharacterOffsetX moves character right in frame)
        camX -= settings.CharacterOffsetX;
        camY -= settings.CharacterOffsetY;

        return (fw, fh, camX, camY, zoom);
    }

    public static SpritesheetRenderResult RenderSpritesheet(
        ProjectData project,
        AnimationClip clip,
        ExportSettings settings,
        bool drawFrameGuides = false)
    {
        int pad = Math.Clamp(settings.Padding, 0, 64);

        var times = GetSampleTimes(clip, settings.ExportFps);
        int frameCount = times.Count;

        Rect? bounds = settings.FitMode != ExportFitMode.ClipToFrame
            ? ComputeAnimationBounds(project, clip, times)
            : null;
        var (fw, fh, camX, camY, zoom) = ResolveExportCameraAndFrame(settings, bounds);

        int cols, rows;
        switch (settings.Layout)
        {
            case SpritesheetLayout.HorizontalStrip:
                cols = frameCount;
                rows = 1;
                break;
            case SpritesheetLayout.VerticalStrip:
                cols = 1;
                rows = frameCount;
                break;
            default:
                cols = Math.Clamp(settings.GridColumns, 1, frameCount);
                rows = (int)Math.Ceiling(frameCount / (double)cols);
                break;
        }

        int sheetW = cols * fw + Math.Max(0, cols - 1) * pad;
        int sheetH = rows * fh + Math.Max(0, rows - 1) * pad;

        var pa = settings.PixelArt ?? new PixelArtSettings();
        if (pa.Enabled)
        {
            return RenderPixelArtSpritesheet(project, clip, settings, pa, times, fw, fh, pad, cols, rows, camX, camY, zoom, drawFrameGuides);
        }

        // When TextureFiltering is OFF (Crisp mode), bypass WPF DrawingVisual completely
        // and use our true point-sampled CrispSpriteRasterizer so resized/rotated sprites stay 100% razor-sharp!
        if (!settings.TextureFiltering)
        {
            return RenderCrispStandardSpritesheet(project, clip, times, fw, fh, pad, cols, rows, camX, camY, zoom, drawFrameGuides, pa);
        }

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);

        using (var dc = visual.RenderOpen())
        {
            var guidePen = drawFrameGuides
                ? new Pen(new SolidColorBrush(Color.FromArgb(140, 74, 158, 255)), 1.0) { DashStyle = DashStyles.Dash }
                : null;

            for (int i = 0; i < frameCount; i++)
            {
                int col = i % cols;
                int row = i / cols;
                double cellX = col * (fw + pad);
                double cellY = row * (fh + pad);
                var cellRect = new Rect(cellX, cellY, fw, fh);

                dc.PushClip(new RectangleGeometry(cellRect));

                var viewMat = Matrix.Identity;
                viewMat.Translate(-camX, -camY);
                viewMat.Scale(zoom, zoom);
                viewMat.Translate(cellX + fw / 2.0, cellY + fh / 2.0);

                dc.PushTransform(new MatrixTransform(viewMat));
                var transforms = SkeletonSolver.Solve(project, clip, times[i], isSetupMode: false);
                DrawSprites(dc, project, transforms, null, true, clip, times[i], isSetupMode: false);
                dc.Pop();

                dc.Pop();

                if (guidePen != null)
                {
                    dc.DrawRectangle(null, guidePen, cellRect);
                }
            }
        }

        var rtb = new RenderTargetBitmap(sheetW, sheetH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();

        return new SpritesheetRenderResult(rtb, frameCount, cols, rows, sheetW, sheetH, fw, fh);
    }

    private static SpritesheetRenderResult RenderCrispStandardSpritesheet(
        ProjectData project,
        AnimationClip clip,
        List<double> times,
        int fw, int fh, int pad, int cols, int rows,
        double camX, double camY, double zoom,
        bool drawFrameGuides,
        PixelArtSettings? cleanupSettings = null)
    {
        int frameCount = times.Count;
        int sheetW = cols * fw + Math.Max(0, cols - 1) * pad;
        int sheetH = rows * fh + Math.Max(0, rows - 1) * pad;
        byte[] sheetBuf = new byte[sheetW * sheetH * 4];

        var viewMat = Matrix.Identity;
        viewMat.Translate(-camX, -camY);
        viewMat.Scale(zoom, zoom);
        viewMat.Translate(fw / 2.0, fh / 2.0);

        for (int i = 0; i < frameCount; i++)
        {
            byte[] frameBuf = CrispSpriteRasterizer.RenderCrispFrame(
                project, clip, times[i], isSetupMode: false, fw, fh, viewMat,
                alphaThreshold: 128,
                cleanupSettings: cleanupSettings);

            int col = i % cols;
            int row = i / cols;
            BlitBuffer(sheetBuf, sheetW, frameBuf, fw, fh, col * (fw + pad), row * (fh + pad));
        }

        if (drawFrameGuides)
            DrawGuideBoxesOnBuffer(sheetBuf, sheetW, sheetH, frameCount, cols, fw, fh, pad);

        var rtb = CreateRtbFromBgra(sheetBuf, sheetW, sheetH);
        return new SpritesheetRenderResult(rtb, frameCount, cols, rows, sheetW, sheetH, fw, fh);
    }

    private static SpritesheetRenderResult RenderPixelArtSpritesheet(
        ProjectData project,
        AnimationClip clip,
        ExportSettings settings,
        PixelArtSettings pa,
        List<double> times,
        int fw, int fh, int pad, int cols, int rows,
        double camX, double camY, double zoom,
        bool drawFrameGuides)
    {
        int pixelScale = Math.Clamp(pa.PixelScale, 1, 16);
        int lowW = Math.Max(8, fw / pixelScale);
        int lowH = Math.Max(8, fh / pixelScale);
        int frameCount = times.Count;

        // Slightly shrink zoom when outline is enabled so 1..3px outline fits inside cell cleanly
        bool anyOutline = pa.OutlineMode != PixelOutlineMode.None || pa.OutlineEachPart;
        int outlinePx = pa.OutlineMode != PixelOutlineMode.None ? pa.OutlineThickness : 1;
        double outlinePadScale = anyOutline
            ? Math.Max(0.75, 1.0 - (outlinePx * 2.5) / Math.Min(lowW, lowH))
            : 1.0;
        double lowZoom = (zoom / pixelScale) * outlinePadScale;

        var lowViewMat = Matrix.Identity;
        lowViewMat.Translate(-camX, -camY);
        lowViewMat.Scale(lowZoom, lowZoom);
        lowViewMat.Translate(lowW / 2.0, lowH / 2.0);

        Color partOutlineCol = PixelArtProcessor.TryParseHexColor(pa.OutlineColorHex, out var poc)
            ? poc : Color.FromRgb(20, 16, 28);

        // 1. Render every frame onto low-res pixel grid via true point-sampled CrispSpriteRasterizer
        var frameBuffers = new List<byte[]>(frameCount);
        for (int i = 0; i < frameCount; i++)
        {
            byte[] buf = CrispSpriteRasterizer.RenderCrispFrame(
                project, clip, times[i], isSetupMode: false,
                lowW, lowH, lowViewMat,
                alphaThreshold: pa.AlphaThreshold,
                outlineEachPart: pa.OutlineEachPart,
                partOutlineColor: partOutlineCol,
                cleanupSettings: pa);
            frameBuffers.Add(buf);
        }

        // 2. Resolve palette consistently across all frames
        List<Color>? resolvedPalette = pa.PaletteMode switch
        {
            PixelPaletteMode.AutoExtract => PixelArtProcessor.ExtractAdaptivePalette(frameBuffers, pa.MaxColors),
            PixelPaletteMode.Preset or PixelPaletteMode.Custom => PixelArtProcessor.GetPreviewPaletteColors(pa),
            _ => null
        };

        // 3. Apply quantization, shading steps, dithering, and crisp pixel outline per frame
        int outScale = Math.Clamp(pa.OutputScale, 1, 8);
        int outFw = pa.UpscaleToFrameSize ? fw : lowW * outScale;
        int outFh = pa.UpscaleToFrameSize ? fh : lowH * outScale;
        int outPad = pa.UpscaleToFrameSize ? pad : Math.Max(0, pad / Math.Max(1, pixelScale)) * outScale;
        int sheetW = cols * outFw + Math.Max(0, cols - 1) * outPad;
        int sheetH = rows * outFh + Math.Max(0, rows - 1) * outPad;

        byte[] sheetBuf = new byte[sheetW * sheetH * 4];

        for (int i = 0; i < frameCount; i++)
        {
            byte[] buf = frameBuffers[i];
            PixelArtProcessor.ApplyQuantizationAndOutline(buf, lowW, lowH, pa, resolvedPalette);

            byte[] finalBuf = (outFw != lowW || outFh != lowH)
                ? PixelArtProcessor.UpscaleNearest(buf, lowW, lowH, outFw, outFh)
                : buf;

            int col = i % cols;
            int row = i / cols;
            BlitBuffer(sheetBuf, sheetW, finalBuf, outFw, outFh, col * (outFw + outPad), row * (outFh + outPad));
        }

        if (drawFrameGuides)
            DrawGuideBoxesOnBuffer(sheetBuf, sheetW, sheetH, frameCount, cols, outFw, outFh, outPad);

        var sheetRtb = CreateRtbFromBgra(sheetBuf, sheetW, sheetH);
        return new SpritesheetRenderResult(sheetRtb, frameCount, cols, rows, sheetW, sheetH, outFw, outFh, resolvedPalette);
    }

    public record CombinedClipRow(AnimationClip Clip, int RowIndex, List<double> SampleTimes);

    /// <summary>
    /// Renders all animation clips into a single combined spritesheet (1 row per clip).
    /// Shares a unified AutoFit camera & shared AutoExtract palette across every clip.
    /// </summary>
    public static (SpritesheetRenderResult Result, List<CombinedClipRow> ClipRows) RenderAllClipsSpritesheet(
        ProjectData project,
        ExportSettings settings,
        bool drawFrameGuides = false)
    {
        int pad = Math.Clamp(settings.Padding, 0, 64);

        var clipRows = new List<CombinedClipRow>(project.Animations.Count);
        for (int r = 0; r < project.Animations.Count; r++)
        {
            var clip = project.Animations[r];
            clipRows.Add(new CombinedClipRow(clip, r, GetSampleTimes(clip, settings.ExportFps)));
        }

        int rows = Math.Max(1, clipRows.Count);
        int cols = Math.Max(1, clipRows.Max(c => c.SampleTimes.Count));
        int totalFrames = clipRows.Sum(c => c.SampleTimes.Count);

        Rect? combinedBounds = null;
        if (settings.FitMode != ExportFitMode.ClipToFrame)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (var cr in clipRows)
            {
                var b = ComputeAnimationBounds(project, cr.Clip, cr.SampleTimes);
                if (b.Left < minX) minX = b.Left;
                if (b.Top < minY) minY = b.Top;
                if (b.Right > maxX) maxX = b.Right;
                if (b.Bottom > maxY) maxY = b.Bottom;
            }
            if (!double.IsInfinity(minX))
                combinedBounds = new Rect(minX, minY, Math.Max(1.0, maxX - minX), Math.Max(1.0, maxY - minY));
        }

        var (fw, fh, camX, camY, zoom) = ResolveExportCameraAndFrame(settings, combinedBounds);

        var pa = settings.PixelArt ?? new PixelArtSettings();
        if (pa.Enabled)
        {
            int pixelScale = Math.Clamp(pa.PixelScale, 1, 16);
            int lowW = Math.Max(8, fw / pixelScale);
            int lowH = Math.Max(8, fh / pixelScale);

            bool anyOutline = pa.OutlineMode != PixelOutlineMode.None || pa.OutlineEachPart;
            int outlinePx = pa.OutlineMode != PixelOutlineMode.None ? pa.OutlineThickness : 1;
            double outlinePadScale = anyOutline
                ? Math.Max(0.75, 1.0 - (outlinePx * 2.5) / Math.Min(lowW, lowH))
                : 1.0;
            double lowZoom = (zoom / pixelScale) * outlinePadScale;

            var lowViewMat = Matrix.Identity;
            lowViewMat.Translate(-camX, -camY);
            lowViewMat.Scale(lowZoom, lowZoom);
            lowViewMat.Translate(lowW / 2.0, lowH / 2.0);

            Color partOutlineCol = PixelArtProcessor.TryParseHexColor(pa.OutlineColorHex, out var poc)
                ? poc : Color.FromRgb(20, 16, 28);

            var allFrames = new List<(int Row, int Col, byte[] Buf)>(totalFrames);
            foreach (var cr in clipRows)
            {
                for (int c = 0; c < cr.SampleTimes.Count; c++)
                {
                    byte[] buf = CrispSpriteRasterizer.RenderCrispFrame(
                        project, cr.Clip, cr.SampleTimes[c], isSetupMode: false,
                        lowW, lowH, lowViewMat,
                        alphaThreshold: pa.AlphaThreshold,
                        outlineEachPart: pa.OutlineEachPart,
                        partOutlineColor: partOutlineCol,
                        cleanupSettings: pa);
                    allFrames.Add((cr.RowIndex, c, buf));
                }
            }

            List<Color>? resolvedPalette = pa.PaletteMode switch
            {
                PixelPaletteMode.AutoExtract => PixelArtProcessor.ExtractAdaptivePalette(allFrames.Select(f => f.Buf).ToList(), pa.MaxColors),
                PixelPaletteMode.Preset or PixelPaletteMode.Custom => PixelArtProcessor.GetPreviewPaletteColors(pa),
                _ => null
            };

            int outScale = Math.Clamp(pa.OutputScale, 1, 8);
            int outFw = pa.UpscaleToFrameSize ? fw : lowW * outScale;
            int outFh = pa.UpscaleToFrameSize ? fh : lowH * outScale;
            int outPad = pa.UpscaleToFrameSize ? pad : Math.Max(0, pad / Math.Max(1, pixelScale)) * outScale;
            int sheetW = cols * outFw + Math.Max(0, cols - 1) * outPad;
            int sheetH = rows * outFh + Math.Max(0, rows - 1) * outPad;

            byte[] sheetBuf = new byte[sheetW * sheetH * 4];
            foreach (var (r, c, buf) in allFrames)
            {
                PixelArtProcessor.ApplyQuantizationAndOutline(buf, lowW, lowH, pa, resolvedPalette);
                byte[] finalBuf = (outFw != lowW || outFh != lowH)
                    ? PixelArtProcessor.UpscaleNearest(buf, lowW, lowH, outFw, outFh)
                    : buf;
                BlitBuffer(sheetBuf, sheetW, finalBuf, outFw, outFh, c * (outFw + outPad), r * (outFh + outPad));
            }

            if (drawFrameGuides)
                DrawCombinedGuideBoxes(sheetBuf, sheetW, clipRows, outFw, outFh, outPad);

            var rtb = CreateRtbFromBgra(sheetBuf, sheetW, sheetH);
            return (new SpritesheetRenderResult(rtb, totalFrames, cols, rows, sheetW, sheetH, outFw, outFh, resolvedPalette), clipRows);
        }

        int stdSheetW = cols * fw + Math.Max(0, cols - 1) * pad;
        int stdSheetH = rows * fh + Math.Max(0, rows - 1) * pad;

        if (!settings.TextureFiltering)
        {
            byte[] sheetBuf = new byte[stdSheetW * stdSheetH * 4];
            var viewMat = Matrix.Identity;
            viewMat.Translate(-camX, -camY);
            viewMat.Scale(zoom, zoom);
            viewMat.Translate(fw / 2.0, fh / 2.0);

            foreach (var cr in clipRows)
            {
                for (int c = 0; c < cr.SampleTimes.Count; c++)
                {
                    byte[] frameBuf = CrispSpriteRasterizer.RenderCrispFrame(
                        project, cr.Clip, cr.SampleTimes[c], isSetupMode: false, fw, fh, viewMat,
                        alphaThreshold: 128,
                        cleanupSettings: pa);
                    BlitBuffer(sheetBuf, stdSheetW, frameBuf, fw, fh, c * (fw + pad), cr.RowIndex * (fh + pad));
                }
            }

            if (drawFrameGuides)
                DrawCombinedGuideBoxes(sheetBuf, stdSheetW, clipRows, fw, fh, pad);

            var rtb = CreateRtbFromBgra(sheetBuf, stdSheetW, stdSheetH);
            return (new SpritesheetRenderResult(rtb, totalFrames, cols, rows, stdSheetW, stdSheetH, fw, fh), clipRows);
        }

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            var guidePen = drawFrameGuides
                ? new Pen(new SolidColorBrush(Color.FromArgb(140, 74, 158, 255)), 1.0) { DashStyle = DashStyles.Dash }
                : null;

            foreach (var cr in clipRows)
            {
                for (int c = 0; c < cr.SampleTimes.Count; c++)
                {
                    double cellX = c * (fw + pad);
                    double cellY = cr.RowIndex * (fh + pad);
                    var cellRect = new Rect(cellX, cellY, fw, fh);

                    dc.PushClip(new RectangleGeometry(cellRect));
                    var viewMat = Matrix.Identity;
                    viewMat.Translate(-camX, -camY);
                    viewMat.Scale(zoom, zoom);
                    viewMat.Translate(cellX + fw / 2.0, cellY + fh / 2.0);

                    dc.PushTransform(new MatrixTransform(viewMat));
                    var transforms = SkeletonSolver.Solve(project, cr.Clip, cr.SampleTimes[c], isSetupMode: false);
                    DrawSprites(dc, project, transforms, null, true, cr.Clip, cr.SampleTimes[c], isSetupMode: false);
                    dc.Pop();
                    dc.Pop();

                    if (guidePen != null)
                        dc.DrawRectangle(null, guidePen, cellRect);
                }
            }
        }

        var smoothRtb = new RenderTargetBitmap(stdSheetW, stdSheetH, 96, 96, PixelFormats.Pbgra32);
        smoothRtb.Render(visual);
        smoothRtb.Freeze();

        return (new SpritesheetRenderResult(smoothRtb, totalFrames, cols, rows, stdSheetW, stdSheetH, fw, fh), clipRows);
    }

    private static void DrawCombinedGuideBoxes(byte[] buf, int sheetW, List<CombinedClipRow> clipRows, int fw, int fh, int pad)
    {
        foreach (var cr in clipRows)
        {
            for (int c = 0; c < cr.SampleTimes.Count; c++)
            {
                int x0 = c * (fw + pad);
                int y0 = cr.RowIndex * (fh + pad);
                int x1 = x0 + fw - 1;
                int y1 = y0 + fh - 1;

                for (int x = x0; x <= x1; x++)
                {
                    if (((x - x0) & 3) < 2)
                    {
                        SetGuidePixel(buf, sheetW, x, y0);
                        SetGuidePixel(buf, sheetW, x, y1);
                    }
                }
                for (int y = y0; y <= y1; y++)
                {
                    if (((y - y0) & 3) < 2)
                    {
                        SetGuidePixel(buf, sheetW, x0, y);
                        SetGuidePixel(buf, sheetW, x1, y);
                    }
                }
            }
        }
    }

    public static void SaveAllClipsJsonAtlas(
        SpritesheetRenderResult result,
        List<CombinedClipRow> clipRows,
        ExportSettings settings,
        string pngFilePath,
        string jsonFilePath)
    {
        var pa = settings.PixelArt ?? new PixelArtSettings();
        int pad = pa.Enabled && !pa.UpscaleToFrameSize
            ? Math.Max(0, settings.Padding / Math.Max(1, pa.PixelScale)) * Math.Clamp(pa.OutputScale, 1, 8)
            : settings.Padding;
        int fw = result.ActualFrameWidth;
        int fh = result.ActualFrameHeight;
        int durationMs = Math.Max(1, (int)Math.Round(1000.0 / Math.Max(1, settings.ExportFps)));

        var clipsMeta = new List<object>(clipRows.Count);
        var frames = new List<object>(result.FrameCount);

        foreach (var cr in clipRows)
        {
            clipsMeta.Add(new
            {
                name = cr.Clip.Name,
                row = cr.RowIndex,
                frameCount = cr.SampleTimes.Count,
                fps = settings.ExportFps,
                loop = cr.Clip.Loop
            });

            for (int c = 0; c < cr.SampleTimes.Count; c++)
            {
                frames.Add(new
                {
                    clip = cr.Clip.Name,
                    row = cr.RowIndex,
                    index = c,
                    x = c * (fw + pad),
                    y = cr.RowIndex * (fh + pad),
                    w = fw,
                    h = fh,
                    durationMs
                });
            }
        }

        var atlas = new
        {
            meta = new
            {
                app = "BoneAnim2D",
                image = Path.GetFileName(pngFilePath),
                fps = settings.ExportFps,
                frameWidth = fw,
                frameHeight = fh,
                columns = result.Columns,
                rows = result.Rows,
                sheetWidth = result.SheetWidth,
                sheetHeight = result.SheetHeight
            },
            clips = clipsMeta,
            frames
        };

        var json = System.Text.Json.JsonSerializer.Serialize(atlas, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(jsonFilePath, json);
    }

    private static void BlitBuffer(byte[] dst, int dstW, byte[] src, int srcW, int srcH, int offsetX, int offsetY)
    {
        int dstStride = dstW * 4;
        int srcStride = srcW * 4;
        for (int y = 0; y < srcH; y++)
        {
            int dstOff = (offsetY + y) * dstStride + offsetX * 4;
            int srcOff = y * srcStride;
            Buffer.BlockCopy(src, srcOff, dst, dstOff, srcStride);
        }
    }

    private static void DrawGuideBoxesOnBuffer(byte[] buf, int sheetW, int sheetH, int frameCount, int cols, int fw, int fh, int pad)
    {
        for (int i = 0; i < frameCount; i++)
        {
            int col = i % cols;
            int row = i / cols;
            int x0 = col * (fw + pad);
            int y0 = row * (fh + pad);
            int x1 = Math.Min(sheetW - 1, x0 + fw - 1);
            int y1 = Math.Min(sheetH - 1, y0 + fh - 1);

            for (int x = x0; x <= x1; x++)
            {
                if (((x - x0) & 3) < 2)
                {
                    SetGuidePixel(buf, sheetW, x, y0);
                    SetGuidePixel(buf, sheetW, x, y1);
                }
            }
            for (int y = y0; y <= y1; y++)
            {
                if (((y - y0) & 3) < 2)
                {
                    SetGuidePixel(buf, sheetW, x0, y);
                    SetGuidePixel(buf, sheetW, x1, y);
                }
            }
        }
    }

    private static void SetGuidePixel(byte[] buf, int sheetW, int x, int y)
    {
        int idx = (y * sheetW + x) * 4;
        if (buf[idx + 3] == 0)
        {
            buf[idx] = 255;     // B
            buf[idx + 1] = 158; // G
            buf[idx + 2] = 74;  // R
            buf[idx + 3] = 180; // A
        }
    }

    private static RenderTargetBitmap CreateRtbFromBgra(byte[] bgra, int w, int h)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        bmp.Freeze();

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen())
            dc.DrawImage(bmp, new Rect(0, 0, w, h));

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static void SavePng(BitmapSource bitmap, string filePath)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    /// <summary>
    /// Renders individual frames (honoring both Standard and Pixel Art pipelines) for GIF or PNG sequence export.
    /// </summary>
    public static List<BitmapSource> RenderIndividualFrames(
        ProjectData project,
        AnimationClip clip,
        ExportSettings settings)
    {
        var stripSettings = new ExportSettings
        {
            FrameWidth = settings.FrameWidth,
            FrameHeight = settings.FrameHeight,
            ExportFps = settings.ExportFps,
            Layout = SpritesheetLayout.HorizontalStrip,
            GridColumns = 1,
            Padding = 0,
            CameraX = settings.CameraX,
            CameraY = settings.CameraY,
            Zoom = settings.Zoom,
            CharacterOffsetX = settings.CharacterOffsetX,
            CharacterOffsetY = settings.CharacterOffsetY,
            FitMode = settings.FitMode,
            AutoFit = settings.AutoFit,
            TextureFiltering = settings.TextureFiltering,
            PixelArt = settings.PixelArt
        };

        var sheet = RenderSpritesheet(project, clip, stripSettings, drawFrameGuides: false);
        var frames = new List<BitmapSource>(sheet.FrameCount);
        int fw = sheet.ActualFrameWidth;
        int fh = sheet.ActualFrameHeight;

        for (int i = 0; i < sheet.FrameCount; i++)
        {
            var crop = new CroppedBitmap(sheet.Bitmap, new Int32Rect(i * fw, 0, fw, fh));
            crop.Freeze();
            frames.Add(crop);
        }

        return frames;
    }

    /// <summary>
    /// Exports companion JSON atlas metadata (frame rects, FPS, clip name, sheet size) for game engines.
    /// </summary>
    public static void SaveJsonAtlas(
        SpritesheetRenderResult result,
        AnimationClip clip,
        ExportSettings settings,
        string pngFilePath,
        string jsonFilePath)
    {
        var pa = settings.PixelArt ?? new PixelArtSettings();
        int pad = pa.Enabled && !pa.UpscaleToFrameSize
            ? Math.Max(0, settings.Padding / Math.Max(1, pa.PixelScale))
            : settings.Padding;
        int fw = result.ActualFrameWidth;
        int fh = result.ActualFrameHeight;
        int durationMs = Math.Max(1, (int)Math.Round(1000.0 / Math.Max(1, settings.ExportFps)));

        var frames = new List<object>(result.FrameCount);
        for (int i = 0; i < result.FrameCount; i++)
        {
            int col = i % result.Columns;
            int row = i / result.Columns;
            frames.Add(new
            {
                index = i,
                x = col * (fw + pad),
                y = row * (fh + pad),
                w = fw,
                h = fh,
                durationMs
            });
        }

        var atlas = new
        {
            meta = new
            {
                app = "BoneAnim2D",
                image = Path.GetFileName(pngFilePath),
                clip = clip.Name,
                fps = settings.ExportFps,
                loop = clip.Loop,
                frameWidth = fw,
                frameHeight = fh,
                columns = result.Columns,
                rows = result.Rows,
                sheetWidth = result.SheetWidth,
                sheetHeight = result.SheetHeight
            },
            frames
        };

        var json = System.Text.Json.JsonSerializer.Serialize(atlas, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(jsonFilePath, json);
    }
}
