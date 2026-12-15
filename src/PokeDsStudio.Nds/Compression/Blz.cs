using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Compression;

/// <summary>
/// "Backward LZ": compression used for the ARM9 and the overlays. The stream is read from the end
/// and decompressed in place by the game; an 8-byte footer describes the compressed area:
/// <c>[u32: compressedSize | headerSize &lt;&lt; 24][u32: extra bytes after decompression]</c>.
/// </summary>
public static class Blz
{
    private const int MinDisp = 3;
    private const int MaxDisp = 0xFFF + 3;
    private const int MaxLen = 0xF + 3;

    /// <summary>True if the BLZ footer is present and consistent.</summary>
    public static bool HasFooter(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8)
        {
            return false;
        }

        uint inc = BinaryPrimitives.ReadUInt32LittleEndian(data[^4..]);
        uint hdr = BinaryPrimitives.ReadUInt32LittleEndian(data[^8..]);
        int hdrLen = (int)(hdr >> 24);
        int encLen = (int)(hdr & 0xFFFFFF);
        return inc != 0 && hdrLen >= 8 && hdrLen <= 0x0B && encLen >= hdrLen && encLen <= data.Length;
    }

    /// <summary>
    /// Decompresses ARM9 or overlay data that ends with a backward LZ footer, or returns the data unchanged if there is
    /// none.
    /// </summary>
    public static byte[] Decompress(ReadOnlySpan<byte> data)
    {
        if (!HasFooter(data))
        {
            return data.ToArray();
        }

        int inc = BinaryPrimitives.ReadInt32LittleEndian(data[^4..]);
        uint hdr = BinaryPrimitives.ReadUInt32LittleEndian(data[^8..]);
        int hdrLen = (int)(hdr >> 24);
        int encLen = (int)(hdr & 0xFFFFFF);
        int decLen = data.Length - encLen;          // uncompressed prefix
        int pakLen = encLen - hdrLen;               // compressed stream
        int rawLen = data.Length + inc;

        byte[] output = new byte[rawLen];
        data[..decLen].CopyTo(output);

        int pak = decLen + pakLen;
        int raw = rawLen;
        while (raw > decLen)
        {
            if (pak <= decLen)
            {
                throw new InvalidDataException("Flux BLZ tronqué.");
            }

            byte flags = data[--pak];
            for (int mask = 0x80; mask != 0 && raw > decLen; mask >>= 1)
            {
                if ((flags & mask) == 0)
                {
                    output[--raw] = data[--pak];
                    continue;
                }

                int pos = data[--pak] << 8;
                pos |= data[--pak];
                int len = (pos >> 12) + 3;
                int disp = (pos & 0xFFF) + 3;
                if (len > raw - decLen)
                {
                    len = raw - decLen;
                }

                if (raw + disp - 1 >= rawLen)
                {
                    throw new InvalidDataException("Flux BLZ corrompu (référence hors limites).");
                }

                while (len-- > 0)
                {
                    raw--;
                    output[raw] = output[raw + disp];
                }
            }
        }

        return output;
    }

    /// <summary>
    /// Compresses <paramref name="raw"/> to BLZ, guaranteeing that in-place decompression
    /// (as done by the game) never overwrites bytes that have not been read yet.
    /// Returns null if compression yields no gain.
    /// </summary>
    /// <param name="raw">Uncompressed data.</param>
    /// <param name="minRawPrefix">Number of bytes that must be left uncompressed at the start (e.g. 0x4000 for the
    /// ARM9).</param>
    public static byte[]? Compress(ReadOnlySpan<byte> raw, int minRawPrefix = 0)
    {
        int prefix = Math.Clamp(minRawPrefix, 0, raw.Length);
        while (prefix < raw.Length)
        {
            (byte[] stream, int deficit) = EncodeTail(raw[prefix..]);
            if (deficit <= 0)
            {
                return Assemble(raw, prefix, stream);
            }

            prefix += deficit;   // leave the problematic part uncompressed, then try again
        }

        return null;
    }

    /// <summary>
    /// Encodes the area (read backwards) and computes the "deficit": by how much the stream read position
    /// would overtake the write position during in-place decompression (0 or less = safe).
    /// </summary>
    private static (byte[] Stream, int Deficit) EncodeTail(ReadOnlySpan<byte> region)
    {
        int n = region.Length;
        byte[] reversed = new byte[n];
        for (int i = 0; i < n; i++)
        {
            reversed[i] = region[n - 1 - i];
        }

        // "Forward" LZ encoding of the reversed data, recording for each symbol
        // the stream position and the amount of data produced, to check safety.
        var stream = new List<byte>(n);
        var checkpoints = new List<(int StreamPos, int OutPos)>();
        var finder = new MatchFinder(reversed, MaxDisp, MinDisp);
        int pos = 0;
        while (pos < n)
        {
            int flagIndex = stream.Count;
            stream.Add(0);
            int flags = 0;
            for (int i = 0; i < 8 && pos < n; i++)
            {
                checkpoints.Add((i == 0 ? flagIndex : stream.Count, pos));
                (int len, int disp) = finder.Find(pos, MaxLen);
                if (len >= 3)
                {
                    flags |= 0x80 >> i;
                    int v = (len - 3) << 12 | (disp - 3);
                    stream.Add((byte)(v >> 8));
                    stream.Add((byte)v);
                    finder.Advance(pos, len);
                    pos += len;
                }
                else
                {
                    stream.Add(reversed[pos]);
                    finder.Advance(pos, 1);
                    pos++;
                }
            }

            stream[flagIndex] = (byte)flags;
        }

        // At each point: (n - out) bytes remain to be written and (pakLen - streamPos) to be read.
        // The write must never fall below the read: (pakLen - streamPos) <= (n - out).
        int pakLen = stream.Count;
        int deficit = 0;
        foreach ((int streamPos, int outPos) in checkpoints)
        {
            deficit = Math.Max(deficit, (pakLen - streamPos) - (n - outPos));
        }
        // The final bytes of the uncompressed stream: leave at least the deficit size uncompressed.
        return (stream.ToArray(), deficit);
    }

    private static byte[]? Assemble(ReadOnlySpan<byte> raw, int prefix, byte[] stream)
    {
        int pakLen = stream.Length;
        int bodyLen = prefix + pakLen;
        int padded = (bodyLen + 8 + 3) & ~3;
        int hdrLen = padded - bodyLen;              // 8 to 11 bytes (padding + footer)
        int encLen = pakLen + hdrLen;
        int inc = raw.Length - padded;
        if (inc <= 0)
        {
            return null;
        }

        byte[] result = new byte[padded];
        raw[..prefix].CopyTo(result);
        // The stream is read backwards by the decompressor: write it reversed.
        for (int i = 0; i < pakLen; i++)
        {
            result[prefix + i] = stream[pakLen - 1 - i];
        }

        for (int i = bodyLen; i < padded - 8; i++)
        {
            result[i] = 0xFF;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(padded - 8), (uint)(encLen | hdrLen << 24));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(padded - 4), inc);
        return result;
    }
}
