using System.Buffers.Binary;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// Gen 5 item icon table (ARM9): 4 bytes per item = u16 image index, u16 palette index
/// in a/0/2/5 (same layout as Gen 4's item_icon: [0] animation, [1] cells,
/// then image/palette). BW: 0x9AB6C, B2: 0x8CD50 (English versions).
/// Found by its content: items 1 to 9 → (2,3), (4,5) … (18,19), item 10 → (20,19).
/// </summary>
public static class Gen5ItemIconMap
{
    /// <summary>Size in bytes of one entry of the item icon table, 4.</summary>
    public const int EntrySize = 4;

    /// <summary>Position of the entry of item 0, or -1.</summary>
    public static int Find(ReadOnlySpan<byte> arm9)
    {
        for (int off = 0; off + 12 * EntrySize <= arm9.Length; off += 2)
        {
            if (IsMapAt(arm9, off))
            {
                return off;
            }
        }

        return -1;
    }

    private static bool IsMapAt(ReadOnlySpan<byte> d, int off)
    {
        static int U(ReadOnlySpan<byte> s, int o)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(s[o..]);
        }

        for (int k = 1; k <= 9; k++)
        {
            if (U(d, off + k * EntrySize) != k * 2 || U(d, off + k * EntrySize + 2) != k * 2 + 1)
            {
                return false;
            }
        }

        return U(d, off + 10 * EntrySize) == 20 && U(d, off + 10 * EntrySize + 2) == 19;
    }

    /// <summary>Mapping item → data (identity in Gen 5), icon and palette.</summary>
    public static List<ItemIndexEntry> Read(ReadOnlySpan<byte> arm9, int offset, int count, int dataCount)
    {
        var list = new List<ItemIndexEntry>(count);
        for (int k = 0; k < count; k++)
        {
            int icon = -1;
            int pal = -1;
            if (offset >= 0 && offset + (k + 1) * EntrySize <= arm9.Length)
            {
                icon = BinaryPrimitives.ReadUInt16LittleEndian(arm9[(offset + k * EntrySize)..]);
                pal = BinaryPrimitives.ReadUInt16LittleEndian(arm9[(offset + k * EntrySize + 2)..]);
            }

            list.Add(new ItemIndexEntry(k, k < dataCount ? k : 0, icon, pal, -1));
        }

        return list;
    }
}
