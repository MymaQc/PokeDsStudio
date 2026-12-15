using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Graphics;

/// <summary>32-bit RGBA image (bytes R, G, B, A), ready to be displayed.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels)
{
    public RgbaImage Crop(int x, int y, int width, int height)
    {
        var dst = new byte[width * height * 4];
        for (int row = 0; row < height; row++)
            Pixels.AsSpan(((y + row) * Width + x) * 4, width * 4).CopyTo(dst.AsSpan(row * width * 4));
        return new RgbaImage(width, height, dst);
    }
}

/// <summary>NCLR palette ("RLCN"): BGR555 colors.</summary>
public sealed class Nclr
{
    public List<uint[]> Palettes { get; } = [];   // each color as 0xAABBGGRR

    public static bool IsNclr(ReadOnlySpan<byte> d) => d.Length > 0x28 && d[..4].SequenceEqual("RLCN"u8);

    public static Nclr Parse(ReadOnlySpan<byte> data)
    {
        if (!IsNclr(data))
            throw new InvalidDataException("Ce fichier n'est pas une palette NCLR.");
        int sec = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0C..]);
        int depth = BinaryPrimitives.ReadInt32LittleEndian(data[(sec + 0x08)..]);
        int size = BinaryPrimitives.ReadInt32LittleEndian(data[(sec + 0x10)..]);
        int offset = BinaryPrimitives.ReadInt32LittleEndian(data[(sec + 0x14)..]);
        int start = sec + 0x08 + offset;
        size = Math.Min(size, data.Length - start);
        if (size <= 0 || size > 0x10000)
            size = data.Length - start;

        int perPalette = depth == 4 ? 256 : 16;
        var result = new Nclr();
        int colors = size / 2;
        for (int p = 0; p * perPalette < colors; p++)
        {
            var pal = new uint[perPalette];
            for (int c = 0; c < perPalette && p * perPalette + c < colors; c++)
                pal[c] = Bgr555ToRgba(BinaryPrimitives.ReadUInt16LittleEndian(data[(start + (p * perPalette + c) * 2)..]));
            result.Palettes.Add(pal);
        }
        return result;
    }

    public static uint Bgr555ToRgba(ushort c)
    {
        uint r = (uint)(c & 0x1F), g = (uint)((c >> 5) & 0x1F), b = (uint)((c >> 10) & 0x1F);
        r = r << 3 | r >> 2;
        g = g << 3 | g >> 2;
        b = b << 3 | b >> 2;
        return 0xFF000000 | b << 16 | g << 8 | r;
    }
}

/// <summary>NCGR graphics ("RGCN"): 8x8 tiles or "scanned" (linear) image, 4 or 8 bpp.</summary>
public sealed class Ncgr
{
    public int TilesWide { get; init; }
    public int TilesTall { get; init; }
    public int BitDepth { get; init; }
    public bool Scanned { get; init; }
    /// <summary>Pixel data (packed palette indices).</summary>
    public byte[] Data { get; init; } = [];
    /// <summary>Position of the pixel data in the original file.</summary>
    public int DataOffset { get; init; }

    public static bool IsNcgr(ReadOnlySpan<byte> d) => d.Length > 0x30 && d[..4].SequenceEqual("RGCN"u8);

    public static Ncgr Parse(ReadOnlySpan<byte> data)
    {
        if (!IsNcgr(data))
            throw new InvalidDataException("Ce fichier n'est pas un graphisme NCGR.");
        int sec = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0C..]);
        int sectionSize = BinaryPrimitives.ReadInt32LittleEndian(data[(sec + 0x04)..]);
        int tall = BinaryPrimitives.ReadUInt16LittleEndian(data[(sec + 0x08)..]);
        int wide = BinaryPrimitives.ReadUInt16LittleEndian(data[(sec + 0x0A)..]);
        int depth = BinaryPrimitives.ReadInt32LittleEndian(data[(sec + 0x0C)..]) == 4 ? 8 : 4;
        bool scanned = data[sec + 0x14] != 0;
        int start = sec + 0x20;
        int length = Math.Min(sectionSize - 0x20, data.Length - start);

        if (tall == 0xFFFF || wide == 0xFFFF)
        {
            // Size not specified: assume a square image.
            int tiles = length / (depth * 8);
            wide = Math.Max(1, (int)Math.Sqrt(tiles));
            tall = Math.Max(1, tiles / wide);
        }
        return new Ncgr
        {
            TilesWide = wide,
            TilesTall = tall,
            BitDepth = depth,
            Scanned = scanned,
            Data = data.Slice(start, length).ToArray(),
            DataOffset = start,
        };
    }

    public int Width => TilesWide * 8;
    public int Height => TilesTall * 8;

    /// <summary>
    /// Optional split into blocks (OAM "cells", in tiles): tiles are stored block by block,
    /// each block row by row. Without a split, the image is a single block of TilesWide x TilesTall.
    /// </summary>
    public IReadOnlyList<(int X, int Y, int Width, int Height)>? Blocks { get; init; }

    /// <summary>Palette index of each pixel, in reading order (row by row).</summary>
    public byte[] GetIndices()
    {
        if (!Scanned && Blocks is { Count: > 0 })
            return GetIndicesFromBlocks(Blocks);

        int w = Width, h = Height;
        var indices = new byte[w * h];
        for (int i = 0; i < w * h; i++)
        {
            int x, y;
            if (Scanned)
            {
                x = i % w;
                y = i / w;
            }
            else
            {
                int tile = i / 64, inTile = i % 64;
                x = tile % TilesWide * 8 + inTile % 8;
                y = tile / TilesWide * 8 + inTile / 8;
            }
            if (y >= h)
                break;
            indices[y * w + x] = ReadIndex(i);
        }
        return indices;
    }

    private byte[] GetIndicesFromBlocks(IReadOnlyList<(int X, int Y, int Width, int Height)> blocks)
    {
        int w = Width, h = Height;
        var indices = new byte[w * h];
        int tile = 0;
        foreach (var (bx, by, bw, bh) in blocks)
            for (int ty = 0; ty < bh; ty++)
                for (int tx = 0; tx < bw; tx++, tile++)
                    for (int p = 0; p < 64; p++)
                    {
                        int x = (bx + tx) * 8 + p % 8, y = (by + ty) * 8 + p / 8;
                        if (x < w && y < h)
                            indices[y * w + x] = ReadIndex(tile * 64 + p);
                    }
        return indices;
    }

    private byte ReadIndex(int i)
    {
        if (BitDepth == 8)
            return i < Data.Length ? Data[i] : (byte)0;
        int b = i / 2;
        if (b >= Data.Length)
            return 0;
        return (byte)((i & 1) == 0 ? Data[b] & 0xF : Data[b] >> 4);
    }

    /// <summary>RGBA rendering; index 0 is transparent.</summary>
    public RgbaImage Render(uint[] palette, bool transparentZero = true)
    {
        var idx = GetIndices();
        var px = new byte[idx.Length * 4];
        for (int i = 0; i < idx.Length; i++)
        {
            uint c = idx[i] < palette.Length ? palette[idx[i]] : 0;
            if (transparentZero && idx[i] == 0)
                c = 0;
            BinaryPrimitives.WriteUInt32LittleEndian(px.AsSpan(i * 4), c);
        }
        return new RgbaImage(Width, Height, px);
    }
}
