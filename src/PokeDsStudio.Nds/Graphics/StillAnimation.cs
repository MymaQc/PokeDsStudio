using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Graphics;

/// <summary>Files of a Gen 5 animated sprite, without its palette or its general animation (NMAR), which are kept as
/// is.</summary>
public sealed record AnimatedSpriteFiles(byte[] Sheet, byte[] Cells, byte[] CellAnimations, byte[] MultiCells, byte[] Quads);

/// <summary>
/// Replaces the animated pieces of a Gen 5 sprite with a still image, so that an imported image
/// also shows in battle. The shape of the files is the one the game already uses for its single-piece sprites.
/// </summary>
public static class StillAnimation
{
    /// <summary>
    /// Builds the files from the image (color indices, 0 = transparent).
    /// The image is placed at the same spot as the current sprite: same middle, same feet.
    /// </summary>
    public static AnimatedSpriteFiles Build(AnimatedSpriteFiles current, byte[] nmar, ReadOnlySpan<byte> indices, int width, int height)
    {
        var sheet = Ncgr.Parse(current.Sheet);
        if (sheet.Width < width || sheet.Height < height || width != height || width is not (64 or 80 or 96))
        {
            throw new InvalidDataException("La planche de ce sprite animé ne peut pas recevoir l'image.");
        }

        // Sheet: the image at the top left.
        byte[] plane = new byte[sheet.Width * sheet.Height];
        int left = width;
        int right = -1;
        int bottom = -1;
        int top = height;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte c = indices[y * width + x];
                if (c == 0)
                {
                    continue;
                }

                plane[y * sheet.Width + x] = c;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
        }

        if (right < 0)
        {
            (left, right, top, bottom) = (0, width - 1, 0, height - 1);
        }

        byte[] newSheet = (byte[])current.Sheet.Clone();
        NcgrEncoding.PackIndices(sheet, plane).CopyTo(newSheet, sheet.DataOffset);

        // Position of the current sprite, at rest.
        (int oldLeft, int oldRight, int oldBottom) = Place(current, nmar);
        int x0 = (int)Math.Round((oldLeft + oldRight - left - right) / 2.0);
        int y0 = oldBottom - bottom;

        // A cell centered on the multi-cell element, as in the original single-piece files.
        int nodeY = y0 + height / 2;
        int tilesWide = sheet.Width / 8;
        var pieces = new List<(int X, int Y, int W, int H)>();
        int rest = width - 64;
        if (rest == 16)
        {
            pieces.AddRange([(0, 0, 64, 64), (64, 0, 16, 32), (64, 32, 16, 32), (0, 64, 32, 16), (32, 64, 32, 16), (64, 64, 16, 16)]);
        }
        else if (rest == 32)
        {
            pieces.AddRange([(0, 0, 64, 64), (64, 0, 32, 64), (0, 64, 64, 32), (64, 64, 32, 32)]);
        }
        else
        {
            pieces.Add((0, 0, 64, 64));
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(current.MultiCells.AsSpan(0x18));
        return new AnimatedSpriteFiles(newSheet,
            Cells(pieces, x0, -height / 2, tilesWide, width),
            OneFrame(),
            MultiCells(Offsets(Math.Max(1, count), nmar).Select(o => (-o.X, nodeY - o.Y)).ToArray()),
            Quads(current.Quads, x0, height / 2, width, height, left, right, y0 + bottom, right - left + 1, bottom - top + 1));
    }

    /// <summary>
    /// Offset given to each multi-cell by the general animation when the sprite is at rest: to be removed,
    /// so that the image ends up in the right place at the end of a trainer's entrance.
    /// </summary>
    private static (int X, int Y)[] Offsets(int count, byte[] nmar)
    {
        var result = new (int X, int Y)[count];
        bool[] known = new bool[count];
        List<AnimationSequence> sequences = Nanr.Parse(nmar).Sequences;
        for (int s = 0; s < sequences.Count; s++)
        {
            AnimationFrame[] frames = sequences[s].Frames;
            if (frames.Length == 0)
            {
                continue;
            }

            AnimationFrame rest = s == 0 && sequences[s].PlayMode == 1 ? frames[^1] : frames[0];
            if (rest.Index >= count || known[rest.Index])
            {
                continue;
            }

            known[rest.Index] = true;
            result[rest.Index] = (rest.X, rest.Y);
        }

        return result;
    }

    /// <summary>Bounds (left, right, bottom) of the sprite at rest, relative to its origin.</summary>
    private static (int Left, int Right, int Bottom) Place(AnimatedSpriteFiles files, byte[] nmar)
    {
        const int Size = 384;
        const int Ox = 192;
        const int Oy = 256;
        uint[] opaque = new uint[16];
        Array.Fill(opaque, 0xFFFFFFFF);
        var sprite = new AnimatedSprite(files.Sheet, files.Cells, files.CellAnimations, files.MultiCells, nmar, opaque);
        RgbaImage image = sprite.RenderAtRest(Size, Size, Ox, Oy);
        int left = Size;
        int right = -1;
        int bottom = -1;
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                if (image.Pixels[(y * Size + x) * 4 + 3] != 0)
                {
                    (left, right, bottom) = (Math.Min(left, x), Math.Max(right, x), y);
                }
            }
        }

        return right < 0 ? (-40, 39, -1) : (left - Ox, right - Ox, bottom - Oy);
    }

    /// <summary>Common header: signature, size, a single block.</summary>
    private static byte[] File(string magic, string block, int bodySize)
    {
        byte[] d = new byte[0x18 + bodySize];
        for (int i = 0; i < 4; i++)
        {
            d[i] = (byte)magic[i];
            d[0x10 + i] = (byte)block[i];
        }

        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 0x0100FEFF);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(8), d.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(12), 0x10);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(14), 1);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(0x14), d.Length - 0x10);
        return d;
    }

    private static void U16(byte[] d, int body, int v)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(0x18 + body), (ushort)v);
    }

    private static void U32(byte[] d, int body, int v)
    {
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(0x18 + body), v);
    }

    private static byte[] Cells(List<(int X, int Y, int W, int H)> pieces, int x0, int y0, int tilesWide, int width)
    {
        byte[] d = File("RECN", "KBEC", (0x18 + 8 + pieces.Count * 6 + 3) & ~3);
        U16(d, 0, 1);
        U32(d, 4, 0x18);
        U32(d, 8, 4);
        U16(d, 0x18, pieces.Count);
        U16(d, 0x1A, width / 6); // cell radius, in quarter pixels
        for (int i = 0; i < pieces.Count; i++)
        {
            (int x, int y, int w, int h) = pieces[i];
            (int shape, int size) = ShapeOf(w, h);
            U16(d, 0x20 + i * 6, shape << 14 | ((y0 + y) & 0xFF));
            U16(d, 0x22 + i * 6, size << 14 | ((x0 + x) & 0x1FF));
            U16(d, 0x24 + i * 6, y / 8 * tilesWide + x / 8);
        }

        return d;
    }

    private static (int Shape, int Size) ShapeOf(int w, int h)
    {
        for (int shape = 0; shape < 3; shape++)
        {
            for (int size = 0; size < 4; size++)
            {
                if (Ncer.s_sizes[shape, size] == (w, h))
                {
                    return (shape, size);
                }
            }
        }

        throw new InvalidOperationException("Taille de morceau inconnue.");
    }

    /// <summary>A single-frame animation: cell 0, with no transform.</summary>
    private static byte[] OneFrame()
    {
        byte[] d = File("RNAN", "KNBA", 0x34);
        U16(d, 0, 1);
        U16(d, 2, 1);
        U32(d, 4, 0x18);
        U32(d, 8, 0x28);
        U32(d, 12, 0x30);
        U16(d, 0x18, 1);    // one frame
        U16(d, 0x1E, 1);    // cells
        U32(d, 0x20, 2);    // looping
        U16(d, 0x2C, 4);    // duration
        U16(d, 0x2E, 0xBEEF);
        U16(d, 0x32, 0xCCCC);
        return d;
    }

    private static byte[] MultiCells((int X, int Y)[] places)
    {
        int count = places.Length;
        int nodes = 0x14 + count * 8;
        byte[] d = File("RCMN", "KBCM", nodes + count * 8);
        U16(d, 0, count);
        U16(d, 2, 0xBEEF);
        U32(d, 4, 0x14);
        U32(d, 8, nodes);
        for (int i = 0; i < count; i++)
        {
            U16(d, 0x14 + i * 8, 1);
            U16(d, 0x16 + i * 8, 1);
            U32(d, 0x18 + i * 8, i * 8);
            U16(d, nodes + i * 8 + 2, places[i].X);
            U16(d, nodes + i * 8 + 4, places[i].Y);
            U16(d, nodes + i * 8 + 6, 0x21);
        }

        return d;
    }

    /// <summary>
    /// Sheet rectangles drawn in battle: general size and position (Pokémon only, empty for
    /// trainers), then per cell 48 bytes: left, top (upwards), width, height and position in the sheet.
    /// </summary>
    private static byte[] Quads(byte[] current, int x0, int topUp, int width, int height,
        int left, int right, int bottom, int opaqueWidth, int opaqueHeight)
    {
        byte[] d = new byte[12 + 48 + 4];
        BinaryPrimitives.WriteInt32LittleEndian(d, 1);
        if (current.Length >= 12 && current.AsSpan(4, 4).IndexOfAnyExcept((byte)0) >= 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(4), (ushort)opaqueWidth);
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(6), (ushort)opaqueHeight);
            BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(8), (short)(x0 + (left + right + 1) / 2));
            BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(10), (short)(bottom + 1));
        }

        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(12), x0 << 8);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(16), topUp << 8);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(20), width << 12);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(24), height << 12);
        return d;
    }
}
