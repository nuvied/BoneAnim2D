using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

/// <summary>
/// True pixel-accurate software rasterizer for 2D rigged sprites (both rigid and mesh-deformed).
/// Supports:
/// - Raw Point-Sampling
/// - Multi-pass EPX / Scale2x (RotSprite-style) edge-directed pre-upscaled rotation
/// - 3x3 Subpixel Plurality/Mode Supersampling with tweakable Corner Coverage cutoff (clips jagged corner whiskers without blurring)
/// - Per-part and composite morphological 1px bump/spur/notch cleanup
/// </summary>
public static class CrispSpriteRasterizer
{
    private record CachedBgra(int Width, int Height, byte[] Pixels);
    private record CachedEpxBgra(int Width, int Height, int ScaleFactor, int AlphaThreshold, byte[] Pixels);

    private static readonly Dictionary<string, CachedBgra> SpritePixelCache = new();
    private static readonly Dictionary<string, CachedEpxBgra> SpriteEpxCache = new();

    private static readonly double[] SubOffsets3 = { 1.0 / 6.0, 0.5, 5.0 / 6.0 };

    public static void ClearCache()
    {
        SpritePixelCache.Clear();
        SpriteEpxCache.Clear();
    }

    public static void Invalidate(string spriteId)
    {
        SpritePixelCache.Remove(spriteId);
        SpriteEpxCache.Remove(spriteId);
    }

    private static CachedBgra GetPixels(SpriteAttachment sprite, BitmapSource img)
    {
        if (SpritePixelCache.TryGetValue(sprite.Id, out var cached))
            return cached;

        var fmt = img.Format == PixelFormats.Bgra32
            ? img
            : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);

        int w = fmt.PixelWidth;
        int h = fmt.PixelHeight;
        byte[] buf = new byte[w * h * 4];
        fmt.CopyPixels(buf, w * 4, 0);

        cached = new CachedBgra(w, h, buf);
        SpritePixelCache[sprite.Id] = cached;
        return cached;
    }

    private static CachedEpxBgra GetEpxPixels(SpriteAttachment sprite, BitmapSource img, int alphaThreshold)
    {
        int quantizedThresh = Math.Clamp((alphaThreshold / 8) * 8, 1, 254);
        if (SpriteEpxCache.TryGetValue(sprite.Id, out var cached) && cached.AlphaThreshold == quantizedThresh)
            return cached;

        var raw = GetPixels(sprite, img);
        byte[] epxBuf = PixelArtCleanup.UpscaleEPXMultiPass(
            raw.Pixels, raw.Width, raw.Height, quantizedThresh,
            out int outW, out int outH, out int scale);

        var entry = new CachedEpxBgra(outW, outH, scale, quantizedThresh, epxBuf);
        SpriteEpxCache[sprite.Id] = entry;
        return entry;
    }

    /// <summary>
    /// Renders an entire rigged frame onto a crisp straight-alpha Bgra32 buffer of size (outW x outH).
    /// </summary>
    public static byte[] RenderCrispFrame(
        ProjectData project,
        AnimationClip? clip,
        double time,
        bool isSetupMode,
        int outW,
        int outH,
        Matrix worldToFrame,
        int alphaThreshold = 128,
        bool outlineEachPart = false,
        Color? partOutlineColor = null,
        PixelArtSettings? cleanupSettings = null)
    {
        var transforms = SkeletonSolver.Solve(project, clip, time, isSetupMode);
        byte[] frameBuf = new byte[outW * outH * 4];

        bool doCleanup = cleanupSettings is { CleanupEnabled: true };
        bool isolateEachPart = outlineEachPart || doCleanup;
        byte[]? partBuf = isolateEachPart ? new byte[outW * outH * 4] : null;

        Color partOutCol = partOutlineColor ?? Color.FromRgb(20, 16, 20);
        int thresh = Math.Clamp(alphaThreshold, 1, 254);
        PixelSamplingMode sampling = doCleanup ? cleanupSettings!.SamplingMode : PixelSamplingMode.PointSample;
        int requiredSubHits = doCleanup
            ? Math.Clamp((int)Math.Round(cleanupSettings!.CornerCoverage * 9.0), 1, 9)
            : 5;

        foreach (var sprite in project.Sprites.OrderBy(s => s.ZOrder))
        {
            if (!SkeletonSolver.EvaluateSpriteVisibility(sprite, clip, time, isSetupMode))
                continue;

            double spriteAlpha = SkeletonSolver.EvaluateSpriteAlpha(sprite, clip, time, isSetupMode);
            if (spriteAlpha <= 0.001)
                continue;

            var img = ProjectSerializer.GetSpriteImage(sprite);
            if (img == null) continue;

            byte[] target = isolateEachPart ? partBuf! : frameBuf;
            if (isolateEachPart)
                Array.Clear(target, 0, target.Length);

            double writeAlpha = isolateEachPart ? 1.0 : spriteAlpha;

            if (sprite.UseMeshDeform && sprite.Bindings.Count > 0)
            {
                RasterizeDeformedMeshCrisp(
                    sprite, img, transforms, worldToFrame, target, outW, outH,
                    thresh, writeAlpha, sampling, requiredSubHits);
            }
            else
            {
                var sprWorld = SpritesheetExporter.GetSpriteWorldMatrix(sprite, img, transforms, clip, time, isSetupMode);
                var sprToFrame = Matrix.Multiply(sprWorld, worldToFrame);
                RasterizeRigidSpriteCrisp(
                    sprite, img, sprToFrame, target, outW, outH,
                    thresh, writeAlpha, sampling, requiredSubHits);
            }

            if (isolateEachPart)
            {
                if (doCleanup)
                {
                    PixelArtCleanup.CleanSilhouette(target, outW, outH, cleanupSettings!);
                    if (cleanupSettings!.CleanInteriorNoise)
                        PixelArtCleanup.CleanInteriorColorSpecks(target, outW, outH);
                }

                if (outlineEachPart)
                {
                    byte[]? preAlpha = (doCleanup && cleanupSettings!.ChamferOutlineCorners)
                        ? CaptureAlphaMask(target, outW, outH)
                        : null;
                    ApplyPartOutline4Way(target, outW, outH, partOutCol);
                    if (preAlpha != null)
                        PixelArtCleanup.ChamferOutlineCorners(target, preAlpha, outW, outH);
                }

                CompositeOver(frameBuf, target, spriteAlpha);
            }
        }

        if (doCleanup)
        {
            PixelArtCleanup.CleanSilhouette(frameBuf, outW, outH, cleanupSettings!);
        }

        return frameBuf;
    }

    private static byte[] CaptureAlphaMask(byte[] bgra, int w, int h)
    {
        byte[] mask = new byte[w * h];
        for (int i = 0, p = 0; p < mask.Length; p++, i += 4)
            mask[p] = bgra[i + 3];
        return mask;
    }

    /// <summary>
    /// Renders all visible sprites (both rigid and mesh-deformed) onto a tight world-space pixel grid
    /// so rotating, scaling, and posing in the live viewport snaps to true crisp pixel-art pixels.
    /// Optionally applies the project's Pixel Art FX (downscale, cleanup, palette, dithering, outline) live.
    /// </summary>
    public static (BitmapSource Bitmap, Rect WorldRect)? RenderWorldSpacePixelArt(
        ProjectData project,
        AnimationClip? clip,
        double time,
        bool isSetupMode,
        bool applyPixelArtFx)
    {
        var transforms = SkeletonSolver.Solve(project, clip, time, isSetupMode);

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        bool any = false;

        foreach (var sprite in project.Sprites)
        {
            if (!SkeletonSolver.EvaluateSpriteVisibility(sprite, clip, time, isSetupMode)) continue;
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
            }
            else
            {
                var mat = SpritesheetExporter.GetSpriteWorldMatrix(sprite, img, transforms, clip, time, isSetupMode);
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

        if (!any) return null;

        var pa = project.ExportSettings.PixelArt ?? new PixelArtSettings();
        int pixelScale = applyPixelArtFx ? Math.Clamp(pa.PixelScale, 1, 16) : 1;
        int margin = applyPixelArtFx ? Math.Max(4, pixelScale * (pa.OutlineThickness + 2)) : 4;

        // Snap world bounds to integer pixel-grid boundaries so pixels never jitter when posing!
        double x0 = Math.Floor((minX - margin) / pixelScale) * pixelScale;
        double y0 = Math.Floor((minY - margin) / pixelScale) * pixelScale;
        double x1 = Math.Ceiling((maxX + margin) / pixelScale) * pixelScale;
        double y1 = Math.Ceiling((maxY + margin) / pixelScale) * pixelScale;

        double worldW = Math.Max(pixelScale, x1 - x0);
        double worldH = Math.Max(pixelScale, y1 - y0);

        int bufW = Math.Max(2, (int)Math.Round(worldW / pixelScale));
        int bufH = Math.Max(2, (int)Math.Round(worldH / pixelScale));

        double extraScale = 1.0;
        const int maxDim = 1024;
        if (bufW > maxDim || bufH > maxDim)
        {
            extraScale = maxDim / (double)Math.Max(bufW, bufH);
            bufW = Math.Max(2, (int)Math.Round(bufW * extraScale));
            bufH = Math.Max(2, (int)Math.Round(bufH * extraScale));
        }

        var worldToBuf = Matrix.Identity;
        worldToBuf.Translate(-x0, -y0);
        worldToBuf.Scale(extraScale / pixelScale, extraScale / pixelScale);

        Color partOutlineCol = PixelArtProcessor.TryParseHexColor(pa.OutlineColorHex, out var poc)
            ? poc : Color.FromRgb(20, 16, 28);

        byte[] buf = RenderCrispFrame(
            project, clip, time, isSetupMode,
            bufW, bufH, worldToBuf,
            alphaThreshold: applyPixelArtFx ? pa.AlphaThreshold : 128,
            outlineEachPart: applyPixelArtFx && pa.OutlineEachPart,
            partOutlineColor: partOutlineCol,
            cleanupSettings: applyPixelArtFx ? pa : null);

        if (applyPixelArtFx)
        {
            List<Color>? palette = pa.PaletteMode switch
            {
                PixelPaletteMode.AutoExtract => PixelArtProcessor.ExtractAdaptivePalette(new List<byte[]> { buf }, pa.MaxColors),
                PixelPaletteMode.Preset or PixelPaletteMode.Custom => PixelArtProcessor.GetPreviewPaletteColors(pa),
                _ => null
            };
            PixelArtProcessor.ApplyQuantizationAndOutline(buf, bufW, bufH, pa, palette);
        }

        var bmp = BitmapSource.Create(bufW, bufH, 96, 96, PixelFormats.Bgra32, null, buf, bufW * 4);
        bmp.Freeze();
        return (bmp, new Rect(x0, y0, worldW, worldH));
    }

    private static void RasterizeRigidSpriteCrisp(
        SpriteAttachment sprite,
        BitmapSource img,
        Matrix sprToFrame,
        byte[] dst,
        int outW,
        int outH,
        int alphaThreshold,
        double spriteAlpha,
        PixelSamplingMode samplingMode,
        int requiredSubHits)
    {
        if (!sprToFrame.HasInverse) return;

        var raw = GetPixels(sprite, img);
        int origW = raw.Width;
        int origH = raw.Height;

        byte[] srcBuf;
        int sampleW, sampleH;
        double sampleScale;

        if (samplingMode != PixelSamplingMode.PointSample)
        {
            var epx = GetEpxPixels(sprite, img, alphaThreshold);
            srcBuf = epx.Pixels;
            sampleW = epx.Width;
            sampleH = epx.Height;
            sampleScale = epx.ScaleFactor;
        }
        else
        {
            srcBuf = raw.Pixels;
            sampleW = origW;
            sampleH = origH;
            sampleScale = 1.0;
        }

        // Compute tight destination bounding box of the 4 transformed corners
        var c0 = sprToFrame.Transform(new Point(0, 0));
        var c1 = sprToFrame.Transform(new Point(origW, 0));
        var c2 = sprToFrame.Transform(new Point(origW, origH));
        var c3 = sprToFrame.Transform(new Point(0, origH));

        int minX = Math.Max(0, (int)Math.Floor(Math.Min(Math.Min(c0.X, c1.X), Math.Min(c2.X, c3.X))));
        int maxX = Math.Min(outW - 1, (int)Math.Ceiling(Math.Max(Math.Max(c0.X, c1.X), Math.Max(c2.X, c3.X))));
        int minY = Math.Max(0, (int)Math.Floor(Math.Min(Math.Min(c0.Y, c1.Y), Math.Min(c2.Y, c3.Y))));
        int maxY = Math.Min(outH - 1, (int)Math.Ceiling(Math.Max(Math.Max(c0.Y, c1.Y), Math.Max(c2.Y, c3.Y))));

        if (minX > maxX || minY > maxY) return;

        var inv = sprToFrame;
        inv.Invert();

        double m11 = inv.M11 * sampleScale, m12 = inv.M12 * sampleScale;
        double m21 = inv.M21 * sampleScale, m22 = inv.M22 * sampleScale;
        double ox = inv.OffsetX * sampleScale, oy = inv.OffsetY * sampleScale;

        int dstStride = outW * 4;

        if (samplingMode != PixelSamplingMode.RotSpriteSupersample)
        {
            for (int y = minY; y <= maxY; y++)
            {
                double py = y + 0.5;
                double rowBaseX = py * m21 + ox;
                double rowBaseY = py * m22 + oy;
                int rowOff = y * dstStride;

                for (int x = minX; x <= maxX; x++)
                {
                    double px = x + 0.5;
                    int ix = (int)Math.Floor(px * m11 + rowBaseX);
                    int iy = (int)Math.Floor(px * m12 + rowBaseY);
                    if ((uint)ix >= (uint)sampleW || (uint)iy >= (uint)sampleH) continue;

                    int sIdx = (iy * sampleW + ix) * 4;
                    if (srcBuf[sIdx + 3] < alphaThreshold) continue;

                    BlendPixel(dst, rowOff + x * 4, srcBuf[sIdx], srcBuf[sIdx + 1], srcBuf[sIdx + 2], spriteAlpha);
                }
            }
            return;
        }

        // 3x3 Subpixel Plurality/Mode Supersampling (clips barely-intersecting jagged corner spikes without blurring!)
        Span<uint> hitColors = stackalloc uint[9];

        for (int y = minY; y <= maxY; y++)
        {
            int rowOff = y * dstStride;

            for (int x = minX; x <= maxX; x++)
            {
                int hitCount = 0;
                uint centerCol = 0;
                bool centerHit = false;

                for (int syIdx = 0; syIdx < 3; syIdx++)
                {
                    double py = y + SubOffsets3[syIdx];
                    double rbx = py * m21 + ox;
                    double rby = py * m22 + oy;

                    for (int sxIdx = 0; sxIdx < 3; sxIdx++)
                    {
                        double px = x + SubOffsets3[sxIdx];
                        int ix = (int)Math.Floor(px * m11 + rbx);
                        int iy = (int)Math.Floor(px * m12 + rby);
                        if ((uint)ix >= (uint)sampleW || (uint)iy >= (uint)sampleH) continue;

                        int sIdx = (iy * sampleW + ix) * 4;
                        if (srcBuf[sIdx + 3] < alphaThreshold) continue;

                        uint col = (uint)(srcBuf[sIdx] | (srcBuf[sIdx + 1] << 8) | (srcBuf[sIdx + 2] << 16));
                        hitColors[hitCount++] = col;
                        if (syIdx == 1 && sxIdx == 1)
                        {
                            centerCol = col;
                            centerHit = true;
                        }
                    }
                }

                if (hitCount < requiredSubHits) continue;

                uint chosen = PickPluralityColor(hitColors[..hitCount], centerHit ? centerCol : hitColors[0]);
                BlendPixel(
                    dst,
                    rowOff + x * 4,
                    (byte)(chosen & 0xFF),
                    (byte)((chosen >> 8) & 0xFF),
                    (byte)((chosen >> 16) & 0xFF),
                    spriteAlpha);
            }
        }
    }

    private static void RasterizeDeformedMeshCrisp(
        SpriteAttachment sprite,
        BitmapSource img,
        Dictionary<string, WorldBoneTransform> transforms,
        Matrix worldToFrame,
        byte[] dst,
        int outW,
        int outH,
        int alphaThreshold,
        double spriteAlpha,
        PixelSamplingMode samplingMode,
        int requiredSubHits)
    {
        var mesh = MeshDeformer.ComputeDeformedMesh(sprite, img, transforms);

        byte[] srcBuf;
        int srcW, srcH;
        if (samplingMode != PixelSamplingMode.PointSample)
        {
            var epx = GetEpxPixels(sprite, img, alphaThreshold);
            srcBuf = epx.Pixels;
            srcW = epx.Width;
            srcH = epx.Height;
        }
        else
        {
            var raw = GetPixels(sprite, img);
            srcBuf = raw.Pixels;
            srcW = raw.Width;
            srcH = raw.Height;
        }

        int cols = mesh.Cols;
        int rows = mesh.Rows;
        int rowStride = cols + 1;

        if (samplingMode != PixelSamplingMode.RotSpriteSupersample)
        {
            int dstStride = outW * 4;
            var screenPts = new Point[mesh.Positions.Length];
            for (int i = 0; i < mesh.Positions.Length; i++)
                screenPts[i] = worldToFrame.Transform(mesh.Positions[i]);

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int i00 = r * rowStride + c;
                    int i10 = i00 + 1;
                    int i01 = i00 + rowStride;
                    int i11 = i01 + 1;

                    RasterizeTriangleCrisp(dst, outW, outH, dstStride, srcBuf, srcW, srcH, alphaThreshold, spriteAlpha,
                        screenPts[i00], mesh.Uvs[i00],
                        screenPts[i10], mesh.Uvs[i10],
                        screenPts[i11], mesh.Uvs[i11]);

                    RasterizeTriangleCrisp(dst, outW, outH, dstStride, srcBuf, srcW, srcH, alphaThreshold, spriteAlpha,
                        screenPts[i00], mesh.Uvs[i00],
                        screenPts[i11], mesh.Uvs[i11],
                        screenPts[i01], mesh.Uvs[i01]);
                }
            }
            return;
        }

        // Render entire deformed mesh at 3x subpixel resolution so internal triangle seams sum seamlessly without cracks,
        // then downsample 3x3 -> 1x1 via coverage threshold & plurality/mode color vote!
        int subW = outW * 3;
        int subH = outH * 3;
        int subStride = subW * 4;
        byte[] subBuf = new byte[subStride * subH];

        var subPts = new Point[mesh.Positions.Length];
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

        for (int i = 0; i < mesh.Positions.Length; i++)
        {
            var pt = worldToFrame.Transform(mesh.Positions[i]);
            if (pt.X < minX) minX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y > maxY) maxY = pt.Y;
            subPts[i] = new Point(pt.X * 3.0, pt.Y * 3.0);
        }

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int i00 = r * rowStride + c;
                int i10 = i00 + 1;
                int i01 = i00 + rowStride;
                int i11 = i01 + 1;

                RasterizeTriangleCrisp(subBuf, subW, subH, subStride, srcBuf, srcW, srcH, alphaThreshold, 1.0,
                    subPts[i00], mesh.Uvs[i00],
                    subPts[i10], mesh.Uvs[i10],
                    subPts[i11], mesh.Uvs[i11]);

                RasterizeTriangleCrisp(subBuf, subW, subH, subStride, srcBuf, srcW, srcH, alphaThreshold, 1.0,
                    subPts[i00], mesh.Uvs[i00],
                    subPts[i11], mesh.Uvs[i11],
                    subPts[i01], mesh.Uvs[i01]);
            }
        }

        int bx0 = Math.Max(0, (int)Math.Floor(minX));
        int bx1 = Math.Min(outW - 1, (int)Math.Ceiling(maxX));
        int by0 = Math.Max(0, (int)Math.Floor(minY));
        int by1 = Math.Min(outH - 1, (int)Math.Ceiling(maxY));

        Span<uint> hitColors = stackalloc uint[9];
        int outStride = outW * 4;

        for (int y = by0; y <= by1; y++)
        {
            int outRowOff = y * outStride;
            for (int x = bx0; x <= bx1; x++)
            {
                int hitCount = 0;
                uint centerCol = 0;
                bool centerHit = false;

                for (int dy = 0; dy < 3; dy++)
                {
                    int sy = y * 3 + dy;
                    int subRowOff = sy * subStride;
                    for (int dx = 0; dx < 3; dx++)
                    {
                        int sx = x * 3 + dx;
                        int sIdx = subRowOff + sx * 4;
                        if (subBuf[sIdx + 3] == 0) continue;

                        uint col = (uint)(subBuf[sIdx] | (subBuf[sIdx + 1] << 8) | (subBuf[sIdx + 2] << 16));
                        hitColors[hitCount++] = col;
                        if (dy == 1 && dx == 1)
                        {
                            centerCol = col;
                            centerHit = true;
                        }
                    }
                }

                if (hitCount < requiredSubHits) continue;

                uint chosen = PickPluralityColor(hitColors[..hitCount], centerHit ? centerCol : hitColors[0]);
                BlendPixel(
                    dst,
                    outRowOff + x * 4,
                    (byte)(chosen & 0xFF),
                    (byte)((chosen >> 8) & 0xFF),
                    (byte)((chosen >> 16) & 0xFF),
                    spriteAlpha);
            }
        }
    }

    private static uint PickPluralityColor(ReadOnlySpan<uint> hits, uint tieBreakCenter)
    {
        if (hits.Length <= 2)
            return tieBreakCenter;

        uint bestCol = tieBreakCenter;
        int bestCount = 0;

        for (int i = 0; i < hits.Length; i++)
        {
            uint c = hits[i];
            int count = 0;
            for (int j = 0; j < hits.Length; j++)
            {
                if (hits[j] == c) count++;
            }

            if (count > bestCount || (count == bestCount && c == tieBreakCenter))
            {
                bestCount = count;
                bestCol = c;
            }
        }

        return bestCol;
    }

    private static void RasterizeTriangleCrisp(
        byte[] dst, int dstW, int dstH, int dstStride,
        byte[] srcBuf, int srcW, int srcH, int alphaThreshold, double spriteAlpha,
        Point p0, Point uv0, Point p1, Point uv1, Point p2, Point uv2)
    {
        int minX = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
        int maxX = Math.Min(dstW - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
        int minY = Math.Max(0, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
        int maxY = Math.Min(dstH - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));

        double denom = (p1.Y - p2.Y) * (p0.X - p2.X) + (p2.X - p1.X) * (p0.Y - p2.Y);
        if (Math.Abs(denom) < 1e-6) return;
        double invDenom = 1.0 / denom;

        for (int y = minY; y <= maxY; y++)
        {
            double py = y + 0.5;
            int rowOff = y * dstStride;
            for (int x = minX; x <= maxX; x++)
            {
                double px = x + 0.5;
                double w0 = ((p1.Y - p2.Y) * (px - p2.X) + (p2.X - p1.X) * (py - p2.Y)) * invDenom;
                double w1 = ((p2.Y - p0.Y) * (px - p2.X) + (p0.X - p2.X) * (py - p2.Y)) * invDenom;
                double w2 = 1.0 - w0 - w1;
                if (w0 < -0.001 || w1 < -0.001 || w2 < -0.001) continue;

                double u = Math.Clamp(w0 * uv0.X + w1 * uv1.X + w2 * uv2.X, 0.0, 1.0);
                double v = Math.Clamp(w0 * uv0.Y + w1 * uv1.Y + w2 * uv2.Y, 0.0, 1.0);

                int ix = Math.Clamp((int)Math.Floor(u * srcW), 0, srcW - 1);
                int iy = Math.Clamp((int)Math.Floor(v * srcH), 0, srcH - 1);
                int sIdx = (iy * srcW + ix) * 4;
                if (srcBuf[sIdx + 3] < alphaThreshold) continue;

                int dIdx = rowOff + x * 4;
                BlendPixel(dst, dIdx, srcBuf[sIdx], srcBuf[sIdx + 1], srcBuf[sIdx + 2], spriteAlpha);
            }
        }
    }

    private static void ApplyPartOutline4Way(byte[] buf, int w, int h, Color col)
    {
        byte[] copy = (byte[])buf.Clone();
        int[] dx = { -1, 1, 0, 0 };
        int[] dy = { 0, 0, -1, 1 };

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                if (copy[idx + 3] != 0) continue;

                bool touches = false;
                for (int n = 0; n < 4; n++)
                {
                    int nx = x + dx[n];
                    int ny = y + dy[n];
                    if ((uint)nx < (uint)w && (uint)ny < (uint)h && copy[(ny * w + nx) * 4 + 3] > 0)
                    {
                        touches = true;
                        break;
                    }
                }

                if (touches)
                {
                    buf[idx] = col.B;
                    buf[idx + 1] = col.G;
                    buf[idx + 2] = col.R;
                    buf[idx + 3] = 255;
                }
            }
        }
    }

    private static void CompositeOver(byte[] dst, byte[] src, double spriteAlpha)
    {
        for (int i = 0; i < dst.Length; i += 4)
        {
            if (src[i + 3] > 0)
            {
                BlendPixel(dst, i, src[i], src[i + 1], src[i + 2], spriteAlpha);
            }
        }
    }

    private static void BlendPixel(byte[] dst, int idx, byte sb, byte sg, byte sr, double alpha)
    {
        if (alpha >= 0.999)
        {
            dst[idx] = sb;
            dst[idx + 1] = sg;
            dst[idx + 2] = sr;
            dst[idx + 3] = 255;
            return;
        }

        double sa = Math.Clamp(alpha, 0.0, 1.0);
        double da = dst[idx + 3] / 255.0;
        double outA = sa + da * (1.0 - sa);
        if (outA <= 1e-5) return;

        double invOutA = 1.0 / outA;
        dst[idx] = (byte)Math.Clamp((int)Math.Round((sb * sa + dst[idx] * da * (1.0 - sa)) * invOutA), 0, 255);
        dst[idx + 1] = (byte)Math.Clamp((int)Math.Round((sg * sa + dst[idx + 1] * da * (1.0 - sa)) * invOutA), 0, 255);
        dst[idx + 2] = (byte)Math.Clamp((int)Math.Round((sr * sa + dst[idx + 2] * da * (1.0 - sa)) * invOutA), 0, 255);
        dst[idx + 3] = (byte)Math.Clamp((int)Math.Round(outA * 255.0), 0, 255);
    }
}
