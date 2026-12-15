namespace PokeDsStudio.Core.Items;

/// <summary>A shop entry: item and, for the Gen 4 common shop, required badges.</summary>
public sealed class ShopEntry
{
    /// <summary>Item number of the entry.</summary>
    public int Item { get; set; }

    /// <summary>Required badges (Gen 4 common shop only; null otherwise).</summary>
    public int? Badges { get; set; }
}

/// <summary>A shop, whatever the game.</summary>
public sealed class Shop
{
    /// <summary>Display name of the shop.</summary>
    public required string Name { get; init; }

    /// <summary>Items sold by the shop.</summary>
    public List<ShopEntry> Entries { get; } = [];

    /// <summary>Minimum / maximum number of entries allowed (the list cannot be moved).</summary>
    public int MinCount { get; init; } = 1;

    /// <summary>Maximum number of entries the shop can hold.</summary>
    public int MaxCount { get; init; }

    /// <summary>Poké Mart (basic entries: Poké Balls, Potions…).</summary>
    public bool IsMart { get; init; }

    /// <summary>True if entries have a required number of badges.</summary>
    public bool HasBadges { get; init; }

    internal int SourceIndex { get; init; }
}

/// <summary>All the shops of a ROM, with what is needed to rewrite them.</summary>
public sealed class ShopSet
{
    private readonly Gen4Shops? _gen4;
    private readonly Gen5Shops? _gen5;
    private readonly B2W2Shops? _b2w2;

    /// <summary>Shops of the ROM.</summary>
    public List<Shop> Shops { get; } = [];

    private ShopSet(Gen4Shops? gen4, Gen5Shops? gen5, B2W2Shops? b2w2 = null)
    {
        _gen4 = gen4;
        _gen5 = gen5;
        _b2w2 = b2w2;
    }

    /// <summary>
    /// Reason why a game's shops are not editable (null if they are).
    /// All supported games currently have editable shops.
    /// </summary>
    public static string? UnsupportedReason(RomProject p)
    {
        return null;
    }

    /// <summary>Displayed name of a Gen 5 shop (list index: Poké Mart tiers first).</summary>
    private static string Gen5Name(int index, int martTiers, string firstItem)
    {
        return index < martTiers
            ? $"Boutique Pokémon (palier {index + 1})"
            : $"Boutique spécialisée n°{index - martTiers + 1} ({firstItem}…)";
    }

    /// <summary>Reads all the shops of a ROM project, or returns null if unsupported.</summary>
    public static ShopSet? Load(RomProject p)
    {
        IReadOnlyList<string> names = p.ItemNames;
        string ItemName(int i)
        {
            return i >= 0 && i < names.Count ? names[i] : $"#{i}";
        }

        if (p.Game.Generation == 4)
        {
            Gen4Shops? g4 = p.LoadGen4Shops();
            if (g4 is null)
            {
                return null;
            }

            var set = new ShopSet(g4, null);
            var common = new Shop
            {
                Name = "Boutique Pokémon (articles communs)",
                IsMart = true,
                HasBadges = true,
                MinCount = Gen4Shops.CommonCount,
                MaxCount = Gen4Shops.CommonCount,
                SourceIndex = -1,
            };
            foreach (CommonShopItem c in g4.Common)
            {
                common.Entries.Add(new ShopEntry { Item = c.Item, Badges = c.Badges });
            }

            set.Shops.Add(common);
            foreach (ShopList list in g4.Specialty)
            {
                var shop = new Shop
                {
                    Name = $"Boutique spécialisée n°{list.Index + 1} ({ItemName(list.Items.FirstOrDefault())}…)",
                    MinCount = 1,
                    MaxCount = list.Capacity,
                    SourceIndex = list.Index,
                };
                foreach (ushort it in list.Items)
                {
                    shop.Entries.Add(new ShopEntry { Item = it });
                }

                set.Shops.Add(shop);
            }

            return set;
        }

        if (p.Game.Family == Games.GameFamily.Black2White2)
        {
            var b2 = B2W2Shops.Load(p);
            if (b2 is null)
            {
                return null;
            }

            var setB2 = new ShopSet(null, null, b2);
            for (int k = 0; k < b2.Shops.Count; k++)
            {
                Gen5ShopList list = b2.Shops[k];
                var shop = new Shop
                {
                    Name = Gen5Name(list.Index, B2W2Shops.MartTiers, ItemName(list.Items[0])),
                    IsMart = list.Index < B2W2Shops.MartTiers,
                    MinCount = 1,
                    MaxCount = b2.MaxItems,
                    SourceIndex = k,
                };
                foreach (ushort it in list.Items)
                {
                    shop.Entries.Add(new ShopEntry { Item = it });
                }

                setB2.Shops.Add(shop);
            }

            return setB2;
        }

        var g5 = Gen5Shops.Load(p);
        if (g5 is null)
        {
            return null;
        }

        var set5 = new ShopSet(null, g5);
        foreach (Gen5ShopList list in g5.Shops)
        {
            bool isMart = list.Index < Gen5Shops.MartTiers;
            var shop = new Shop
            {
                Name = Gen5Name(list.Index, Gen5Shops.MartTiers, ItemName(list.Items[0])),
                IsMart = isMart,
                MinCount = list.Items.Count,
                MaxCount = list.Items.Count,
                SourceIndex = list.Index,
            };
            foreach (ushort it in list.Items)
            {
                shop.Entries.Add(new ShopEntry { Item = it });
            }

            set5.Shops.Add(shop);
        }

        return set5;
    }

    /// <summary>Rewrites the shops (only the modified data actually changes).</summary>
    public void Save(RomProject p)
    {
        if (_gen4 is not null)
        {
            bool hasChanged = false;
            Shop common = Shops.First(s => s.SourceIndex == -1);
            for (int k = 0; k < _gen4.Common.Count && k < common.Entries.Count; k++)
            {
                ushort item = (ushort)common.Entries[k].Item;
                ushort badges = (ushort)Math.Clamp(common.Entries[k].Badges ?? 0, 0, 8);
                hasChanged |= _gen4.Common[k].Item != item || _gen4.Common[k].Badges != badges;
                _gen4.Common[k].Item = item;
                _gen4.Common[k].Badges = badges;
            }

            foreach (Shop shop in Shops.Where(s => s.SourceIndex >= 0))
            {
                ShopList list = _gen4.Specialty[shop.SourceIndex];
                var items = shop.Entries.Take(list.Capacity).Select(e => (ushort)e.Item).ToList();
                if (items.Count == 0)
                {
                    throw new InvalidOperationException($"« {shop.Name} » doit contenir au moins un objet.");
                }

                hasChanged |= !items.SequenceEqual(list.Items);
                list.Items.Clear();
                list.Items.AddRange(items);
            }

            if (hasChanged)
            {
                p.SaveGen4Shops(_gen4);
            }
        }
        else if (_gen5 is not null)
        {
            bool hasChanged = false;
            foreach (Shop shop in Shops)
            {
                Gen5ShopList list = _gen5.Shops[shop.SourceIndex];
                if (shop.Entries.Count != list.Items.Count)
                {
                    throw new InvalidOperationException($"« {shop.Name} » doit contenir exactement {list.Items.Count} objets.");
                }

                for (int i = 0; i < list.Items.Count; i++)
                {
                    if (list.Items[i] != shop.Entries[i].Item)
                    {
                        list.Items[i] = (ushort)shop.Entries[i].Item;
                        hasChanged = true;
                    }
                }
            }

            if (hasChanged)
            {
                _gen5.Save(p);
            }
        }
        else if (_b2w2 is not null)
        {
            bool hasChanged = false;
            foreach (Shop shop in Shops)
            {
                Gen5ShopList list = _b2w2.Shops[shop.SourceIndex];
                var items = shop.Entries.Select(e => (ushort)e.Item).ToList();
                if (items.Count < 1 || items.Count > _b2w2.MaxItems)
                {
                    throw new InvalidOperationException($"« {shop.Name} » doit contenir entre 1 et {_b2w2.MaxItems} objets.");
                }

                if (!items.SequenceEqual(list.Items))
                {
                    list.Items.Clear();
                    list.Items.AddRange(items);
                    hasChanged = true;
                }
            }

            if (hasChanged)
            {
                _b2w2.Save(p);
            }
        }
    }
}

/// <summary>Extension methods to load and save shops of a ROM project.</summary>
public static class ShopExtensions
{
    /// <summary>Reads all the shops of the ROM project, or returns null if unsupported.</summary>
    public static ShopSet? LoadShops(this RomProject p)
    {
        return ShopSet.Load(p);
    }

    /// <summary>Writes the shops back into the ROM project.</summary>
    public static void SaveShops(this RomProject p, ShopSet shops)
    {
        shops.Save(p);
    }
}
