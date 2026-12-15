using System.Buffers.Binary;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// Black 2 / White 2 shops. Unlike BW (lists in the script overlay), the lists are in two NitroFS archives,
/// read by the shop script command (overlay 36, "scrcmd_shop.c"):
/// <list type="bullet">
/// <item><c>a/2/8/2</c>: one file per shop, a sequence of items (u16) with no terminator;
/// unused files are empty.</item>
/// <item><c>a/2/8/3</c>, file 0: item count of each shop (u8 per file of <c>a/2/8/2</c>);
/// the game uses this counter, not the file size.</item>
/// </list>
/// Files 0 to 5: the six tiers of the Poké Mart (the game picks the tier according to the number of
/// badges); following files: specialized shops (script shop number + 6).
/// The item count can change (the counter is rewritten with the list); it is capped by the largest
/// original list, which the shop screen is bound to accept.
/// </summary>
public sealed class B2W2Shops
{
    /// <summary>NitroFS path of the archive with the shop item lists.</summary>
    public const string ItemsPath = "a/2/8/2";

    /// <summary>NitroFS path of the archive with the shop list sizes.</summary>
    public const string SizesPath = "a/2/8/3";

    /// <summary>Number of Poké Mart tiers, 6.</summary>
    public const int MartTiers = 6;

    private readonly Narc _items;
    private readonly Narc _sizes;

    /// <summary>Non-empty shops; <see cref="Gen5ShopList.Index"/> is the file index in <c>a/2/8/2</c>.</summary>
    public List<Gen5ShopList> Shops { get; } = [];

    /// <summary>Maximum number of items in a shop (largest list of the original game).</summary>
    public int MaxItems { get; }

    private B2W2Shops(Narc items, Narc sizes, int maxItems)
    {
        _items = items;
        _sizes = sizes;
        MaxItems = maxItems;
    }

    /// <summary>
    /// Reads the shops of a Black 2 or White 2 ROM, or returns null for other games or missing files.
    /// </summary>
    public static B2W2Shops? Load(RomProject p)
    {
        if (p.Game.Family != Games.GameFamily.Black2White2
            || !p.Rom.FileExists(ItemsPath) || !p.Rom.FileExists(SizesPath))
        {
            return null;
        }

        Narc items;
        Narc sizes;
        try
        {
            items = Narc.Parse(p.Rom.GetFile(ItemsPath));
            sizes = Narc.Parse(p.Rom.GetFile(SizesPath));
        }
        catch (Exception)
        {
            return null;
        }

        if (sizes.Count < 1 || sizes[0].Length < items.Count || items.Count <= MartTiers)
        {
            return null;
        }

        byte[] counts = sizes[0];
        int itemCount = p.ItemNames.Count;
        var lists = new List<Gen5ShopList>();
        for (int f = 0; f < items.Count; f++)
        {
            byte[] data = items[f];
            // The counter and the file size agree: this is indeed the size table.
            if (data.Length != counts[f] * 2)
            {
                return null;
            }

            if (counts[f] == 0)
            {
                continue;
            }

            var list = new Gen5ShopList { Index = f, Offset = 0 };
            for (int i = 0; i < counts[f]; i++)
            {
                ushort item = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * 2));
                if (item == 0 || item >= itemCount)
                {
                    return null;
                }

                list.Items.Add(item);
            }

            lists.Add(list);
        }
        // The six Poké Mart tiers exist, and the first one sells Poké Balls.
        if (lists.Count <= MartTiers || Enumerable.Range(0, MartTiers).Any(k => lists[k].Index != k)
            || !lists[0].Items.Contains(ItemCatalog.PokeBall))
        {
            return null;
        }

        var shops = new B2W2Shops(items, sizes, lists.Max(l => l.Items.Count));
        shops.Shops.AddRange(lists);
        return shops;
    }

    /// <summary>Rewrites the lists and their counters (size archive only if a size changes).</summary>
    public void Save(RomProject p)
    {
        byte[] counts = (byte[])_sizes[0].Clone();
        foreach (Gen5ShopList shop in Shops)
        {
            if (shop.Items.Count < 1 || shop.Items.Count > MaxItems)
            {
                throw new InvalidOperationException($"La boutique {shop.Index} doit contenir entre 1 et {MaxItems} objets.");
            }

            byte[] data = new byte[shop.Items.Count * 2];
            for (int i = 0; i < shop.Items.Count; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 2), shop.Items[i]);
            }

            _items[shop.Index] = data;
            counts[shop.Index] = (byte)shop.Items.Count;
        }

        p.Rom.SetFile(ItemsPath, _items.ToBytes());
        if (!counts.AsSpan().SequenceEqual(_sizes[0]))
        {
            _sizes[0] = counts;
            p.Rom.SetFile(SizesPath, _sizes.ToBytes());
        }
    }
}
