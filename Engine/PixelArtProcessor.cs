using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

public static class PixelArtProcessor
{
    public static readonly Dictionary<string, string[]> PresetPalettes = new()
    {
        ["Sweetie 16"] = new[]
        {
            "#1A1C2C", "#5D275D", "#B13E53", "#EF7D57", "#FFCD75", "#A7F070", "#38B764", "#257179",
            "#29366F", "#3B5DC9", "#41A6F6", "#73EFF7", "#F4F4F4", "#94B0C2", "#566C86", "#333C57"
        },
        ["PICO-8"] = new[]
        {
            "#000000", "#1D2B53", "#7E2553", "#008751", "#AB5236", "#5F574F", "#C2C3C7", "#FFF1E8",
            "#FF004D", "#FFA300", "#FFEC27", "#00E436", "#29ADFF", "#83769C", "#FF77A8", "#FFCCAA"
        },
        ["Endesga 32"] = new[]
        {
            "#BE4A2F", "#D77643", "#EAD4AA", "#E4A672", "#B86F50", "#733E39", "#3E2731", "#A22633",
            "#E43B44", "#F77622", "#FEAE34", "#FEE761", "#63C74D", "#3E8948", "#265C42", "#193C3E",
            "#124E89", "#0099DB", "#2CE8F5", "#FFFFFF", "#C0CBDC", "#8B9BB4", "#5A6988", "#3A4466",
            "#262B44", "#181425", "#FF0044", "#68386C", "#B55088", "#F6757A", "#E8B796", "#C28569"
        },
        ["GameBoy 4"] = new[]
        {
            "#0F380F", "#306230", "#8BAC0F", "#9BBC0F"
        },
        ["NES 16"] = new[]
        {
            "#000000", "#FCFCFC", "#F8F8F8", "#BCBCBC", "#7C7C7C", "#A4E4FC", "#3CBCFC", "#0078F8",
            "#0000FC", "#B8B8F8", "#6888FC", "#0058F8", "#D800CC", "#E40058", "#F83800", "#F8B800"
        },
        ["Grayscale 8"] = new[]
        {
            "#101014", "#2C2C34", "#4A4A54", "#6E6E78", "#94949E", "#B8B8C2", "#DCDCE4", "#F8F8FC"
        }
    };

    // 4x4 Bayer ordered dithering threshold matrix normalized to [-0.5, +0.5]
    private static readonly double[,] Bayer4x4 =
    {
        {  0 / 16.0 - 0.5,  8 / 16.0 - 0.5,  2 / 16.0 - 0.5, 10 / 16.0 - 0.5 },
        { 12 / 16.0 - 0.5,  4 / 16.0 - 0.5, 14 / 16.0 - 0.5,  6 / 16.0 - 0.5 },
        {  3 / 16.0 - 0.5, 11 / 16.0 - 0.5,  1 / 16.0 - 0.5,  9 / 16.0 - 0.5 },
        { 15 / 16.0 - 0.5,  7 / 16.0 - 0.5, 13 / 16.0 - 0.5,  5 / 16.0 - 0.5 }
    };

    public static List<Color> ParseHexList(IEnumerable<string> hexList)
    {
        var colors = new List<Color>();
        foreach (string raw in hexList)
        {
            if (TryParseHexColor(raw, out var c))
                colors.Add(c);
        }
        return colors;
    }

    public static bool TryParseHexColor(string raw, out Color color)
    {
        color = Colors.Black;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(s);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Loads a custom palette from a .hex/.txt/.gpl file or extracts unique colors from a PNG/BMP image.
    /// </summary>
    public static List<string> LoadPaletteFromFile(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".png" or ".bmp" or ".jpg" or ".jpeg")
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();
            var formatted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);

            int stride = formatted.PixelWidth * 4;
            byte[] pixels = new byte[stride * formatted.PixelHeight];
            formatted.CopyPixels(pixels, stride, 0);

            var unique = new HashSet<string>();
            var result = new List<string>();
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128) continue;
                string hex = $"#{pixels[i + 2]:X2}{pixels[i + 1]:X2}{pixels[i]:X2}";
                if (unique.Add(hex))
                {
                    result.Add(hex);
                    if (result.Count >= 64) break;
                }
            }
            return result;
        }

        var hexColors = new List<string>();
        foreach (string line in File.ReadAllLines(filePath))
        {
            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith(';') || trimmed.StartsWith("//") || trimmed.StartsWith("GIMP") || trimmed.StartsWith("Name:"))
                continue;

            // Support GIMP .gpl "R G B Name" format
            var parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 &&
                byte.TryParse(parts[0], out byte r) &&
                byte.TryParse(parts[1], out byte g) &&
                byte.TryParse(parts[2], out byte b))
            {
                hexColors.Add($"#{r:X2}{g:X2}{b:X2}");
                continue;
            }

            if (TryParseHexColor(parts[0], out var c))
                hexColors.Add($"#{c.R:X2}{c.G:X2}{c.B:X2}");
        }
        return hexColors;
    }

    public static List<Color> GetPreviewPaletteColors(PixelArtSettings settings)
    {
        return settings.PaletteMode switch
        {
            PixelPaletteMode.Preset when PresetPalettes.TryGetValue(settings.PresetPaletteName, out var arr)
                => ParseHexList(arr),
            PixelPaletteMode.Custom
                => ParseHexList(settings.CustomPaletteHex),
            _ => new List<Color>()
        };
    }

    /// <summary>
    /// Converts Pbgra32 (premultiplied) buffer to crisp straight-alpha Bgra32 with hard alpha cutoff.
    /// </summary>
    public static void ApplyAlphaThreshold(byte[] bgra, int alphaThreshold)
    {
        int thresh = Math.Clamp(alphaThreshold, 1, 254);
        for (int i = 0; i < bgra.Length; i += 4)
        {
            byte a = bgra[i + 3];
            if (a < thresh)
            {
                bgra[i] = 0;
                bgra[i + 1] = 0;
                bgra[i + 2] = 0;
                bgra[i + 3] = 0;
            }
            else
            {
                // Un-premultiply so semi-transparent border pixels don't turn dark/muddy
                if (a < 255)
                {
                    double inv = 255.0 / a;
                    bgra[i] = (byte)Math.Clamp((int)Math.Round(bgra[i] * inv), 0, 255);
                    bgra[i + 1] = (byte)Math.Clamp((int)Math.Round(bgra[i + 1] * inv), 0, 255);
                    bgra[i + 2] = (byte)Math.Clamp((int)Math.Round(bgra[i + 2] * inv), 0, 255);
                }
                bgra[i + 3] = 255;
            }
        }
    }

    /// <summary>
    /// Median-cut adaptive palette extraction across all animation frames for flicker-free quantization.
    /// </summary>
    public static List<Color> ExtractAdaptivePalette(List<byte[]> framesBgra, int maxColors)
    {
        int targetCount = Math.Clamp(maxColors, 2, 64);
        var samples = new List<(byte R, byte G, byte B)>();

        foreach (var buf in framesBgra)
        {
            for (int i = 0; i < buf.Length; i += 4)
            {
                if (buf[i + 3] >= 128)
                    samples.Add((buf[i + 2], buf[i + 1], buf[i]));
            }
        }

        if (samples.Count == 0)
            return new List<Color> { Colors.Black, Colors.White };

        var buckets = new List<List<(byte R, byte G, byte B)>> { samples };

        while (buckets.Count < targetCount)
        {
            // Find bucket with largest color range
            int bestIdx = -1;
            int bestRange = -1;
            int bestChannel = 0;

            for (int b = 0; b < buckets.Count; b++)
            {
                var bucket = buckets[b];
                if (bucket.Count < 2) continue;

                byte minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
                foreach (var p in bucket)
                {
                    if (p.R < minR) minR = p.R; if (p.R > maxR) maxR = p.R;
                    if (p.G < minG) minG = p.G; if (p.G > maxG) maxG = p.G;
                    if (p.B < minB) minB = p.B; if (p.B > maxB) maxB = p.B;
                }

                int rRange = maxR - minR;
                int gRange = maxG - minG;
                int bRange = maxB - minB;
                int maxRange = Math.Max(rRange, Math.Max(gRange, bRange));
                if (maxRange > bestRange)
                {
                    bestRange = maxRange;
                    bestIdx = b;
                    bestChannel = (gRange >= rRange && gRange >= bRange) ? 1 : (rRange >= bRange ? 0 : 2);
                }
            }

            if (bestIdx < 0 || bestRange <= 0) break;

            var toSplit = buckets[bestIdx];
            toSplit.Sort((a, b) => bestChannel switch
            {
                0 => a.R.CompareTo(b.R),
                1 => a.G.CompareTo(b.G),
                _ => a.B.CompareTo(b.B)
            });

            int mid = toSplit.Count / 2;
            buckets[bestIdx] = toSplit.GetRange(0, mid);
            buckets.Add(toSplit.GetRange(mid, toSplit.Count - mid));
        }

        var palette = new List<Color>(buckets.Count);
        foreach (var bucket in buckets)
        {
            if (bucket.Count == 0) continue;
            long sr = 0, sg = 0, sb = 0;
            foreach (var p in bucket) { sr += p.R; sg += p.G; sb += p.B; }
            palette.Add(Color.FromRgb((byte)(sr / bucket.Count), (byte)(sg / bucket.Count), (byte)(sb / bucket.Count)));
        }

        return palette;
    }

    /// <summary>
    /// Applies palette quantization / posterization, optional Bayer 4x4 dithering, and crisp pixel outlines.
    /// Expects a straight-alpha Bgra32 buffer that already passed ApplyAlphaThreshold.
    /// </summary>
    public static void ApplyQuantizationAndOutline(
        byte[] bgra,
        int width,
        int height,
        PixelArtSettings settings,
        List<Color>? palette)
    {
        bool useDither = settings.OrderedDithering && settings.DitherStrength > 0.001;
        double ditherAmp = Math.Clamp(settings.DitherStrength, 0.0, 1.0) * 64.0;

        // 0. Pixelator-style Brightness / Contrast / Saturation & Shading Steps
        bool adjustColor = Math.Abs(settings.Brightness) > 0.001 ||
                           Math.Abs(settings.Contrast - 1.0) > 0.001 ||
                           Math.Abs(settings.Saturation - 1.0) > 0.001 ||
                           settings.ShadingSteps >= 2;

        if (adjustColor)
        {
            double br = Math.Clamp(settings.Brightness, -0.5, 0.5);
            double ct = Math.Clamp(settings.Contrast, 0.5, 2.0);
            double sat = Math.Clamp(settings.Saturation, 0.0, 2.0);
            int steps = settings.ShadingSteps;

            for (int i = 0; i < bgra.Length; i += 4)
            {
                if (bgra[i + 3] == 0) continue;

                double r = bgra[i + 2] / 255.0;
                double g = bgra[i + 1] / 255.0;
                double b = bgra[i] / 255.0;

                r = (r + br - 0.5) * ct + 0.5;
                g = (g + br - 0.5) * ct + 0.5;
                b = (b + br - 0.5) * ct + 0.5;

                double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                r = Math.Clamp(luma + (r - luma) * sat, 0.0, 1.0);
                g = Math.Clamp(luma + (g - luma) * sat, 0.0, 1.0);
                b = Math.Clamp(luma + (b - luma) * sat, 0.0, 1.0);

                if (steps >= 2)
                {
                    double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    if (l > 0.0001)
                    {
                        double ql = Math.Floor(l * steps + 0.5) / steps;
                        double ratio = ql / l;
                        r = Math.Clamp(r * ratio, 0.0, 1.0);
                        g = Math.Clamp(g * ratio, 0.0, 1.0);
                        b = Math.Clamp(b * ratio, 0.0, 1.0);
                    }
                }

                bgra[i + 2] = (byte)Math.Round(r * 255.0);
                bgra[i + 1] = (byte)Math.Round(g * 255.0);
                bgra[i] = (byte)Math.Round(b * 255.0);
            }
        }

        // 1. Color Quantization / Palette Mapping
        if (settings.PaletteMode == PixelPaletteMode.Posterize)
        {
            int levels = Math.Clamp(settings.MaxColors, 2, 32);
            double step = 255.0 / (levels - 1);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = (y * width + x) * 4;
                    if (bgra[idx + 3] == 0) continue;

                    double d = useDither ? Bayer4x4[y & 3, x & 3] * ditherAmp : 0.0;
                    int r = (int)Math.Round(Math.Clamp(bgra[idx + 2] + d, 0, 255) / step) * (int)Math.Round(step);
                    int g = (int)Math.Round(Math.Clamp(bgra[idx + 1] + d, 0, 255) / step) * (int)Math.Round(step);
                    int b = (int)Math.Round(Math.Clamp(bgra[idx] + d, 0, 255) / step) * (int)Math.Round(step);

                    bgra[idx + 2] = (byte)Math.Clamp(r, 0, 255);
                    bgra[idx + 1] = (byte)Math.Clamp(g, 0, 255);
                    bgra[idx] = (byte)Math.Clamp(b, 0, 255);
                }
            }
        }
        else if (settings.PaletteMode != PixelPaletteMode.None && palette != null && palette.Count > 0)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = (y * width + x) * 4;
                    if (bgra[idx + 3] == 0) continue;

                    double d = useDither ? Bayer4x4[y & 3, x & 3] * ditherAmp : 0.0;
                    int r = (int)Math.Clamp(Math.Round(bgra[idx + 2] + d), 0, 255);
                    int g = (int)Math.Clamp(Math.Round(bgra[idx + 1] + d), 0, 255);
                    int b = (int)Math.Clamp(Math.Round(bgra[idx] + d), 0, 255);

                    var nearest = FindNearestColor(r, g, b, palette);
                    bgra[idx + 2] = nearest.R;
                    bgra[idx + 1] = nearest.G;
                    bgra[idx] = nearest.B;
                }
            }
        }

        // 1.5 Post-Quantization Silhouette & Interior 1px Speck Cleanup
        if (settings.CleanupEnabled)
        {
            PixelArtCleanup.CleanSilhouette(bgra, width, height, settings);
            if (settings.CleanInteriorNoise)
            {
                PixelArtCleanup.CleanInteriorColorSpecks(bgra, width, height);
            }
        }

        // 2. Crisp Pixel Outline
        if (settings.OutlineMode != PixelOutlineMode.None && settings.OutlineThickness > 0)
        {
            byte[]? preOutlineAlpha = null;
            if (settings.CleanupEnabled && settings.ChamferOutlineCorners)
            {
                preOutlineAlpha = new byte[width * height];
                for (int i = 0, p = 0; p < preOutlineAlpha.Length; p++, i += 4)
                    preOutlineAlpha[p] = bgra[i + 3];
            }
            int passes = Math.Clamp(settings.OutlineThickness, 1, 3);
            bool eightWay = settings.OutlineMode == PixelOutlineMode.EightWay;
            Color fixedColor = TryParseHexColor(settings.OutlineColorHex, out var c)
                ? c
                : Color.FromRgb(20, 16, 28);

            int[] dx4 = { -1, 1, 0, 0 };
            int[] dy4 = { 0, 0, -1, 1 };
            int[] dx8 = { -1, 1, 0, 0, -1, 1, -1, 1 };
            int[] dy8 = { 0, 0, -1, 1, -1, -1, 1, 1 };
            int[] dx = eightWay ? dx8 : dx4;
            int[] dy = eightWay ? dy8 : dy4;

            for (int pass = 0; pass < passes; pass++)
            {
                byte[] copy = (byte[])bgra.Clone();

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = (y * width + x) * 4;
                        if (copy[idx + 3] != 0) continue;

                        int count = 0;
                        int sr = 0, sg = 0, sb = 0;

                        for (int n = 0; n < dx.Length; n++)
                        {
                            int nx = x + dx[n];
                            int ny = y + dy[n];
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                            int nIdx = (ny * width + nx) * 4;
                            if (copy[nIdx + 3] > 0)
                            {
                                count++;
                                sr += copy[nIdx + 2];
                                sg += copy[nIdx + 1];
                                sb += copy[nIdx];
                            }
                        }

                        if (count > 0)
                        {
                            Color outCol = settings.AutoTintOutline
                                ? Color.FromRgb(
                                    (byte)((sr / count) * 0.35),
                                    (byte)((sg / count) * 0.35),
                                    (byte)((sb / count) * 0.35))
                                : fixedColor;

                            bgra[idx + 2] = outCol.R;
                            bgra[idx + 1] = outCol.G;
                            bgra[idx] = outCol.B;
                            bgra[idx + 3] = 255;
                        }
                    }
                }
            }

            if (preOutlineAlpha != null)
            {
                PixelArtCleanup.ChamferOutlineCorners(bgra, preOutlineAlpha, width, height);
            }
        }
    }

    public static byte[] UpscaleNearest(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        byte[] dst = new byte[dstW * dstH * 4];
        for (int y = 0; y < dstH; y++)
        {
            int sy = Math.Min(srcH - 1, (y * srcH) / dstH);
            for (int x = 0; x < dstW; x++)
            {
                int sx = Math.Min(srcW - 1, (x * srcW) / dstW);
                int sIdx = (sy * srcW + sx) * 4;
                int dIdx = (y * dstW + x) * 4;
                dst[dIdx] = src[sIdx];
                dst[dIdx + 1] = src[sIdx + 1];
                dst[dIdx + 2] = src[sIdx + 2];
                dst[dIdx + 3] = src[sIdx + 3];
            }
        }
        return dst;
    }

    private static Color FindNearestColor(int r, int g, int b, List<Color> palette)
    {
        Color best = palette[0];
        long bestDist = long.MaxValue;

        for (int i = 0; i < palette.Count; i++)
        {
            var c = palette[i];
            long dr = r - c.R;
            long dg = g - c.G;
            long db = b - c.B;
            // Perceptually weighted RGB distance
            long dist = 2 * dr * dr + 4 * dg * dg + 3 * db * db;
            if (dist < bestDist)
            {
                bestDist = dist;
                best = c;
            }
        }

        return best;
    }
}
