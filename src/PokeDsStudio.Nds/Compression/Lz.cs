using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Compression;

/// <summary>
/// DS "BIOS" LZ77 compression: LZ10 (type 0x10) and LZ11 (type 0x11) variants.
/// Gen 4 mostly uses LZ10, Gen 5 mostly LZ11 (graphics, some data files).
/// </summary>
public static class Lz
{
    /// <summary>Type byte of the LZ10 variant.</summary>
    public const byte TypeLz10 = 0x10;

    /// <summary>Type byte of the LZ11 variant.</summary>
    public const byte TypeLz11 = 0x11;

    private const int WindowSize = 0x1000;

    /// <summary>Tests whether the data looks like a valid LZ10/LZ11 block (heuristic).</summary>
    public static bool LooksCompressed(ReadOnlySpan<byte> data)
    {
        if (data.Length < 5 || (data[0] != TypeLz10 && data[0] != TypeLz11))
        {
            return false;
        }

        int size = data[1] | data[2] << 8 | data[3] << 16;
        if (size == 0 && data.Length >= 8)
        {
            size = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        }
        // Plausible ratio: rarely more than x16, never less than half.
        return size > 0 && size >= data.Length / 2 && size <= data.Length * 16L + 64;
    }

    /// <summary>
    /// Decompresses an LZ10 or LZ11 block starting with its 4-byte header, and throws InvalidDataException if it is too
    /// short.
    /// </summary>
    public static byte[] Decompress(ReadOnlySpan<byte> src)
    {
        if (src.Length < 4)
        {
            throw new InvalidDataException("Bloc LZ trop court.");
        }

        byte type = src[0];
        int size = src[1] | src[2] << 8 | src[3] << 16;
        int pos = 4;
        if (size == 0)
        {
            size = BinaryPrimitives.ReadInt32LittleEndian(src[4..]);
            pos = 8;
        }

        return type switch
        {
            TypeLz10 => DecompressLz10(src, pos, size),
            TypeLz11 => DecompressLz11(src, pos, size),
            _ => throw new InvalidDataException($"Type de compression LZ inconnu : 0x{type:X2}."),
        };
    }

    private static byte[] DecompressLz10(ReadOnlySpan<byte> src, int pos, int size)
    {
        byte[] dst = new byte[size];
        int d = 0;
        while (d < size)
        {
            byte flags = src[pos++];
            for (int bit = 0x80; bit != 0 && d < size; bit >>= 1)
            {
                if ((flags & bit) == 0)
                {
                    dst[d++] = src[pos++];
                    continue;
                }

                int b0 = src[pos++];
                int b1 = src[pos++];
                int len = (b0 >> 4) + 3;
                int disp = ((b0 & 0xF) << 8 | b1) + 1;
                CopyBack(dst, ref d, disp, len, size);
            }
        }

        return dst;
    }

    private static byte[] DecompressLz11(ReadOnlySpan<byte> src, int pos, int size)
    {
        byte[] dst = new byte[size];
        int d = 0;
        while (d < size)
        {
            byte flags = src[pos++];
            for (int bit = 0x80; bit != 0 && d < size; bit >>= 1)
            {
                if ((flags & bit) == 0)
                {
                    dst[d++] = src[pos++];
                    continue;
                }

                int b0 = src[pos++];
                int len;
                int disp;
                switch (b0 >> 4)
                {
                    case 0:
                    {
                        int b1 = src[pos++];
                        int b2 = src[pos++];
                        len = ((b0 & 0xF) << 4 | b1 >> 4) + 0x11;
                        disp = ((b1 & 0xF) << 8 | b2) + 1;
                        break;
                    }
                    case 1:
                    {
                        int b1 = src[pos++];
                        int b2 = src[pos++];
                        int b3 = src[pos++];
                        len = ((b0 & 0xF) << 12 | b1 << 4 | b2 >> 4) + 0x111;
                        disp = ((b2 & 0xF) << 8 | b3) + 1;
                        break;
                    }
                    default:
                    {
                        int b1 = src[pos++];
                        len = (b0 >> 4) + 1;
                        disp = ((b0 & 0xF) << 8 | b1) + 1;
                        break;
                    }
                }

                CopyBack(dst, ref d, disp, len, size);
            }
        }

        return dst;
    }

    private static void CopyBack(byte[] dst, ref int d, int disp, int len, int size)
    {
        if (disp > d)
        {
            throw new InvalidDataException("Bloc LZ corrompu (référence hors fenêtre).");
        }

        for (int i = 0; i < len && d < size; i++, d++)
        {
            dst[d] = dst[d - disp];
        }
    }

    /// <summary>Compresses data with the LZ10 format.</summary>
    public static byte[] CompressLz10(ReadOnlySpan<byte> src)
    {
        return Compress(src, TypeLz10);
    }

    /// <summary>Compresses data with the LZ11 format.</summary>
    public static byte[] CompressLz11(ReadOnlySpan<byte> src)
    {
        return Compress(src, TypeLz11);
    }

    /// <summary>
    /// Greedy compression with hash chains. The minimum distance is 2 (not 1)
    /// to stay compatible with decompression to VRAM (16-bit writes).
    /// </summary>
    private static byte[] Compress(ReadOnlySpan<byte> src, byte type)
    {
        int maxLen = type == TypeLz10 ? 0x12 : 0x10110;
        var output = new MemoryStream(src.Length / 2 + 16);

        if (src.Length is > 0 and <= 0xFFFFFF)
        {
            output.WriteByte(type);
            output.WriteByte((byte)src.Length);
            output.WriteByte((byte)(src.Length >> 8));
            output.WriteByte((byte)(src.Length >> 16));
        }
        else
        {
            output.WriteByte(type);
            output.Write([0, 0, 0]);
            Span<byte> ext = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(ext, src.Length);
            output.Write(ext);
        }

        var finder = new MatchFinder(src, WindowSize, minDisp: 2);
        Span<byte> block = stackalloc byte[1 + 8 * 4];
        int pos = 0;
        while (pos < src.Length)
        {
            int flags = 0;
            int blockLen = 1;
            for (int i = 0; i < 8 && pos < src.Length; i++)
            {
                (int len, int disp) = finder.Find(pos, maxLen);
                if (len >= 3)
                {
                    flags |= 0x80 >> i;
                    blockLen += EncodeToken(block[blockLen..], type, len, disp);
                    finder.Advance(pos, len);
                    pos += len;
                }
                else
                {
                    block[blockLen++] = src[pos];
                    finder.Advance(pos, 1);
                    pos++;
                }
            }

            block[0] = (byte)flags;
            output.Write(block[..blockLen]);
        }

        while (output.Length % 4 != 0)
        {
            output.WriteByte(0);
        }

        return output.ToArray();
    }

    private static int EncodeToken(Span<byte> dst, byte type, int len, int disp)
    {
        int d = disp - 1;
        if (type == TypeLz10)
        {
            dst[0] = (byte)((len - 3) << 4 | d >> 8);
            dst[1] = (byte)d;
            return 2;
        }

        if (len <= 0x10)
        {
            dst[0] = (byte)((len - 1) << 4 | d >> 8);
            dst[1] = (byte)d;
            return 2;
        }

        if (len <= 0x110)
        {
            int l = len - 0x11;
            dst[0] = (byte)(l >> 4);
            dst[1] = (byte)((l & 0xF) << 4 | d >> 8);
            dst[2] = (byte)d;
            return 3;
        }

        {
            int l = len - 0x111;
            dst[0] = (byte)(0x10 | l >> 12);
            dst[1] = (byte)(l >> 4);
            dst[2] = (byte)((l & 0xF) << 4 | d >> 8);
            dst[3] = (byte)d;
            return 4;
        }
    }
}

/// <summary>Match search in a sliding window (3-byte hash chains).</summary>
internal ref struct MatchFinder
{
    private const int HashBits = 15;
    private const int MaxChain = 512;

    private readonly ReadOnlySpan<byte> _src;
    private readonly int _window;
    private readonly int _minDisp;
    private readonly int[] _head;
    private readonly int[] _prev;

    public MatchFinder(ReadOnlySpan<byte> src, int window, int minDisp)
    {
        _src = src;
        _window = window;
        _minDisp = minDisp;
        _head = new int[1 << HashBits];
        Array.Fill(_head, -1);
        _prev = new int[Math.Max(src.Length, 1)];
    }

    private readonly int Hash(int pos)
    {
        return ((_src[pos] << 10) ^ (_src[pos + 1] << 5) ^ _src[pos + 2]) & ((1 << HashBits) - 1);
    }

    public readonly (int Length, int Distance) Find(int pos, int maxLen)
    {
        if (pos + 3 > _src.Length)
        {
            return (0, 0);
        }

        int limit = Math.Min(maxLen, _src.Length - pos);
        int bestLen = 0;
        int bestDisp = 0;
        int candidate = _head[Hash(pos)];
        for (int chain = 0; candidate >= 0 && chain < MaxChain; chain++, candidate = _prev[candidate])
        {
            int disp = pos - candidate;
            if (disp > _window)
            {
                break;
            }

            if (disp < _minDisp)
            {
                continue;
            }

            int len = 0;
            while (len < limit && _src[candidate + len] == _src[pos + len])
            {
                len++;
            }

            if (len > bestLen)
            {
                bestLen = len;
                bestDisp = disp;
                if (len == limit)
                {
                    break;
                }
            }
        }

        return (bestLen, bestDisp);
    }

    public readonly void Advance(int pos, int count)
    {
        for (int i = pos; i < pos + count; i++)
        {
            if (i + 3 > _src.Length)
            {
                return;
            }

            int h = Hash(i);
            _prev[i] = _head[h];
            _head[h] = i;
        }
    }
}
