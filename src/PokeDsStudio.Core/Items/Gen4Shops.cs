using System.Buffers.Binary;

namespace PokeDsStudio.Core.Items;

/// <summary>Entry of the common shop: item and required number of badges.</summary>
public sealed class CommonShopItem
{
    /// <summary>Item number sold in the common shop.</summary>
    public ushort Item { get; set; }

    /// <summary>Number of badges required to buy the item.</summary>
    public ushort Badges { get; set; }
}

/// <summary>List of a specialized shop (terminated by 0xFFFF in the ARM9).</summary>
public sealed class ShopList
{
    /// <summary>Index of the specialized shop.</summary>
    public int Index { get; init; }

    /// <summary>Offset of the shop's item list in the decompressed ARM9.</summary>
    public int Arm9Offset { get; init; }

    /// <summary>Maximum number of items: the list is modified in place, without being moved.</summary>
    public int Capacity { get; init; }

    /// <summary>Item numbers sold by the shop.</summary>
    public List<ushort> Items { get; } = [];
}

/// <summary>
/// Gen 4 shops (decompressed ARM9):
/// – common table (u16 item, u16 required badges) of 19 entries, found by its original items
///   or its original badges (at least 10 of the 19 must still be in place in one of the two columns);
/// – pointer table (u32 RAM addresses) to the lists of the specialized shops,
///   each terminated by 0xFFFF; all these lists are stored right before the common table.
/// Lists are modified in place: a list can be shortened, not lengthened.
/// </summary>
public sealed class Gen4Shops
{
    /// <summary>Number of entries of the common shop table, 19.</summary>
    public const int CommonCount = 19;

    /// <summary>Original items of the common table (Poké Ball … Max Repel), identical in DP/Pt/HGSS.</summary>
    public static readonly ushort[] OriginalCommonItems =
        [4, 3, 2, 17, 26, 25, 24, 23, 28, 18, 22, 21, 19, 20, 27, 78, 79, 76, 77];

    /// <summary>Badges required by each original entry, identical in DP/Pt/HGSS.</summary>
    private static readonly byte[] s_originalBadges = [1, 3, 4, 1, 2, 4, 5, 6, 3, 1, 1, 2, 2, 2, 4, 2, 2, 3, 4];

    /// <summary>Original items, or original badges, that must still be in place to recognize the table.</summary>
    private const int MinHits = 10;
    private const int ListWindow = 0x800;
    private const int AirMail = 146;
    private const int HealBall = 14;

    /// <summary>Offset of the common shop table in the decompressed ARM9.</summary>
    public int CommonOffset { get; }

    /// <summary>Offset of the table of pointers to the specialized shop lists in the ARM9.</summary>
    public int PointerTableOffset { get; }

    /// <summary>Entries of the common shop.</summary>
    public List<CommonShopItem> Common { get; } = [];

    /// <summary>Lists of the specialized shops.</summary>
    public List<ShopList> Specialty { get; } = [];

    private Gen4Shops(int commonOffset, int pointerOffset)
    {
        CommonOffset = commonOffset;
        PointerTableOffset = pointerOffset;
    }

    /// <summary>
    /// Searches the decompressed ARM9 for the Gen 4 shop tables and returns them, or null if not found.
    /// </summary>
    public static Gen4Shops? Read(byte[] arm9, uint ramAddress, int itemCount)
    {
        ushort U(int o)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(o));
        }

        // Items or badges may all have been changed (randomizer): one of the two columns is enough.
        int common = -1;
        int bestHits = MinHits - 1;
        for (int off = 0; off + CommonCount * 4 <= arm9.Length; off += 2)
        {
            int itemHits = 0;
            int badgeHits = 0;
            bool isValid = true;
            for (int k = 0; k < CommonCount && isValid; k++)
            {
                int item = U(off + k * 4);
                int badges = U(off + k * 4 + 2);
                isValid = item > 0 && item < itemCount && badges <= 8;
                itemHits += item == OriginalCommonItems[k] ? 1 : 0;
                badgeHits += badges == s_originalBadges[k] ? 1 : 0;
            }

            if (isValid && Math.Max(itemHits, badgeHits) > bestHits)
            {
                bestHits = Math.Max(itemHits, badgeHits);
                common = off;
            }
        }

        if (common < 0)
        {
            return null;
        }

        // Valid list: within the window preceding the common table, 1 to 40 known items, final 0xFFFF.
        int ListLength(uint ptr)
        {
            long o = (long)ptr - ramAddress;
            if (o < common - ListWindow || o >= common || (o & 1) != 0)
            {
                return -1;
            }

            for (int n = 0; n <= 40; n++)
            {
                int v = U((int)o + n * 2);
                if (v == 0xFFFF)
                {
                    return n == 0 ? -1 : n;
                }

                if (v == 0 || v >= itemCount)
                {
                    return -1;
                }
            }

            return -1;
        }

        // Pointer table: the longest run (≥ 10) of pointers to such lists.
        int bestOff = -1;
        int bestLen = 0;
        for (int off = 0; off + 4 <= arm9.Length; off += 4)
        {
            int len = 0;
            while (off + (len + 1) * 4 <= arm9.Length &&
                ListLength(BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(off + len * 4))) > 0)
            {
                len++;
            }

            if (len > bestLen)
            {
                bestLen = len;
                bestOff = off;
            }

            if (len > 0)
            {
                off += (len - 1) * 4;
            }
        }

        // In DP, the run starts with 9 pointers to other lists (decorations, seals of the
        // Sunyshore market): the real table starts at the first shop (Air Mail + Heal Ball).
        // Main landmark: the capacities 2, 3, 3 of the first three shops (independent of the
        // content); fallback: the original content of the first list.
        int ListAt(int k)
        {
            return ListLength(BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(bestOff + k * 4)));
        }

        int start = -1;
        for (int k = 0; k + 2 < bestLen && start < 0; k++)
        {
            if (ListAt(k) == 2 && ListAt(k + 1) == 3 && ListAt(k + 2) == 3)
            {
                start = k;
            }
        }

        for (int k = 0; k < bestLen && start < 0; k++)
        {
            int o = (int)(BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(bestOff + k * 4)) - ramAddress);
            if (ListAt(k) == 2 && (U(o) == AirMail || U(o + 2) == HealBall))
            {
                start = k;
            }
        }

        if (start > 0)
        {
            bestOff += start * 4;
            bestLen -= start;
        }

        var shops = new Gen4Shops(common, bestLen >= 10 ? bestOff : -1);
        for (int k = 0; k < CommonCount; k++)
        {
            shops.Common.Add(new CommonShopItem { Item = U(common + k * 4), Badges = U(common + k * 4 + 2) });
        }

        if (bestLen >= 10)
        {
            for (int k = 0; k < bestLen; k++)
            {
                uint ptr = BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(bestOff + k * 4));
                int n = ListLength(ptr);
                int o = (int)(ptr - ramAddress);
                var list = new ShopList { Index = k, Arm9Offset = o, Capacity = n };
                for (int i = 0; i < n; i++)
                {
                    list.Items.Add(U(o + i * 2));
                }

                shops.Specialty.Add(list);
            }
        }

        return shops;
    }

    /// <summary>Writes the shops into a decompressed ARM9 (lists truncated to their capacity).</summary>
    public void WriteTo(Span<byte> arm9)
    {
        for (int k = 0; k < Common.Count && k < CommonCount; k++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(arm9[(CommonOffset + k * 4)..], Common[k].Item);
            BinaryPrimitives.WriteUInt16LittleEndian(arm9[(CommonOffset + k * 4 + 2)..], Common[k].Badges);
        }

        foreach (ShopList list in Specialty)
        {
            int n = Math.Min(list.Items.Count, list.Capacity);
            for (int i = 0; i < n; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(arm9[(list.Arm9Offset + i * 2)..], list.Items[i]);
            }
            // The freed slots also receive 0xFFFF: the list remains properly terminated.
            for (int i = n; i <= list.Capacity; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(arm9[(list.Arm9Offset + i * 2)..], 0xFFFF);
            }
        }
    }
}
