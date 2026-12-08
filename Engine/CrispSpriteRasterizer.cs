using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

/// <summary>
/// True pixel-accurate software rasterizer for 2D rigged sprites (both rigid and mesh-deformed).
/// Unlike WPF's DrawingContext (which blurs rotated/scaled bitmaps even in NearestNeighbor mode),
/// this rasterizer inverse-maps each destination pixel center directly into source pixel coordinates
/// with exact point sampling and hard alpha compositing — matching Pixelator's razor-sharp output.
/// </summary>
public static class CrispSpriteRasterizer
{
    private record CachedBgra(int Width, int Height, byte[] Pixels);
    private static readonly Dictionary<string, CachedBgra> SpritePixelCache = new();

    public static void ClearCache() => SpritePixelCache.Clear();
    public static void Invalidate(string spriteId) => SpritePixelCache.Remove(spriteId);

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
        Color? partOutlineColor = null)
    {
        var transforms = SkeletonSolver.Solve(project, clip, time, isSetupMode);
        byte[] frameBuf = new byte[outW * outH * 4];
        byte[]? partBuf = outlineEachPart ? new byte[outW * outH * 4] : null;
        Color partOutCol = partOutlineColor ?? Color.FromRgb(20, 16, 20);
        int thresh = Math.Clamp(alphaThreshold, 1, 254);

        foreach (var sprite in project.Sprites.OrderBy(s => s.ZOrder))
        {
            if (!SkeletonSolver.EvaluateSpriteVisibility(sprite, clip, time, isSetupMode))
                continue;

            double spriteAlpha = SkeletonSolver.EvaluateSpriteAlpha(sprite, clip, time, isSetupMode);
            if (spriteAlpha <= 0.001)
                continue;

            var img = ProjectSerializer.GetSpriteImage(sprite);
            if (img == null) continue;

            byte[] target = outlineEachPart ? partBuf! : frameBuf;
            if (outlineEachPart)
                Array.Clear(target, 0, target.Length);

            double writeAlpha = outlineEachPart ? 1.0 : spriteAlpha;

            if (sprite.UseMeshDeform && sprite.Bindings.Count > 0)
            {
                RasterizeDeformedMeshCrisp(sprite, img, transforms, worldToFrame, target, outW, outH, thresh, writeAlpha);
            }
            else
            {
                var sprWorld = SpritesheetExporter.GetSpriteWorldMatrix(sprite, img, transforms, clip, time, isSetupMode);
                var sprToFrame = Matrix.Multiply(sprWorld, worldToFrame);
                RasterizeRigidSpriteCrisp(sprite, img, sprToFrame, target, outW, outH, thresh, writeAlpha);
            }

            if (outlineEachPart)
            {
                ApplyPartOutline4Way(target, outW, outH, partOutCol);
                CompositeOver(frameBuf, target, spriteAlpha);
            }
        }

        return frameBuf;
    }

    /// <summary>
    /// Renders all visible sprites (both rigid and mesh-deformed) onto a tight world-space pixel grid
    /// so rotating, scaling, and posing in the live viewport snaps to true crisp pixel-art pixels.
    /// Optionally applies the project's Pixel Art FX (downscale, palette, dithering, outline) live.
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

        // Guard against extreme scale explosions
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
            partOutlineColor: partOutlineCol);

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
        double spriteAlpha)
    {
        if (!sprToFrame.HasInverse) return;

        var src = GetPixels(sprite, img);
        int srcW = src.Width;
        int srcH = src.Height;
        byte[] srcBuf = src.Pixels;

        // Compute tight destination bounding box of the 4 transformed corners
        var c0 = sprToFrame.Transform(new Point(0, 0));
        var c1 = sprToFrame.Transform(new Point(srcW, 0));
        var c2 = sprToFrame.Transform(new Point(srcW, srcH));
        var c3 = sprToFrame.Transform(new Point(0, srcH));

        int minX = Math.Max(0, (int)Math.Floor(Math.Min(Math.Min(c0.X, c1.X), Math.Min(c2.X, c3.X))));
        int maxX = Math.Min(outW - 1, (int)Math.Ceiling(Math.Max(Math.Max(c0.X, c1.X), Math.Max(c2.X, c3.X))));
        int minY = Math.Max(0, (int)Math.Floor(Math.Min(Math.Min(c0.Y, c1.Y), Math.Min(c2.Y, c3.Y))));
        int maxY = Math.Min(outH - 1, (int)Math.Ceiling(Math.Max(Math.Max(c0.Y, c1.Y), Math.Max(c2.Y, c3.Y))));

        if (minX > maxX || minY > maxY) return;

        var inv = sprToFrame;
        inv.Invert();

        // Incremental affine stepping in source space (super fast, zero allocations)
        double m11 = inv.M11, m12 = inv.M12;
        double m21 = inv.M21, m22 = inv.M22;
        double ox = inv.OffsetX, oy = inv.OffsetY;

        int dstStride = outW * 4;

        for (int y = minY; y <= maxY; y++)
        {
            double py = y + 0.5;
            double rowBaseX = py * m21 + ox;
            double rowBaseY = py * m22 + oy;
            int rowOff = y * dstStride;

            for (int x = minX; x <= maxX; x++)
            {
                double px = x + 0.5;
                double sx = px * m11 + rowBaseX;
                double sy = px * m12 + rowBaseY;

                int ix = (int)Math.Floor(sx);
                int iy = (int)Math.Floor(sy);
                if ((uint)ix >= (uint)srcW || (uint)iy >= (uint)srcH) continue;

                int sIdx = (iy * srcW + ix) * 4;
                byte a = srcBuf[sIdx + 3];
                if (a < alphaThreshold) continue;

                int dIdx = rowOff + x * 4;
                BlendPixel(dst, dIdx, srcBuf[sIdx], srcBuf[sIdx + 1], srcBuf[sIdx + 2], spriteAlpha);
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
        double spriteAlpha)
    {
        var mesh = MeshDeformer.ComputeDeformedMesh(sprite, img, transforms);
        var src = GetPixels(sprite, img);
        int srcW = src.Width;
        int srcH = src.Height;
        byte[] srcBuf = src.Pixels;

        int cols = mesh.Cols;
        int rows = mesh.Rows;
        int rowStride = cols + 1;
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
