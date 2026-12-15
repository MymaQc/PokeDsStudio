using System.Buffers.Binary;
using System.Text;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Items;

/// <summary>List of a Gen 5 shop (fixed size, imposed by the game code).</summary>
public sealed class Gen5ShopList
{
    /// <summary>Index of the shop.</summary>
    public int Index { get; init; }

    /// <summary>Offset of the shop's item list in its overlay.</summary>
    public int Offset { get; init; }

    /// <summary>Item numbers sold by the shop.</summary>
    public List<ushort> Items { get; } = [];
}

/// <summary>
/// Black / White shops (overlay of the "scrcmd_shop.c" script, overlay 21 in BW):
/// a table of 43 pointers (u32, RAM addresses) immediately precedes the string "scrcmd_shop.c".
/// Entries 17 to 42 are the 26 item lists (u16) of the shops, laid end to end (in a
/// different order, among other data) with no terminator: their sizes are fixed in the game code
/// (<see cref="Sizes"/>); reading checks that no list overflows into the next block.
/// Entries 17 to 22 are the six tiers of the Poké Mart (according to badges).
/// B2W2: the lists are in NitroFS archives, see <see cref="B2W2Shops"/>.
/// </summary>
public sealed class Gen5Shops
{
    /// <summary>Number of pointers in the shop pointer table, 43.</summary>
    public const int PointerCount = 43;

    /// <summary>Index of the first shop list in the pointer table, 17.</summary>
    public const int FirstShop = 17;

    /// <summary>Number of Poké Mart tiers, 6.</summary>
    public const int MartTiers = 6;

    /// <summary>Number of items of each shop (entries 17 to 42 of the table).</summary>
    public static readonly int[] Sizes = [2, 11, 14, 17, 18, 19, 7, 8, 9, 11, 7, 11, 4, 3, 11, 8, 8, 9, 8, 8, 4, 9, 16, 2, 16, 6];
    private static readonly byte[] s_marker = Encoding.ASCII.GetBytes("scrcmd_shop.c");

    /// <summary>Overlay number holding the shop script code.</summary>
    public int Overlay { get; }

    /// <summary>Lists of the shops.</summary>
    public List<Gen5ShopList> Shops { get; } = [];

    private Gen5Shops(int overlay)
    {
        Overlay = overlay;
    }

    /// <summary>
    /// Searches the overlays of a Black or White ROM for the shop tables, returning null if not found or another game.
    /// </summary>
    public static Gen5Shops? Load(RomProject p)
    {
        if (p.Game.Family != Games.GameFamily.BlackWhite)
        {
            return null;
        }

        foreach (OverlayEntry entry in p.Rom.Arm9Overlays)
        {
            byte[] data;
            try
            {
                data = p.Rom.GetOverlay((int)entry.Id);
            }
            catch (Exception)
            {
                continue;
            }

            int marker = data.AsSpan().IndexOf(s_marker);
            if (marker < PointerCount * 4)
            {
                continue;
            }

            Gen5Shops? shops = Read(data, (int)entry.Id, entry.RamAddress, marker - PointerCount * 4, p.ItemNames.Count);
            if (shops is not null)
            {
                return shops;
            }
        }

        return null;
    }

    private static Gen5Shops? Read(byte[] d, int overlay, uint ram, int table, int itemCount)
    {
        var shops = new Gen5Shops(overlay);
        for (int k = 0; k < Sizes.Length; k++)
        {
            long o = (long)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(table + (FirstShop + k) * 4)) - ram;
            if (o < 0 || o + Sizes[k] * 2 > table || (o & 1) != 0)
            {
                return null;
            }

            var list = new Gen5ShopList { Index = k, Offset = (int)o };
            for (int i = 0; i < Sizes[k]; i++)
            {
                ushort item = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)o + i * 2));
                if (item == 0 || item >= itemCount)
                {
                    return null;
                }

                list.Items.Add(item);
            }

            shops.Shops.Add(list);
        }
        // No list overflows into the next block designated by the table (43 pointers): the
        // hard-coded sizes therefore match the data of this ROM.
        var starts = Enumerable.Range(0, PointerCount)
            .Select(k => (long)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(table + k * 4)) - ram)
            .Distinct().OrderBy(x => x).ToList();
        foreach (Gen5ShopList shop in shops.Shops)
        {
            long next = starts.FirstOrDefault(x => x > shop.Offset, table);
            if (shop.Offset + Sizes[shop.Index] * 2 > next)
            {
                return null;
            }
        }
        // First Poké Mart tier: at least one Poké Ball.
        if (!shops.Shops[0].Items.Contains(ItemCatalog.PokeBall))
        {
            return null;
        }

        return shops;
    }

    /// <summary>Writes the lists (each exactly at its original size) into the overlay.</summary>
    public void Save(RomProject p)
    {
        byte[] data = (byte[])p.Rom.GetOverlay(Overlay).Clone();
        foreach (Gen5ShopList shop in Shops)
        {
            if (shop.Items.Count != Sizes[shop.Index])
            {
                throw new InvalidOperationException($"La boutique {shop.Index} doit contenir exactement {Sizes[shop.Index]} objets.");
            }

            for (int i = 0; i < shop.Items.Count; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(shop.Offset + i * 2), shop.Items[i]);
            }
        }

        p.Rom.SetOverlay(Overlay, data);
    }
}
