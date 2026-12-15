using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Graphics;

/// <summary>
/// Inverse operations of rendering: pixel indices → NCGR data (same layout as when reading:
/// linear, 8x8 tiles or OAM blocks), colors → BGR555, and color reduction.
/// </summary>
public static class NcgrEncoding
{
    /// <summary>
    /// Packs the indices (row by row, <paramref name="ncgr"/>.Width x Height) into an array of the same
    /// size as <see cref="Ncgr.Data"/>, using the layout of <paramref name="ncgr"/> (Scanned, Blocks or tiles).
    /// Bytes not covered by the image are taken from the original.
    /// </summary>
    public static byte[] PackIndices(Ncgr ncgr, ReadOnlySpan<byte> indices)
    {
        int w = ncgr.Width;
        int h = ncgr.Height;
        if (indices.Length != w * h)
        {
            throw new ArgumentException($"L'image doit faire {w}x{h} pixels.", nameof(indices));
        }

        byte[] data = (byte[])ncgr.Data.Clone();
        int max = ncgr.BitDepth == 4 ? 15 : 255;

        void Write(int i, byte value)
        {
            if (value > max)
            {
                throw new ArgumentException($"Indice de couleur {value} trop grand ({ncgr.BitDepth} bits par pixel).");
            }

            if (ncgr.BitDepth == 8)
            {
                if (i < data.Length)
                {
                    data[i] = value;
                }

                return;
            }

            int b = i / 2;
            if (b >= data.Length)
            {
                return;
            }

            data[b] = (i & 1) == 0 ? (byte)((data[b] & 0xF0) | value) : (byte)((data[b] & 0x0F) | value << 4);
        }

        if (!ncgr.IsScanned && ncgr.Blocks is { Count: > 0 } blocks)
        {
            int tile = 0;
            foreach ((int bx, int by, int bw, int bh) in blocks)
            {
                for (int ty = 0; ty < bh; ty++)
                {
                    for (int tx = 0; tx < bw; tx++, tile++)
                    {
                        for (int p = 0; p < 64; p++)
                        {
                            int x = (bx + tx) * 8 + p % 8;
                            int y = (by + ty) * 8 + p / 8;
                            if (x < w && y < h)
                            {
                                Write(tile * 64 + p, indices[y * w + x]);
                            }
                        }
                    }
                }
            }

            return data;
        }

        for (int i = 0; i < w * h; i++)
        {
            int x;
            int y;
            if (ncgr.IsScanned)
            {
                x = i % w;
                y = i / w;
            }
            else
            {
                int tile = i / 64;
                int inTile = i % 64;
                x = tile % ncgr.TilesWide * 8 + inTile % 8;
                y = tile / ncgr.TilesWide * 8 + inTile / 8;
            }

            if (y >= h)
            {
                break;
            }

            Write(i, indices[y * w + x]);
        }

        return data;
    }

    /// <summary>Color 0xAABBGGRR → BGR555 (exact inverse of <see cref="Nclr.Bgr555ToRgba"/>).</summary>
    public static ushort RgbaToBgr555(uint c)
    {
        uint r = (c & 0xFF) >> 3;
        uint g = ((c >> 8) & 0xFF) >> 3;
        uint b = ((c >> 16) & 0xFF) >> 3;
        return (ushort)(r | g << 5 | b << 10);
    }

    /// <summary>Color reduced to DS precision (5 bits per component), opaque.</summary>
    public static uint ToDsColor(uint c)
    {
        return Nclr.Bgr555ToRgba(RgbaToBgr555(c));
    }

    /// <summary>
    /// Replaces the colors of palette no. <paramref name="paletteIndex"/> in an NCLR file.
    /// A color whose displayed value does not change keeps its original bytes (bit 15 included).
    /// </summary>
    public static byte[] WriteNclrColors(ReadOnlySpan<byte> nclr, int paletteIndex, IReadOnlyList<uint> colors)
    {
        byte[] data = nclr.ToArray();
        int sec = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x0C));
        int depth = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(sec + 0x08));
        int offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(sec + 0x14));
        int start = sec + 0x08 + offset;
        int perPalette = depth == 4 ? 256 : 16;
        for (int i = 0; i < colors.Count && i < perPalette; i++)
        {
            int pos = start + (paletteIndex * perPalette + i) * 2;
            if (pos + 2 > data.Length)
            {
                break;
            }

            ushort old = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
            if (Nclr.Bgr555ToRgba(old) == (ToDsColor(colors[i]) | 0xFF000000))
            {
                continue;
            }

            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(pos), RgbaToBgr555(colors[i]));
        }

        return data;
    }

    /// <summary>
    /// Deterministic color reduction (median cut): returns a palette of at most
    /// <paramref name="maxColors"/> colors (DS precision) and the index of each opaque pixel
    /// (transparent pixels, alpha &lt; 128, get -1).
    /// </summary>
    public static (List<uint> Palette, int[] Indices) Quantize(RgbaImage image, int maxColors)
    {
        int n = image.Width * image.Height;
        uint[] colors = new uint[n];
        var opaque = new List<uint>();
        for (int i = 0; i < n; i++)
        {
            uint c = BinaryPrimitives.ReadUInt32LittleEndian(image.Pixels.AsSpan(i * 4));
            colors[i] = c >> 24 < 128 ? 0 : ToDsColor(c);
            if (c >> 24 >= 128)
            {
                opaque.Add(colors[i]);
            }
        }

        var distinct = opaque.Distinct().OrderBy(c => c).ToList();
        List<uint> palette;
        if (distinct.Count <= maxColors)
        {
            palette = distinct;
        }
        else
        {
            var boxes = new List<List<uint>> { opaque.OrderBy(c => c).ToList() };
            while (boxes.Count < maxColors)
            {
                // Splits the box with the largest extent, along its widest component.
                int best = -1;
                int bestRange = 0;
                int bestChannel = 0;
                for (int b = 0; b < boxes.Count; b++)
                {
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int min = 255;
                        int max = 0;
                        foreach (uint c in boxes[b])
                        {
                            int v = (int)(c >> (ch * 8)) & 0xFF;
                            min = Math.Min(min, v);
                            max = Math.Max(max, v);
                        }

                        if (boxes[b].Count > 1 && max - min > bestRange)
                        {
                            (best, bestRange, bestChannel) = (b, max - min, ch);
                        }
                    }
                }

                if (best < 0)
                {
                    break;
                }

                var sorted = boxes[best].OrderBy(c => (c >> (bestChannel * 8)) & 0xFF).ThenBy(c => c).ToList();
                int mid = sorted.Count / 2;
                boxes[best] = sorted[..mid];
                boxes.Add(sorted[mid..]);
            }

            palette = boxes.Select(Average).Distinct().ToList();
        }

        var cache = new Dictionary<uint, int>();
        int[] indices = new int[n];
        for (int i = 0; i < n; i++)
        {
            uint c = colors[i];
            if (c == 0)
            {
                indices[i] = -1;
                continue;
            }

            if (!cache.TryGetValue(c, out int idx))
            {
                cache[c] = idx = Nearest(palette, c);
            }

            indices[i] = idx;
        }

        return (palette, indices);
    }

    private static uint Average(List<uint> box)
    {
        long r = 0;
        long g = 0;
        long b = 0;
        foreach (uint c in box)
        {
            r += c & 0xFF;
            g += (c >> 8) & 0xFF;
            b += (c >> 16) & 0xFF;
        }

        int n = box.Count;
        return ToDsColor((uint)(r / n) | (uint)(g / n) << 8 | (uint)(b / n) << 16 | 0xFF000000) | 0xFF000000;
    }

    /// <summary>Returns the index of the palette color closest to the given color.</summary>
    public static int Nearest(IReadOnlyList<uint> palette, uint c)
    {
        int best = 0;
        long bestDist = long.MaxValue;
        for (int i = 0; i < palette.Count; i++)
        {
            uint p = palette[i];
            long dr = (long)(c & 0xFF) - (p & 0xFF);
            long dg = (long)((c >> 8) & 0xFF) - ((p >> 8) & 0xFF);
            long db = (long)((c >> 16) & 0xFF) - ((p >> 16) & 0xFF);
            long d = dr * dr + dg * dg + db * db;
            if (d < bestDist)
            {
                (best, bestDist) = (i, d);
            }
        }

        return best;
    }
}
