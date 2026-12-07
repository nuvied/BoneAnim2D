using System.IO;
using System.Windows.Media.Imaging;

namespace BoneAnim2D.Engine;

/// <summary>
/// Zero-dependency animated GIF89a exporter using WPF's GifBitmapEncoder for LZW/palette encoding
/// combined with proper NETSCAPE2.0 looping + per-frame Graphic Control Extension timing & disposal.
/// </summary>
public static class GifExporter
{
    public static void SaveAnimatedGif(List<BitmapSource> frames, int fps, bool loop, string filePath)
    {
        if (frames.Count == 0)
            throw new InvalidOperationException("No frames to export.");

        ushort delayCs = (ushort)Math.Clamp((int)Math.Round(100.0 / Math.Max(1, fps)), 2, 65535);
        int width = frames[0].PixelWidth;
        int height = frames[0].PixelHeight;

        using var outStream = File.Create(filePath);
        using var writer = new BinaryWriter(outStream);

        // GIF89a Header + Logical Screen Descriptor
        writer.Write("GIF89a"u8.ToArray());
        writer.Write((ushort)width);
        writer.Write((ushort)height);
        writer.Write((byte)0x00); // No Global Color Table (each frame carries its own local table)
        writer.Write((byte)0x00); // Background color index
        writer.Write((byte)0x00); // Pixel aspect ratio

        // NETSCAPE2.0 Application Extension for infinite looping
        if (loop)
        {
            writer.Write(new byte[]
            {
                0x21, 0xFF, 0x0B,
                (byte)'N', (byte)'E', (byte)'T', (byte)'S', (byte)'C', (byte)'A', (byte)'P', (byte)'E', (byte)'2', (byte)'.', (byte)'0',
                0x03, 0x01,
                0x00, 0x00, // 0 = loop forever
                0x00
            });
        }

        // Encode each frame with WPF GifBitmapEncoder and extract its color table + image descriptor + LZW data
        foreach (var frame in frames)
        {
            var singleEnc = new GifBitmapEncoder();
            singleEnc.Frames.Add(BitmapFrame.Create(frame));
            using var ms = new MemoryStream();
            singleEnc.Save(ms);
            byte[] raw = ms.ToArray();

            WriteSingleGifFrame(writer, raw, delayCs);
        }

        // GIF Trailer
        writer.Write((byte)0x3B);
    }

    private static void WriteSingleGifFrame(BinaryWriter writer, byte[] gifBytes, ushort delayCs)
    {
        if (gifBytes.Length < 14) return;

        // Parse Logical Screen Descriptor of single-frame GIF to find Global Color Table
        byte lsdPacked = gifBytes[10];
        bool hasGct = (lsdPacked & 0x80) != 0;
        int gctSizeBits = lsdPacked & 0x07;
        int gctBytes = hasGct ? 3 * (1 << (gctSizeBits + 1)) : 0;
        int pos = 13 + gctBytes;

        byte transparentIndex = 0;
        bool hasTransparency = false;

        // Scan blocks for Graphic Control Extension & Image Descriptor
        while (pos < gifBytes.Length)
        {
            byte blockId = gifBytes[pos];
            if (blockId == 0x3B) break; // Trailer

            if (blockId == 0x21) // Extension
            {
                byte label = gifBytes[pos + 1];
                if (label == 0xF9 && pos + 7 < gifBytes.Length) // GCE
                {
                    byte gcePacked = gifBytes[pos + 3];
                    hasTransparency = (gcePacked & 0x01) != 0;
                    transparentIndex = gifBytes[pos + 6];
                }
                pos += 2;
                while (pos < gifBytes.Length && gifBytes[pos] != 0)
                    pos += 1 + gifBytes[pos];
                pos++; // Skip block terminator
            }
            else if (blockId == 0x2C) // Image Descriptor
            {
                // Write our clean Graphic Control Extension: disposal = 2 (restore to background)
                byte gceFlags = (byte)((2 << 2) | (hasTransparency ? 1 : 0));
                writer.Write((byte)0x21);
                writer.Write((byte)0xF9);
                writer.Write((byte)0x04);
                writer.Write(gceFlags);
                writer.Write(delayCs);
                writer.Write(transparentIndex);
                writer.Write((byte)0x00);

                // Write Image Descriptor (attaching the single-frame GIF's GCT as a Local Color Table)
                writer.Write(gifBytes, pos, 9); // 0x2C + left + top + width + height
                byte imgPacked = gifBytes[pos + 9];
                bool hasLct = (imgPacked & 0x80) != 0;

                if (!hasLct && hasGct)
                {
                    byte newPacked = (byte)(imgPacked | 0x80 | gctSizeBits);
                    writer.Write(newPacked);
                    writer.Write(gifBytes, 13, gctBytes); // Copy GCT as LCT
                }
                else
                {
                    writer.Write(imgPacked);
                    if (hasLct)
                    {
                        int lctBytes = 3 * (1 << ((imgPacked & 0x07) + 1));
                        writer.Write(gifBytes, pos + 10, lctBytes);
                        pos += lctBytes;
                    }
                }

                pos += 10;

                // Write LZW Minimum Code Size + Sub-blocks
                writer.Write(gifBytes[pos++]);
                while (pos < gifBytes.Length)
                {
                    byte subLen = gifBytes[pos++];
                    writer.Write(subLen);
                    if (subLen == 0) break;
                    writer.Write(gifBytes, pos, subLen);
                    pos += subLen;
                }
                break;
            }
            else
            {
                break;
            }
        }
    }
}
