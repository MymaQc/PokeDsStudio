using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Patching;

/// <summary>
/// BPS (beat) format patches: only the difference between the original ROM and the modified ROM
/// is shared, never the ROM itself. Creation detects moved blocks (SourceCopy), which keeps the patch
/// small even when the rebuild shifted all the files.
/// </summary>
public static class BpsPatch
{
    private const int SourceRead = 0;
    private const int TargetRead = 1;
    private const int SourceCopy = 2;
    private const int TargetCopy = 3;
    private const int Block = 32;           // size of the blocks indexed in the source
    private const int MinMatch = Block;
    private const int HashBits = 24;

    /// <summary>
    /// Creates a BPS patch that turns the source data into the target data, with optional metadata text.
    /// </summary>
    public static byte[] Create(ReadOnlySpan<byte> source, ReadOnlySpan<byte> target, string metadata = "")
    {
        var output = new MemoryStream(1 << 20);
        output.Write("BPS1"u8);
        WriteNumber(output, (ulong)source.Length);
        WriteNumber(output, (ulong)target.Length);
        byte[] meta = System.Text.Encoding.UTF8.GetBytes(metadata);
        WriteNumber(output, (ulong)meta.Length);
        output.Write(meta);

        // Index of the source blocks (positions that are multiples of Block).
        int[] table = new int[1 << HashBits];
        Array.Fill(table, -1);
        for (int pos = 0; pos + Block <= source.Length; pos += Block)
        {
            table[HashBlock(source.Slice(pos, Block))] = pos;
        }

        long sourceRelative = 0;
        int targetPos = 0;
        int pendingLiteral = -1;

        void FlushLiteral(MemoryStream o, ReadOnlySpan<byte> t, int end)
        {
            if (pendingLiteral < 0)
            {
                return;
            }

            int len = end - pendingLiteral;
            WriteNumber(o, (ulong)(len - 1) << 2 | TargetRead);
            o.Write(t.Slice(pendingLiteral, len));
            pendingLiteral = -1;
        }

        while (targetPos < target.Length)
        {
            // 1) Same position in the source (most frequent case: header, ARM9…).
            int same = MatchLength(source, targetPos, target, targetPos);
            if (same >= 4)
            {
                FlushLiteral(output, target, targetPos);
                WriteNumber(output, (ulong)(same - 1) << 2 | SourceRead);
                targetPos += same;
                continue;
            }

            // 2) Identical block elsewhere in the source (moved file).
            if (targetPos + Block <= target.Length)
            {
                int candidate = table[HashBlock(target.Slice(targetPos, Block))];
                if (candidate >= 0)
                {
                    int len = MatchLength(source, candidate, target, targetPos);
                    if (len >= MinMatch)
                    {
                        FlushLiteral(output, target, targetPos);
                        WriteNumber(output, (ulong)(len - 1) << 2 | SourceCopy);
                        long rel = candidate - sourceRelative;
                        WriteNumber(output, (ulong)(Math.Abs(rel) << 1) | (rel < 0 ? 1UL : 0UL));
                        sourceRelative = candidate + len;
                        targetPos += len;
                        continue;
                    }
                }
            }

            // 3) Otherwise, a literal byte.
            if (pendingLiteral < 0)
            {
                pendingLiteral = targetPos;
            }

            targetPos++;
        }

        FlushLiteral(output, target, targetPos);

        Span<byte> footer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(footer, Crc32.Compute(source));
        output.Write(footer);
        BinaryPrimitives.WriteUInt32LittleEndian(footer, Crc32.Compute(target));
        output.Write(footer);
        BinaryPrimitives.WriteUInt32LittleEndian(footer, Crc32.Compute(output.GetBuffer().AsSpan(0, (int)output.Length)));
        output.Write(footer);
        return output.ToArray();
    }

    /// <summary>
    /// Applies a BPS patch to the source data and returns the result, throwing InvalidDataException if the patch is
    /// invalid.
    /// </summary>
    public static byte[] Apply(ReadOnlySpan<byte> source, ReadOnlySpan<byte> patch)
    {
        if (patch.Length < 16 || !patch[..4].SequenceEqual("BPS1"u8))
        {
            throw new InvalidDataException("Ce fichier n'est pas un patch BPS.");
        }

        uint patchCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch[^4..]);
        if (Crc32.Compute(patch[..^4]) != patchCrc)
        {
            throw new InvalidDataException("Patch BPS corrompu (CRC invalide).");
        }

        uint sourceCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch[^12..]);
        if (Crc32.Compute(source) != sourceCrc)
        {
            throw new InvalidDataException("Ce patch n'a pas été créé pour cette ROM (CRC de la source différent).");
        }

        int pos = 4;
        long sourceSize = (long)ReadNumber(patch, ref pos);
        long targetSize = (long)ReadNumber(patch, ref pos);
        int metaSize = (int)ReadNumber(patch, ref pos);
        pos += metaSize;
        if (sourceSize != source.Length)
        {
            throw new InvalidDataException("Taille de la ROM source inattendue.");
        }

        byte[] target = new byte[targetSize];
        int outPos = 0;
        long sourceRel = 0;
        long targetRel = 0;
        int end = patch.Length - 12;
        while (pos < end)
        {
            ulong data = ReadNumber(patch, ref pos);
            int command = (int)(data & 3);
            int length = (int)(data >> 2) + 1;
            switch (command)
            {
                case SourceRead:
                {
                    source.Slice(outPos, length).CopyTo(target.AsSpan(outPos));
                    outPos += length;
                    break;
                }
                case TargetRead:
                {
                    patch.Slice(pos, length).CopyTo(target.AsSpan(outPos));
                    pos += length;
                    outPos += length;
                    break;
                }
                case SourceCopy:
                {
                    ulong d = ReadNumber(patch, ref pos);
                    sourceRel += ((d & 1) != 0 ? -1 : 1) * (long)(d >> 1);
                    source.Slice((int)sourceRel, length).CopyTo(target.AsSpan(outPos));
                    sourceRel += length;
                    outPos += length;
                    break;
                }
                default:
                {
                    ulong d = ReadNumber(patch, ref pos);
                    targetRel += ((d & 1) != 0 ? -1 : 1) * (long)(d >> 1);
                    for (int i = 0; i < length; i++)
                    {
                        target[outPos++] = target[targetRel++];
                    }

                    break;
                }
            }
        }

        uint targetCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch[^8..]);
        if (Crc32.Compute(target) != targetCrc)
        {
            throw new InvalidDataException("Résultat du patch incorrect (CRC de la cible différent).");
        }

        return target;
    }

    private static int MatchLength(ReadOnlySpan<byte> a, int aPos, ReadOnlySpan<byte> b, int bPos)
    {
        if (aPos >= a.Length || bPos >= b.Length)
        {
            return 0;
        }

        int max = Math.Min(a.Length - aPos, b.Length - bPos);
        return a.Slice(aPos, max).CommonPrefixLength(b.Slice(bPos, max));
    }

    private static int HashBlock(ReadOnlySpan<byte> block)
    {
        ulong h = 14695981039346656037UL;
        for (int i = 0; i < block.Length; i += 8)
        {
            h = (h ^ BinaryPrimitives.ReadUInt64LittleEndian(block[i..])) * 1099511628211UL;
        }

        return (int)((h ^ (h >> 29)) & ((1UL << HashBits) - 1));
    }

    private static void WriteNumber(Stream s, ulong data)
    {
        while (true)
        {
            byte x = (byte)(data & 0x7F);
            data >>= 7;
            if (data == 0)
            {
                s.WriteByte((byte)(0x80 | x));
                return;
            }

            s.WriteByte(x);
            data--;
        }
    }

    private static ulong ReadNumber(ReadOnlySpan<byte> s, ref int pos)
    {
        ulong data = 0;
        ulong shift = 1;
        while (true)
        {
            byte x = s[pos++];
            data += (ulong)(x & 0x7F) * shift;
            if ((x & 0x80) != 0)
            {
                return data;
            }

            shift <<= 7;
            data += shift;
        }
    }
}

/// <summary>Standard CRC-32 checksum.</summary>
public static class Crc32
{
    private static readonly uint[] s_table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++)
        {
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }

        return c;
    }).ToArray();

    /// <summary>Returns the CRC-32 of the data.</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            c = s_table[(c ^ b) & 0xFF] ^ (c >> 8);
        }

        return c ^ 0xFFFFFFFF;
    }
}
