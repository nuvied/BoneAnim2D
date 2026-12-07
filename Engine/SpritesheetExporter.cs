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
        Dictionary<string, WorldBoneTransform> boneTransforms)
    {
        double w = image.PixelWidth;
        double h = image.PixelHeight;

        var local = Matrix.Identity;
        local.Translate(-sprite.PivotX * w, -sprite.PivotY * h);
        local.Scale(sprite.ScaleX, sprite.ScaleY);
        local.Rotate(sprite.Rotation);
        local.Translate(sprite.OffsetX, sprite.OffsetY);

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
            var img = ProjectSerializer.GetSpriteImage(sprite);
            if (img == null) continue;

            if (sprite.UseMeshDeform && sprite.Bindings.Count > 0)
            {
                var mesh = MeshDeformer.ComputeDeformedMesh(sprite, img, boneTransforms);
                var raster = MeshDeformer.RasterizeMesh(sprite, mesh, img, bilinear: textureFiltering);
                if (raster.HasValue)
                {
                    dc.DrawImage(raster.Value.Bitmap, raster.Value.WorldRect);
                    if (highlightSpriteId == sprite.Id)
                    {
                        var pen = new Pen(new SolidColorBrush(Color.FromRgb(229, 192, 123)), 1.2)
                        {
                            DashStyle = DashStyles.Dash
                        };
                        dc.DrawRectangle(null, pen, raster.Value.WorldRect);
                    }
                }
                continue;
            }

            var worldMat = GetSpriteWorldMatrix(sprite, img, boneTransforms);
            dc.PushTransform(new MatrixTransform(worldMat));
            dc.DrawImage(img, new Rect(0, 0, img.PixelWidth, img.PixelHeight));

            if (highlightSpriteId == sprite.Id)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(229, 192, 123)), 1.5)
                {
                    DashStyle = DashStyles.Dash
                };
                dc.DrawRectangle(null, pen, new Rect(0, 0, img.PixelWidth, img.PixelHeight));
            }

            dc.Pop();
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

                var mat = GetSpriteWorldMatrix(sprite, img, transforms);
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

    public static SpritesheetRenderResult RenderSpritesheet(
        ProjectData project,
        AnimationClip clip,
        ExportSettings settings,
        bool drawFrameGuides = false)
    {
        int fw = Math.Clamp(settings.FrameWidth, 16, 2048);
        int fh = Math.Clamp(settings.FrameHeight, 16, 2048);
        int pad = Math.Clamp(settings.Padding, 0, 64);

        var times = GetSampleTimes(clip, settings.ExportFps);
        int frameCount = times.Count;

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

        double camX = settings.CameraX;
        double camY = settings.CameraY;
        double zoom = Math.Max(0.05, settings.Zoom);

        if (settings.AutoFit)
        {
            var bounds = ComputeAnimationBounds(project, clip, times);
            camX = bounds.X + bounds.Width / 2.0;
            camY = bounds.Y + bounds.Height / 2.0;
            double margin = 0.90;
            double sx = (fw * margin) / Math.Max(1.0, bounds.Width);
            double sy = (fh * margin) / Math.Max(1.0, bounds.Height);
            zoom = Math.Min(sx, sy);
        }

        var pa = settings.PixelArt ?? new PixelArtSettings();
        if (pa.Enabled)
        {
            return RenderPixelArtSpritesheet(project, clip, settings, pa, times, fw, fh, pad, cols, rows, camX, camY, zoom, drawFrameGuides);
        }

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(
            visual,
            settings.TextureFiltering ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);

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

                // Map world (camX, camY) -> center of cell, scaled by zoom
                var viewMat = Matrix.Identity;
                viewMat.Translate(-camX, -camY);
                viewMat.Scale(zoom, zoom);
                viewMat.Translate(cellX + fw / 2.0, cellY + fh / 2.0);

                dc.PushTransform(new MatrixTransform(viewMat));
                var transforms = SkeletonSolver.Solve(project, clip, times[i], isSetupMode: false);
                DrawSprites(dc, project, transforms, null, settings.TextureFiltering, clip, times[i], isSetupMode: false);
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
        double outlinePadScale = pa.OutlineMode != PixelOutlineMode.None
            ? Math.Max(0.75, 1.0 - (pa.OutlineThickness * 2.5) / Math.Min(lowW, lowH))
            : 1.0;
        double lowZoom = (zoom / pixelScale) * outlinePadScale;

        // 1. Render every frame onto low-res pixel grid & apply crisp alpha cutoff
        var frameBuffers = new List<byte[]>(frameCount);
        int lowStride = lowW * 4;

        for (int i = 0; i < frameCount; i++)
        {
            var frameVisual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(frameVisual, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetEdgeMode(frameVisual, EdgeMode.Aliased);

            using (var dc = frameVisual.RenderOpen())
            {
                var viewMat = Matrix.Identity;
                viewMat.Translate(-camX, -camY);
                viewMat.Scale(lowZoom, lowZoom);
                viewMat.Translate(lowW / 2.0, lowH / 2.0);

                dc.PushTransform(new MatrixTransform(viewMat));
                var transforms = SkeletonSolver.Solve(project, clip, times[i], isSetupMode: false);
                DrawSprites(dc, project, transforms, null, textureFiltering: false, clip, times[i], isSetupMode: false);
                dc.Pop();
            }

            var frameRtb = new RenderTargetBitmap(lowW, lowH, 96, 96, PixelFormats.Pbgra32);
            frameRtb.Render(frameVisual);

            byte[] buf = new byte[lowStride * lowH];
            frameRtb.CopyPixels(buf, lowStride, 0);
            PixelArtProcessor.ApplyAlphaThreshold(buf, pa.AlphaThreshold);
            frameBuffers.Add(buf);
        }

        // 2. Resolve palette consistently across all frames
        List<Color>? resolvedPalette = pa.PaletteMode switch
        {
            PixelPaletteMode.AutoExtract => PixelArtProcessor.ExtractAdaptivePalette(frameBuffers, pa.MaxColors),
            PixelPaletteMode.Preset or PixelPaletteMode.Custom => PixelArtProcessor.GetPreviewPaletteColors(pa),
            _ => null
        };

        // 3. Apply quantization, dithering, and crisp pixel outline per frame
        int outFw = pa.UpscaleToFrameSize ? fw : lowW;
        int outFh = pa.UpscaleToFrameSize ? fh : lowH;
        int outPad = pa.UpscaleToFrameSize ? pad : Math.Max(0, pad / Math.Max(1, pixelScale));
        int sheetW = cols * outFw + Math.Max(0, cols - 1) * outPad;
        int sheetH = rows * outFh + Math.Max(0, rows - 1) * outPad;

        var sheetVisual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(sheetVisual, BitmapScalingMode.NearestNeighbor);

        using (var dc = sheetVisual.RenderOpen())
        {
            var guidePen = drawFrameGuides
                ? new Pen(new SolidColorBrush(Color.FromArgb(160, 74, 158, 255)), 1.0) { DashStyle = DashStyles.Dash }
                : null;

            for (int i = 0; i < frameCount; i++)
            {
                byte[] buf = frameBuffers[i];
                PixelArtProcessor.ApplyQuantizationAndOutline(buf, lowW, lowH, pa, resolvedPalette);

                byte[] finalBuf = pa.UpscaleToFrameSize
                    ? PixelArtProcessor.UpscaleNearest(buf, lowW, lowH, outFw, outFh)
                    : buf;

                var frameBmp = BitmapSource.Create(
                    outFw, outFh, 96, 96, PixelFormats.Bgra32, null, finalBuf, outFw * 4);
                frameBmp.Freeze();

                int col = i % cols;
                int row = i / cols;
                double cellX = col * (outFw + outPad);
                double cellY = row * (outFh + outPad);
                var cellRect = new Rect(cellX, cellY, outFw, outFh);

                dc.DrawImage(frameBmp, cellRect);

                if (guidePen != null)
                {
                    dc.DrawRectangle(null, guidePen, cellRect);
                }
            }
        }

        var sheetRtb = new RenderTargetBitmap(sheetW, sheetH, 96, 96, PixelFormats.Pbgra32);
        sheetRtb.Render(sheetVisual);
        sheetRtb.Freeze();

        return new SpritesheetRenderResult(sheetRtb, frameCount, cols, rows, sheetW, sheetH, outFw, outFh, resolvedPalette);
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
