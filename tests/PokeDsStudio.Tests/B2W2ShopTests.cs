using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Black 2 / White 2 shops (archives a/2/8/2 and a/2/8/3), on the real ROMs (POKEDS_ROM_DIR).</summary>
public class B2W2ShopTests
{
    private static string? RomPath(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject Reload(RomProject p)
    {
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    public static TheoryData<string> Roms
    {
        get
        {
            return new() { "black2", "white2" };
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void LoadsAllShops(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var raw = B2W2Shops.Load(p);
        Assert.NotNull(raw);
        Assert.Equal(32, raw.Shops.Count);
        Assert.Equal(Enumerable.Range(0, 32), raw.Shops.Select(s => s.Index));
        Assert.Equal(19, raw.MaxItems);

        ShopSet? shops = p.LoadShops();
        Assert.NotNull(shops);
        Assert.Equal(32, shops.Shops.Count);
        // Poké Mart tiers: 2, 11, 14, 17, 18 and 19 items.
        Assert.Equal([2, 11, 14, 17, 18, 19], shops.Shops.Take(6).Select(s => s.Entries.Count));
        Assert.All(shops.Shops.Take(6), s => Assert.True(s.IsMart));
        Assert.All(shops.Shops.Skip(6), s => Assert.False(s.IsMart));
        Assert.Equal([ItemCatalog.PokeBall, ItemCatalog.Potion], shops.Shops[0].Entries.Select(e => e.Item));
        Assert.Equal("Boutique Pokémon (palier 1)", shops.Shops[0].Name);
        Assert.StartsWith("Boutique spécialisée n°1 (", shops.Shops[6].Name);
        // First full tier: Poké Ball, Great Ball, Potion, Super Potion, Antidote, Paralyze Heal,
        // Awakening, Burn Heal, Ice Heal, Escape Rope, Repel.
        Assert.Equal([4, 3, 17, 26, 18, 22, 21, 19, 20, 78, 79], shops.Shops[1].Entries.Select(e => e.Item));
        // All items exist; each tier contains the previous one.
        Assert.All(shops.Shops, s => Assert.All(s.Entries, e => Assert.InRange(e.Item, 1, p.ItemNames.Count - 1)));
        for (int k = 1; k < 6; k++)
        {
            Assert.Superset(shops.Shops[k - 1].Entries.Select(e => e.Item).ToHashSet(), shops.Shops[k].Entries.Select(e => e.Item).ToHashSet());
        }

        Assert.All(shops.Shops, s => Assert.InRange(s.Entries.Count, s.MinCount, s.MaxCount));
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void UnchangedSaveIsByteIdentical(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] before = p.Rom.ContentHash();
        p.SaveShops(p.LoadShops()!);
        Assert.Equal(before, p.Rom.ContentHash());
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void EditedItemsAndSizesPersist(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        ShopSet shops = p.LoadShops()!;
        byte[] itemsNarc = p.Rom.GetFile(B2W2Shops.ItemsPath);
        // Replacing an item, shortening one shop, lengthening another.
        shops.Shops[1].Entries[1].Item = 1;                               // Master Ball
        shops.Shops[7].Entries.RemoveAt(shops.Shops[7].Entries.Count - 1);
        int grown = shops.Shops[8].Entries.Count + 1;
        shops.Shops[8].Entries.Add(new ShopEntry { Item = 50 });          // Rare Candy
        var expected = shops.Shops.Select(s => s.Entries.Select(e => e.Item).ToList()).ToList();
        p.SaveShops(shops);
        Assert.NotEqual(itemsNarc, p.Rom.GetFile(B2W2Shops.ItemsPath));

        RomProject r = Reload(p);
        ShopSet? again = r.LoadShops();
        Assert.NotNull(again);
        Assert.Equal(expected.Count, again.Shops.Count);
        for (int k = 0; k < expected.Count; k++)
        {
            Assert.Equal(expected[k], again.Shops[k].Entries.Select(e => e.Item));
        }

        Assert.Equal(grown, again.Shops[8].Entries.Count);
        // The count read by the game follows the size of the list.
        byte[] counts = Narc.Parse(r.Rom.GetFile(B2W2Shops.SizesPath))[0];
        Assert.Equal(grown, counts[8]);
        Assert.Equal(expected[7].Count, counts[7]);

        // Size out of range: rejected.
        again.Shops[0].Entries.Clear();
        Assert.Throws<InvalidOperationException>(() => r.SaveShops(again));
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void RandomizerShopStepRuns(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var before = p.LoadShops()!.Shops.Select(s => s.Entries.Select(e => e.Item).ToList()).ToList();
        IReadOnlyList<IRandomizerStep> steps = ItemSteps.Create(new ItemRandomizerSettings { ShopItems = ShopItemsMode.Random });
        RandomizerResult result = new Randomizer(steps).Run(p, new RandomizerSettings { Seed = 1234 });
        Assert.Empty(result.Log.Warnings);

        var cat = ItemCatalog.Load(p);
        ShopSet after = Reload(p).LoadShops()!;
        Assert.Equal(before.Count, after.Shops.Count);
        int changed = 0;
        for (int k = 0; k < before.Count; k++)
        {
            Assert.Equal(before[k].Count, after.Shops[k].Entries.Count);
            changed += before[k].Zip(after.Shops[k].Entries).Count(x => x.First != x.Second.Item);
        }

        Assert.True(changed > before.Sum(b => b.Count) / 2);
        Assert.All(after.Shops, s => Assert.All(s.Entries, e => Assert.True(e.Item is ItemCatalog.PokeBall or ItemCatalog.Potion
            || cat.IsOrdinary(e.Item) && e.Item != ItemCatalog.MasterBall && !cat.IsTm(e.Item), cat.Name(e.Item))));
        Assert.Equal([ItemCatalog.PokeBall, ItemCatalog.Potion], after.Shops[0].Entries.Select(e => e.Item));
    }
}
