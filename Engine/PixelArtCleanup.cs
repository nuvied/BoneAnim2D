using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

/// <summary>
/// Advanced pixel-art rotation & morphological edge/corner cleanup algorithms:
/// 1. Multi-pass EPX / Scale2x (RotSprite-style) edge-directed pre-upscaling (zero color blurring).
/// 2. Backing-aware 1px bump / spur / corner-burr clipping (removes jagged warts while preserving 1px thin details).
/// 3. 1px pinhole & flat-edge missing-tooth notch healing (never bridges leg/arm gaps).
/// 4. 1px isolated interior color noise removal (preserves 1px lines and Bayer dithering).
/// 5. Outline 90-degree L-corner double-pixel chamfering.
/// </summary>
public static class PixelArtCleanup
{
    /// <summary>
    /// Pre-upscales a sprite Bgra32 buffer using chained EPX / Scale2x passes (up to 8x, RotSprite style)
    /// so subsequent rotation or mesh deformation preserves diagonal lines and corners without jagged staircases.
    /// Every output pixel is an exact source color (never averaged/blurred).
    /// </summary>
    public static byte[] UpscaleEPXMultiPass(
        byte[] srcBgra,
        int srcW,
        int srcH,
        int alphaThreshold,
        out int outW,
        out int outH,
        out int scaleFactor)
    {
        int maxDim = Math.Max(srcW, srcH);
        int passes = maxDim <= 128 ? 3 : maxDim <= 256 ? 2 : maxDim <= 512 ? 1 : 0;

        // Normalize alpha first so all transparent pixels compare equal as background (0,0,0,0)
        byte[] cur = new byte[srcW * srcH * 4];
        int thresh = Math.Clamp(alphaThreshold, 1, 254);
        for (int i = 0; i < srcBgra.Length; i += 4)
        {
            if (srcBgra[i + 3] >= thresh)
            {
                cur[i] = srcBgra[i];
                cur[i + 1] = srcBgra[i + 1];
                cur[i + 2] = srcBgra[i + 2];
                cur[i + 3] = 255;
            }
        }

        int w = srcW;
        int h = srcH;
        int scale = 1;

        for (int p = 0; p < passes; p++)
        {
            cur = UpscaleEPX2x(cur, w, h);
            w *= 2;
            h *= 2;
            scale *= 2;
        }

        outW = w;
        outH = h;
        scaleFactor = scale;
        return cur;
    }

    /// <summary>
    /// Single 2x pass of Eric Johnston's EPX / Scale2x pixel-art upscaler.
    /// </summary>
    private static byte[] UpscaleEPX2x(byte[] src, int w, int h)
    {
        int dstW = w * 2;
        int dstH = h * 2;
        byte[] dst = new byte[dstW * dstH * 4];

        for (int y = 0; y < h; y++)
        {
            int ym1 = Math.Max(0, y - 1);
            int yp1 = Math.Min(h - 1, y + 1);

            for (int x = 0; x < w; x++)
            {
                int xm1 = Math.Max(0, x - 1);
                int xp1 = Math.Min(w - 1, x + 1);

                uint p = ReadPacked(src, (y * w + x) * 4);
                uint a = ReadPacked(src, (ym1 * w + x) * 4); // Top
                uint b = ReadPacked(src, (y * w + xp1) * 4); // Right
                uint c = ReadPacked(src, (y * w + xm1) * 4); // Left
                uint d = ReadPacked(src, (yp1 * w + x) * 4); // Bottom

                bool ca = ColorsSimilarEPX(c, a);
                bool ab = ColorsSimilarEPX(a, b);
                bool bd = ColorsSimilarEPX(b, d);
                bool dc = ColorsSimilarEPX(d, c);

                uint p1 = (ca && !dc && !ab) ? a : p; // Top-Left
                uint p2 = (ab && !ca && !bd) ? b : p; // Top-Right
                uint p3 = (dc && !bd && !ca) ? c : p; // Bottom-Left
                uint p4 = (bd && !ab && !dc) ? d : p; // Bottom-Right

                int dx = x * 2;
                int dy = y * 2;
                WritePacked(dst, (dy * dstW + dx) * 4, p1);
                WritePacked(dst, (dy * dstW + dx + 1) * 4, p2);
                WritePacked(dst, ((dy + 1) * dstW + dx) * 4, p3);
                WritePacked(dst, ((dy + 1) * dstW + dx + 1) * 4, p4);
            }
        }

        return dst;
    }

    private static bool ColorsSimilarEPX(uint c1, uint c2)
    {
        if (c1 == c2) return true;
        uint a1 = c1 >> 24;
        uint a2 = c2 >> 24;
        if ((a1 == 0) != (a2 == 0)) return false;
        if (a1 == 0) return true;

        int r1 = (int)((c1 >> 16) & 0xFF), g1 = (int)((c1 >> 8) & 0xFF), b1 = (int)(c1 & 0xFF);
        int r2 = (int)((c2 >> 16) & 0xFF), g2 = (int)((c2 >> 8) & 0xFF), b2 = (int)(c2 & 0xFF);
        int dr = r1 - r2, dg = g1 - g2, db = b1 - b2;
        return (2 * dr * dr + 4 * dg * dg + 3 * db * db) <= 324; // Very tight perceptual match
    }

    /// <summary>
    /// Cleans a sprite or frame silhouette: fills 1px pinholes/flat-edge notches and clips 1px bumps, warts, and corner spurs.
    /// </summary>
    public static void CleanSilhouette(byte[] bgra, int w, int h, PixelArtSettings settings)
    {
        if (!settings.CleanupEnabled || w < 3 || h < 3) return;

        if (settings.FillNotches)
        {
            FillPinholesAndFlatNotches(bgra, w, h);
        }

        int level = Math.Clamp(settings.BumpClipLevel, 0, 3);
        int passes = Math.Clamp(settings.CleanupPasses, 1, 3);
        if (level > 0)
        {
            for (int p = 0; p < passes; p++)
            {
                bool changed = ClipSinglePixelBumpsPass(bgra, w, h, level);
                if (!changed) break;
            }
        }
    }

    private static void FillPinholesAndFlatNotches(byte[] bgra, int w, int h)
    {
        byte[] copy = (byte[])bgra.Clone();

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                if (copy[idx + 3] > 0) continue; // Already opaque

                bool n = IsOpaque(copy, w, h, x, y - 1);
                bool s = IsOpaque(copy, w, h, x, y + 1);
                bool wN = IsOpaque(copy, w, h, x - 1, y);
                bool e = IsOpaque(copy, w, h, x + 1, y);

                int card = (n ? 1 : 0) + (s ? 1 : 0) + (wN ? 1 : 0) + (e ? 1 : 0);
                if (card < 3) continue;

                bool shouldFill = false;
                if (card == 4)
                {
                    // 1px interior pinhole surrounded on all 4 sides
                    shouldFill = true;
                }
                else
                {
                    // 1px missing-tooth dent on an otherwise flat exterior wall
                    // Ensure open front diagonals are transparent so we NEVER bridge gaps between legs/arms!
                    bool nw = IsOpaque(copy, w, h, x - 1, y - 1);
                    bool ne = IsOpaque(copy, w, h, x + 1, y - 1);
                    bool sw = IsOpaque(copy, w, h, x - 1, y + 1);
                    bool se = IsOpaque(copy, w, h, x + 1, y + 1);

                    if (!n && !nw && !ne && sw && se) shouldFill = true;      // Top flat wall notch
                    else if (!s && !sw && !se && nw && ne) shouldFill = true; // Bottom flat wall notch
                    else if (!wN && !nw && !sw && ne && se) shouldFill = true; // Left flat wall notch
                    else if (!e && !ne && !se && nw && sw) shouldFill = true; // Right flat wall notch
                }

                if (shouldFill)
                {
                    uint fillCol = PickCardinalModeColor(copy, w, h, x, y);
                    if ((fillCol >> 24) > 0)
                        WritePacked(bgra, idx, fillCol);
                }
            }
        }
    }

    private static bool ClipSinglePixelBumpsPass(byte[] bgra, int w, int h, int level)
    {
        byte[] copy = (byte[])bgra.Clone();
        bool anyClipped = false;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                if (copy[idx + 3] == 0) continue;

                bool n = IsOpaque(copy, w, h, x, y - 1);
                bool s = IsOpaque(copy, w, h, x, y + 1);
                bool wN = IsOpaque(copy, w, h, x - 1, y);
                bool e = IsOpaque(copy, w, h, x + 1, y);

                int card = (n ? 1 : 0) + (s ? 1 : 0) + (wN ? 1 : 0) + (e ? 1 : 0);
                if (card >= 3) continue;

                bool nw = IsOpaque(copy, w, h, x - 1, y - 1);
                bool ne = IsOpaque(copy, w, h, x + 1, y - 1);
                bool sw = IsOpaque(copy, w, h, x - 1, y + 1);
                bool se = IsOpaque(copy, w, h, x + 1, y + 1);
                int diag = (nw ? 1 : 0) + (ne ? 1 : 0) + (sw ? 1 : 0) + (se ? 1 : 0);

                bool clip = false;

                if (card == 0)
                {
                    if (diag == 0)
                    {
                        // Isolated floating 1px orphan speck
                        clip = true;
                    }
                    else if (diag == 1)
                    {
                        // 1px diagonal corner burr hanging off a solid corner vs tip of a 1px diagonal line
                        int dx = nw || sw ? -1 : 1;
                        int dy = nw || ne ? -1 : 1;
                        int neighborCard = CountCardinalNeighbors(copy, w, h, x + dx, y + dy);
                        if (neighborCard >= 2 || level >= 3)
                            clip = true;
                    }
                    else if (level >= 3)
                    {
                        clip = true;
                    }
                }
                else if (card == 1)
                {
                    // Single cardinal attachment: check direction (dx, dy) pointing into the body
                    int bx = e ? 1 : (wN ? -1 : 0);
                    int by = s ? 1 : (n ? -1 : 0);

                    // Perpendicular vector
                    int px = -by;
                    int py = bx;

                    // Front diagonals must be open (not a diagonal bridge to another part)
                    bool frontDiag1 = IsOpaque(copy, w, h, x - bx + px, y - by + py);
                    bool frontDiag2 = IsOpaque(copy, w, h, x - bx - px, y - by - py);

                    if (!frontDiag1 && !frontDiag2)
                    {
                        bool backFlank1 = IsOpaque(copy, w, h, x + bx + px, y + by + py);
                        bool backFlank2 = IsOpaque(copy, w, h, x + bx - px, y + by - py);

                        if (level == 1)
                        {
                            // Strict flat-wall 1px wart: both flanking base pixels are opaque
                            clip = backFlank1 && backFlank2;
                        }
                        else if (level == 2)
                        {
                            // Flat-wall wart OR corner spur attached to a solid 3x2 backing mass (protects 1px thin swords/antennas!)
                            if (backFlank1 && backFlank2)
                            {
                                clip = true;
                            }
                            else if (backFlank1 || backFlank2)
                            {
                                int backingMass = CountBackingBlock(copy, w, h, x, y, bx, by, px, py);
                                clip = backingMass >= 4;
                            }
                        }
                        else // level >= 3
                        {
                            // Aggressive: clip all protruding 1px tips
                            clip = true;
                        }
                    }
                }
                else if (card == 2 && level >= 3)
                {
                    // Level 3: clip asymmetric 1px corner spikes protruding off otherwise flat/sloped walls
                    // Specifically an orthogonal corner (e.g. S & E opaque, N & W & NW & NE & SW transparent)
                    // where the pixel sticks out beyond a clean diagonal bevel.
                    if (!n && !wN && s && e && !nw && !ne && !sw && se)
                    {
                        // Top-left corner: only clip if it's an isolated tooth (neither S+1 nor E+1 continues a straight rectangle edge)
                        bool continuesRight = IsOpaque(copy, w, h, x + 2, y) && !IsOpaque(copy, w, h, x + 1, y - 1);
                        bool continuesDown = IsOpaque(copy, w, h, x, y + 2) && !IsOpaque(copy, w, h, x - 1, y + 1);
                        if (!continuesRight || !continuesDown)
                        {
                            if (IsOpaque(copy, w, h, x + 1, y - 1) || IsOpaque(copy, w, h, x - 1, y + 1))
                                clip = true;
                        }
                    }
                }

                if (clip)
                {
                    bgra[idx] = 0;
                    bgra[idx + 1] = 0;
                    bgra[idx + 2] = 0;
                    bgra[idx + 3] = 0;
                    anyClipped = true;
                }
            }
        }

        return anyClipped;
    }

    /// <summary>
    /// Removes isolated 1-pixel color noise specks inside opaque regions without disturbing 1px lines or Bayer dithering.
    /// </summary>
    public static void CleanInteriorColorSpecks(byte[] bgra, int w, int h)
    {
        if (w < 3 || h < 3) return;
        byte[] copy = (byte[])bgra.Clone();

        int[] dx8 = { -1, 0, 1, -1, 1, -1, 0, 1 };
        int[] dy8 = { -1, -1, -1, 0, 0, 1, 1, 1 };
        int[] dx4 = { 0, 0, -1, 1 };
        int[] dy4 = { -1, 1, 0, 0 };

        Span<uint> cardColors = stackalloc uint[4];

        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                int idx = (y * w + x) * 4;
                if (copy[idx + 3] == 0) continue;

                uint selfRgb = ReadRgb24(copy, idx);

                // Check if ANY of the 8 neighbors shares this color (preserves 1px lines and Bayer dither patterns!)
                bool hasSameNeighbor = false;
                for (int n = 0; n < 8; n++)
                {
                    int nIdx = ((y + dy8[n]) * w + (x + dx8[n])) * 4;
                    if (copy[nIdx + 3] > 0 && ReadRgb24(copy, nIdx) == selfRgb)
                    {
                        hasSameNeighbor = true;
                        break;
                    }
                }
                if (hasSameNeighbor) continue;

                // Count opaque cardinal neighbor colors
                int opaqueCard = 0;
                for (int c = 0; c < 4; c++)
                {
                    int cIdx = ((y + dy4[c]) * w + (x + dx4[c])) * 4;
                    if (copy[cIdx + 3] > 0)
                        cardColors[opaqueCard++] = ReadRgb24(copy, cIdx);
                }

                if (opaqueCard < 3) continue;

                // Replace if >= 3 cardinal neighbors agree on a single color
                for (int i = 0; i < opaqueCard; i++)
                {
                    uint cand = cardColors[i];
                    int matches = 0;
                    for (int j = 0; j < opaqueCard; j++)
                        if (cardColors[j] == cand) matches++;

                    if (matches >= 3)
                    {
                        bgra[idx] = (byte)(cand & 0xFF);
                        bgra[idx + 1] = (byte)((cand >> 8) & 0xFF);
                        bgra[idx + 2] = (byte)((cand >> 16) & 0xFF);
                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Strips blocky 90-degree protruding L-corner double pixels added during an outline pass
    /// so outlines stay sleek and uniform around diagonal slopes.
    /// </summary>
    public static void ChamferOutlineCorners(byte[] bgra, byte[] preOutlineAlpha, int w, int h)
    {
        if (w < 3 || h < 3) return;
        byte[] copy = (byte[])bgra.Clone();

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int pIdx = y * w + x;
                int idx = pIdx * 4;

                // Only consider pixels that were added by the outline pass
                if (preOutlineAlpha[pIdx] != 0 || copy[idx + 3] == 0)
                    continue;

                bool n = IsOpaque(copy, w, h, x, y - 1);
                bool s = IsOpaque(copy, w, h, x, y + 1);
                bool wN = IsOpaque(copy, w, h, x - 1, y);
                bool e = IsOpaque(copy, w, h, x + 1, y);
                int card = (n ? 1 : 0) + (s ? 1 : 0) + (wN ? 1 : 0) + (e ? 1 : 0);
                if (card != 2) continue;

                bool nw = IsOpaque(copy, w, h, x - 1, y - 1);
                bool ne = IsOpaque(copy, w, h, x + 1, y - 1);
                bool sw = IsOpaque(copy, w, h, x - 1, y + 1);
                bool se = IsOpaque(copy, w, h, x + 1, y + 1);

                // Protruding outer L-elbow of outline around an inner diagonal pixel:
                bool chamfer =
                    (!n && !wN && s && e && !nw && !ne && !sw && se) || // Top-Left L-elbow
                    (!n && !e && s && wN && !nw && !ne && !se && sw) || // Top-Right L-elbow
                    (!s && !wN && n && e && !sw && !se && !nw && ne) || // Bottom-Left L-elbow
                    (!s && !e && n && wN && !sw && !se && !ne && nw);   // Bottom-Right L-elbow

                if (chamfer)
                {
                    bgra[idx] = 0;
                    bgra[idx + 1] = 0;
                    bgra[idx + 2] = 0;
                    bgra[idx + 3] = 0;
                }
            }
        }
    }

    private static int CountBackingBlock(byte[] buf, int w, int h, int x, int y, int bx, int by, int px, int py)
    {
        int count = 0;
        for (int depth = 1; depth <= 2; depth++)
        {
            for (int side = -1; side <= 1; side++)
            {
                int tx = x + bx * depth + px * side;
                int ty = y + by * depth + py * side;
                if (IsOpaque(buf, w, h, tx, ty))
                    count++;
            }
        }
        return count;
    }

    private static int CountCardinalNeighbors(byte[] buf, int w, int h, int x, int y)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return 0;
        return (IsOpaque(buf, w, h, x, y - 1) ? 1 : 0) +
               (IsOpaque(buf, w, h, x, y + 1) ? 1 : 0) +
               (IsOpaque(buf, w, h, x - 1, y) ? 1 : 0) +
               (IsOpaque(buf, w, h, x + 1, y) ? 1 : 0);
    }

    private static uint PickCardinalModeColor(byte[] buf, int w, int h, int x, int y)
    {
        Span<uint> cols = stackalloc uint[4];
        int count = 0;
        if (IsOpaque(buf, w, h, x - 1, y)) cols[count++] = ReadPacked(buf, (y * w + (x - 1)) * 4);
        if (IsOpaque(buf, w, h, x + 1, y)) cols[count++] = ReadPacked(buf, (y * w + (x + 1)) * 4);
        if (IsOpaque(buf, w, h, x, y - 1)) cols[count++] = ReadPacked(buf, ((y - 1) * w + x) * 4);
        if (IsOpaque(buf, w, h, x, y + 1)) cols[count++] = ReadPacked(buf, ((y + 1) * w + x) * 4);

        if (count == 0) return 0;

        uint best = cols[0];
        int bestFreq = 1;
        for (int i = 0; i < count; i++)
        {
            int freq = 0;
            for (int j = 0; j < count; j++)
                if ((cols[j] & 0x00FFFFFF) == (cols[i] & 0x00FFFFFF)) freq++;
            if (freq > bestFreq)
            {
                bestFreq = freq;
                best = cols[i];
            }
        }
        return best;
    }

    private static bool IsOpaque(byte[] buf, int w, int h, int x, int y)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return false;
        return buf[(y * w + x) * 4 + 3] > 0;
    }

    private static uint ReadPacked(byte[] buf, int idx)
    {
        return (uint)(buf[idx] | (buf[idx + 1] << 8) | (buf[idx + 2] << 16) | (buf[idx + 3] << 24));
    }

    private static uint ReadRgb24(byte[] buf, int idx)
    {
        return (uint)(buf[idx] | (buf[idx + 1] << 8) | (buf[idx + 2] << 16));
    }

    private static void WritePacked(byte[] buf, int idx, uint packed)
    {
        buf[idx] = (byte)(packed & 0xFF);
        buf[idx + 1] = (byte)((packed >> 8) & 0xFF);
        buf[idx + 2] = (byte)((packed >> 16) & 0xFF);
        buf[idx + 3] = (byte)((packed >> 24) & 0xFF);
    }
}
