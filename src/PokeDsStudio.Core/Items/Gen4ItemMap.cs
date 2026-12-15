using System.Buffers.Binary;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// Gen 4 item mapping table (ARM9, right after the TM/HM table):
/// 8 bytes per item = u16 data index (item_data), u16 icon index, u16 palette
/// index (in item_icon), u16 item number in 3rd generation.
/// Required because Gen 4 data is not indexed by item number
/// (the unused items 113-134 have no entry of their own).
/// In Gen 5 the mapping is direct (item number = data index).
/// </summary>
public static class Gen4ItemMap
{
    /// <summary>Size in bytes of one entry of the item mapping table, 8.</summary>
    public const int EntrySize = 8;

    /// <summary>
    /// Looks for the table: item 1 (Master Ball) = data 1, Gen 3 no. = 1, and for the first 100
    /// items the data index equals the item number. Tries right after the TM/HM table first.
    /// Returns -1 if not found.
    /// </summary>
    public static int Find(ReadOnlySpan<byte> arm9, int machineTableOffset = -1)
    {
        if (machineTableOffset >= 0)
        {
            int guess = machineTableOffset + MachineTable.CountGen4 * 2;
            if (IsMapAt(arm9, guess))
            {
                return guess;
            }
        }

        for (int off = 0; off + 100 * EntrySize <= arm9.Length; off += 4)
        {
            if (IsMapAt(arm9, off))
            {
                return off;
            }
        }

        return -1;
    }

    private static bool IsMapAt(ReadOnlySpan<byte> arm9, int off)
    {
        if (off < 0 || off + 100 * EntrySize > arm9.Length)
        {
            return false;
        }

        static ushort U(ReadOnlySpan<byte> d, int o)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(d[o..]);
        }

        if (U(arm9, off + EntrySize + 6) != 1)
        {
            return false;
        }

        for (int k = 0; k < 100; k++)
        {
            if (U(arm9, off + k * EntrySize) != k)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads the item mapping entries from the decompressed ARM9 at the given offset, stopping at the end of the data.
    /// </summary>
    public static List<ItemIndexEntry> Read(ReadOnlySpan<byte> arm9, int offset, int count)
    {
        var list = new List<ItemIndexEntry>(count);
        for (int k = 0; k < count && offset + (k + 1) * EntrySize <= arm9.Length; k++)
        {
            ReadOnlySpan<byte> e = arm9.Slice(offset + k * EntrySize, EntrySize);
            list.Add(new ItemIndexEntry(k,
                BinaryPrimitives.ReadUInt16LittleEndian(e),
                BinaryPrimitives.ReadUInt16LittleEndian(e[2..]),
                BinaryPrimitives.ReadUInt16LittleEndian(e[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(e[6..])));
        }

        return list;
    }
}
