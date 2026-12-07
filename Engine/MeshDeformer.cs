using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

public class DeformedMeshResult
{
    public Point[] Positions { get; init; } = Array.Empty<Point>();
    public Point[] Uvs { get; init; } = Array.Empty<Point>();
    public double[,] Weights { get; init; } = new double[0, 0]; // [vertexIdx, bindingIdx]
    public int Cols { get; init; }
    public int Rows { get; init; }
    public Rect WorldBounds { get; init; }
}

public static class MeshDeformer
{
    private record CachedPixels(int Width, int Height, byte[] Bgra);
    private static readonly Dictionary<string, CachedPixels> PixelCache = new();

    public static void ClearPixelCache() => PixelCache.Clear();
    public static void InvalidatePixelCache(string spriteId) => PixelCache.Remove(spriteId);

    private static CachedPixels GetSourcePixels(SpriteAttachment sprite, BitmapSource image)
    {
        if (PixelCache.TryGetValue(sprite.Id, out var cached))
            return cached;

        var formatted = image.Format == PixelFormats.Bgra32
            ? image
            : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);

        int w = formatted.PixelWidth;
        int h = formatted.PixelHeight;
        byte[] bgra = new byte[w * h * 4];
        formatted.CopyPixels(bgra, w * 4, 0);

        cached = new CachedPixels(w, h, bgra);
        PixelCache[sprite.Id] = cached;
        return cached;
    }

    /// <summary>
    /// Captures the current Setup Pose as the bind pose for this sprite and all of its bound bones.
    /// </summary>
    public static void CaptureBindPose(SpriteAttachment sprite, ProjectData project, BitmapSource image)
    {
        var setupTransforms = SkeletonSolver.Solve(project, null, 0.0, isSetupMode: true);
        var sprMat = SpritesheetExporter.GetSpriteWorldMatrix(sprite, image, setupTransforms);

        sprite.HasBindPose = true;
        sprite.SpriteBindM11 = sprMat.M11;
        sprite.SpriteBindM12 = sprMat.M12;
        sprite.SpriteBindM21 = sprMat.M21;
        sprite.SpriteBindM22 = sprMat.M22;
        sprite.SpriteBindOffsetX = sprMat.OffsetX;
        sprite.SpriteBindOffsetY = sprMat.OffsetY;

        foreach (var binding in sprite.Bindings)
        {
            if (setupTransforms.TryGetValue(binding.BoneId, out var tf))
            {
                binding.BindM11 = tf.WorldMatrix.M11;
                binding.BindM12 = tf.WorldMatrix.M12;
                binding.BindM21 = tf.WorldMatrix.M21;
                binding.BindM22 = tf.WorldMatrix.M22;
                binding.BindOffsetX = tf.WorldMatrix.OffsetX;
                binding.BindOffsetY = tf.WorldMatrix.OffsetY;
                binding.BindOriginX = tf.WorldOrigin.X;
                binding.BindOriginY = tf.WorldOrigin.Y;
                binding.BindTipX = tf.WorldTip.X;
                binding.BindTipY = tf.WorldTip.Y;
                binding.BindScaleX = tf.Local.ScaleX;
                binding.BindScaleY = tf.Local.ScaleY;
            }
        }
    }

    /// <summary>
    /// Automatically binds all bones near/overlapping the sprite in Setup Pose and captures bind pose.
    /// </summary>
    public static int AutoBindNearbyBones(SpriteAttachment sprite, ProjectData project, BitmapSource image)
    {
        var setupTransforms = SkeletonSolver.Solve(project, null, 0.0, isSetupMode: true);
        var sprMat = SpritesheetExporter.GetSpriteWorldMatrix(sprite, image, setupTransforms);

        var c0 = sprMat.Transform(new Point(0, 0));
        var c1 = sprMat.Transform(new Point(image.PixelWidth, 0));
        var c2 = sprMat.Transform(new Point(image.PixelWidth, image.PixelHeight));
        var c3 = sprMat.Transform(new Point(0, image.PixelHeight));

        double minX = Math.Min(Math.Min(c0.X, c1.X), Math.Min(c2.X, c3.X));
        double maxX = Math.Max(Math.Max(c0.X, c1.X), Math.Max(c2.X, c3.X));
        double minY = Math.Min(Math.Min(c0.Y, c1.Y), Math.Min(c2.Y, c3.Y));
        double maxY = Math.Max(Math.Max(c0.Y, c1.Y), Math.Max(c2.Y, c3.Y));
        var center = new Point((minX + maxX) / 2.0, (minY + maxY) / 2.0);
        double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
        double reach = Math.Max(55.0, diag * 0.65);

        sprite.Bindings.Clear();
        sprite.PaintedWeights.Clear();

        foreach (var bone in project.Bones)
        {
            if (!setupTransforms.TryGetValue(bone.Id, out var tf)) continue;
            double dist = DistancePointToSegment(center, tf.WorldOrigin, tf.WorldTip);
            bool isPrimary = bone.Id == sprite.BoneId;

            if (isPrimary || dist <= reach)
            {
                sprite.Bindings.Add(new SpriteBoneBinding
                {
                    BoneId = bone.Id,
                    InfluenceRadius = Math.Max(45.0, bone.Length * 1.15),
                    WeightMultiplier = 1.0
                });
            }
        }

        // Fallback: if nothing matched, bind the first bone
        if (sprite.Bindings.Count == 0 && project.Bones.Count > 0)
        {
            var first = project.Bones[0];
            sprite.Bindings.Add(new SpriteBoneBinding
            {
                BoneId = first.Id,
                InfluenceRadius = Math.Max(50.0, first.Length * 1.2),
                WeightMultiplier = 1.0
            });
        }

        CaptureBindPose(sprite, project, image);
        return sprite.Bindings.Count;
    }

    /// <summary>
    /// Computes deformed world-space mesh vertices using 2D Linear Blend Skinning + optional volume-preserving squash.
    /// </summary>
    public static DeformedMeshResult ComputeDeformedMesh(
        SpriteAttachment sprite,
        BitmapSource image,
        Dictionary<string, WorldBoneTransform> currentTransforms)
    {
        int cols = Math.Clamp(sprite.MeshCols, 2, 24);
        int rows = Math.Clamp(sprite.MeshRows, 2, 24);
        int vCount = (cols + 1) * (rows + 1);
        int bCount = sprite.Bindings.Count;

        var positions = new Point[vCount];
        var uvs = new Point[vCount];
        var weights = new double[vCount, Math.Max(1, bCount)];

        var bindSpriteMat = sprite.HasBindPose
            ? new Matrix(sprite.SpriteBindM11, sprite.SpriteBindM12, sprite.SpriteBindM21, sprite.SpriteBindM22, sprite.SpriteBindOffsetX, sprite.SpriteBindOffsetY)
            : SpritesheetExporter.GetSpriteWorldMatrix(sprite, image, currentTransforms);

        // Precompute skinning matrix per bound bone
        var skinMatrices = new Matrix[bCount];
        for (int b = 0; b < bCount; b++)
        {
            var binding = sprite.Bindings[b];
            var bindBoneMat = new Matrix(binding.BindM11, binding.BindM12, binding.BindM21, binding.BindM22, binding.BindOffsetX, binding.BindOffsetY);
            if (bindBoneMat.HasInverse) bindBoneMat.Invert();

            if (currentTransforms.TryGetValue(binding.BoneId, out var curTf))
            {
                Matrix poseMat = curTf.WorldMatrix;

                // Volume-preserving squash & stretch / foreshortening
                if (sprite.PreserveVolumeSquash && Math.Abs(sprite.SquashStrength) > 0.001)
                {
                    double baseSx = Math.Abs(binding.BindScaleX) > 0.05 ? Math.Abs(binding.BindScaleX) : 1.0;
                    double sxRatio = Math.Clamp(Math.Abs(curTf.Local.ScaleX) / baseSx, 0.2, 5.0);
                    double squashPerp = 1.0 / Math.Pow(sxRatio, sprite.SquashStrength);

                    var localMat = Matrix.Identity;
                    localMat.Scale(curTf.Local.ScaleX, curTf.Local.ScaleY * squashPerp);
                    localMat.Rotate(curTf.Local.Rotation);
                    localMat.Translate(curTf.Local.X, curTf.Local.Y);
                    poseMat = Matrix.Multiply(localMat, curTf.ParentWorldMatrix);
                }

                skinMatrices[b] = Matrix.Multiply(bindBoneMat, poseMat);
            }
            else
            {
                skinMatrices[b] = Matrix.Identity;
            }
        }

        // Index painted weight overrides for fast lookup
        Dictionary<(int vIdx, string boneId), double>? paintMap = null;
        if (sprite.PaintedWeights.Count > 0)
        {
            paintMap = new Dictionary<(int, string), double>(sprite.PaintedWeights.Count);
            foreach (var pw in sprite.PaintedWeights)
                paintMap[(pw.VertexIndex, pw.BoneId)] = pw.Weight;
        }

        double falloff = Math.Clamp(sprite.WeightFalloff, 0.5, 8.0);
        double imgW = image.PixelWidth;
        double imgH = image.PixelHeight;

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

        int idx = 0;
        for (int r = 0; r <= rows; r++)
        {
            double v = r / (double)rows;
            for (int c = 0; c <= cols; c++)
            {
                double u = c / (double)cols;
                uvs[idx] = new Point(u, v);

                var bindPos = bindSpriteMat.Transform(new Point(u * imgW, v * imgH));

                if (bCount == 0)
                {
                    positions[idx] = bindPos;
                }
                else
                {
                    double wSum = 0.0;
                    for (int b = 0; b < bCount; b++)
                    {
                        var binding = sprite.Bindings[b];
                        double w;
                        if (paintMap != null && paintMap.TryGetValue((idx, binding.BoneId), out double painted))
                        {
                            w = Math.Max(0.0, painted);
                        }
                        else if (bCount == 1)
                        {
                            w = 1.0;
                        }
                        else
                        {
                            double dist = DistancePointToSegment(
                                bindPos,
                                new Point(binding.BindOriginX, binding.BindOriginY),
                                new Point(binding.BindTipX, binding.BindTipY));
                            double radius = Math.Max(4.0, binding.InfluenceRadius);
                            // Smooth capsule falloff: strong inside radius, smooth decay outside
                            double normDist = dist / radius;
                            w = binding.WeightMultiplier / (1.0 + Math.Pow(normDist, falloff) * 4.0);
                        }

                        weights[idx, b] = w;
                        wSum += w;
                    }

                    double px = 0.0, py = 0.0;
                    if (wSum > 1e-6)
                    {
                        for (int b = 0; b < bCount; b++)
                        {
                            double nw = weights[idx, b] / wSum;
                            weights[idx, b] = nw;
                            var tp = skinMatrices[b].Transform(bindPos);
                            px += tp.X * nw;
                            py += tp.Y * nw;
                        }
                    }
                    else
                    {
                        px = bindPos.X;
                        py = bindPos.Y;
                    }

                    positions[idx] = new Point(px, py);
                }

                var finalPt = positions[idx];
                if (finalPt.X < minX) minX = finalPt.X;
                if (finalPt.Y < minY) minY = finalPt.Y;
                if (finalPt.X > maxX) maxX = finalPt.X;
                if (finalPt.Y > maxY) maxY = finalPt.Y;

                idx++;
            }
        }

        var bounds = new Rect(
            Math.Floor(minX) - 1,
            Math.Floor(minY) - 1,
            Math.Max(2, Math.Ceiling(maxX) - Math.Floor(minX) + 2),
            Math.Max(2, Math.Ceiling(maxY) - Math.Floor(minY) + 2));

        return new DeformedMeshResult
        {
            Positions = positions,
            Uvs = uvs,
            Weights = weights,
            Cols = cols,
            Rows = rows,
            WorldBounds = bounds
        };
    }

    /// <summary>
    /// Software-rasterizes a deformed 2D textured triangle mesh into a tight Bgra32 BitmapSource.
    /// </summary>
    public static (BitmapSource Bitmap, Rect WorldRect)? RasterizeMesh(
        SpriteAttachment sprite,
        DeformedMeshResult mesh,
        BitmapSource sourceImage,
        bool bilinear)
    {
        var bounds = mesh.WorldBounds;
        int outW = (int)Math.Ceiling(bounds.Width);
        int outH = (int)Math.Ceiling(bounds.Height);
        if (outW <= 0 || outH <= 0) return null;

        // Guard against extreme scale explosions
        double scaleDown = 1.0;
        const int maxDim = 1024;
        if (outW > maxDim || outH > maxDim)
        {
            scaleDown = maxDim / (double)Math.Max(outW, outH);
            outW = Math.Max(2, (int)Math.Round(outW * scaleDown));
            outH = Math.Max(2, (int)Math.Round(outH * scaleDown));
        }

        var src = GetSourcePixels(sprite, sourceImage);
        byte[] dst = new byte[outW * outH * 4];
        int stride = outW * 4;

        double ox = bounds.X;
        double oy = bounds.Y;
        int cols = mesh.Cols;
        int rows = mesh.Rows;
        int rowStride = cols + 1;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int i00 = r * rowStride + c;
                int i10 = i00 + 1;
                int i01 = i00 + rowStride;
                int i11 = i01 + 1;

                RasterizeTriangle(dst, outW, outH, stride, src, bilinear,
                    ToLocal(mesh.Positions[i00], ox, oy, scaleDown), mesh.Uvs[i00],
                    ToLocal(mesh.Positions[i10], ox, oy, scaleDown), mesh.Uvs[i10],
                    ToLocal(mesh.Positions[i11], ox, oy, scaleDown), mesh.Uvs[i11]);

                RasterizeTriangle(dst, outW, outH, stride, src, bilinear,
                    ToLocal(mesh.Positions[i00], ox, oy, scaleDown), mesh.Uvs[i00],
                    ToLocal(mesh.Positions[i11], ox, oy, scaleDown), mesh.Uvs[i11],
                    ToLocal(mesh.Positions[i01], ox, oy, scaleDown), mesh.Uvs[i01]);
            }
        }

        var bmp = BitmapSource.Create(outW, outH, 96, 96, PixelFormats.Bgra32, null, dst, stride);
        bmp.Freeze();
        return (bmp, bounds);
    }

    private static Point ToLocal(Point world, double ox, double oy, double scale)
    {
        return new Point((world.X - ox) * scale, (world.Y - oy) * scale);
    }

    private static void RasterizeTriangle(
        byte[] dst, int dstW, int dstH, int dstStride,
        CachedPixels src, bool bilinear,
        Point p0, Point uv0,
        Point p1, Point uv1,
        Point p2, Point uv2)
    {
        int minX = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
        int maxX = Math.Min(dstW - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
        int minY = Math.Max(0, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
        int maxY = Math.Min(dstH - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));

        double denom = (p1.Y - p2.Y) * (p0.X - p2.X) + (p2.X - p1.X) * (p0.Y - p2.Y);
        if (Math.Abs(denom) < 1e-6) return;
        double invDenom = 1.0 / denom;

        int srcW = src.Width;
        int srcH = src.Height;
        byte[] srcBuf = src.Bgra;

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

                byte b, g, r, a;
                if (bilinear)
                {
                    double sx = u * (srcW - 1);
                    double sy = v * (srcH - 1);
                    int x0 = (int)Math.Floor(sx);
                    int y0 = (int)Math.Floor(sy);
                    int x1 = Math.Min(srcW - 1, x0 + 1);
                    int y1 = Math.Min(srcH - 1, y0 + 1);
                    double fx = sx - x0;
                    double fy = sy - y0;

                    int i00 = (y0 * srcW + x0) * 4;
                    int i10 = (y0 * srcW + x1) * 4;
                    int i01 = (y1 * srcW + x0) * 4;
                    int i11 = (y1 * srcW + x1) * 4;

                    double w00 = (1 - fx) * (1 - fy);
                    double w10 = fx * (1 - fy);
                    double w01 = (1 - fx) * fy;
                    double w11 = fx * fy;

                    b = (byte)(srcBuf[i00] * w00 + srcBuf[i10] * w10 + srcBuf[i01] * w01 + srcBuf[i11] * w11);
                    g = (byte)(srcBuf[i00 + 1] * w00 + srcBuf[i10 + 1] * w10 + srcBuf[i01 + 1] * w01 + srcBuf[i11 + 1] * w11);
                    r = (byte)(srcBuf[i00 + 2] * w00 + srcBuf[i10 + 2] * w10 + srcBuf[i01 + 2] * w01 + srcBuf[i11 + 2] * w11);
                    a = (byte)(srcBuf[i00 + 3] * w00 + srcBuf[i10 + 3] * w10 + srcBuf[i01 + 3] * w01 + srcBuf[i11 + 3] * w11);
                }
                else
                {
                    int sx = Math.Clamp((int)Math.Round(u * (srcW - 1)), 0, srcW - 1);
                    int sy = Math.Clamp((int)Math.Round(v * (srcH - 1)), 0, srcH - 1);
                    int sIdx = (sy * srcW + sx) * 4;
                    b = srcBuf[sIdx];
                    g = srcBuf[sIdx + 1];
                    r = srcBuf[sIdx + 2];
                    a = srcBuf[sIdx + 3];
                }

                if (a == 0) continue;

                int dIdx = rowOff + x * 4;
                if (a >= dst[dIdx + 3])
                {
                    dst[dIdx] = b;
                    dst[dIdx + 1] = g;
                    dst[dIdx + 2] = r;
                    dst[dIdx + 3] = a;
                }
            }
        }
    }

    public static double DistancePointToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        double lenSq = ab.LengthSquared;
        if (lenSq < 1e-6) return (p - a).Length;
        double t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lenSq, 0.0, 1.0);
        var proj = new Point(a.X + t * ab.X, a.Y + t * ab.Y);
        return (p - proj).Length;
    }
}
