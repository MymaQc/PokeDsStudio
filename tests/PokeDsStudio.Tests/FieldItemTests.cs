using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>
/// Field items and shops, on real ROMs (POKEDS_ROM_DIR; tests skipped without ROMs).
/// </summary>
public class FieldItemTests
{
    private static string? RomPath(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return null;
        }

        string path = Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    public static TheoryData<string> Roms
    {
        get
        {
            return new()
            {
                "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2",
            };
        }
    }

    public static TheoryData<string, int, int, int, int, int, string> Known
    {
        get
        {
            return new()
            {
                // ROM, number of visible items, number of hidden items, index of a visible item, that item, hidden item #0,
                // location of the visible item
                { "diamond", 255, 229, 1, 17, 41, "Route 202" },      // Potion (Route 202), Max Elixir
                { "pearl", 255, 229, 1, 17, 41, "Route 202" },
                { "platinum", 327, 257, 0, 17, 41, "Route 202" },     // Potion (Route 202), Max Elixir
                { "heartgold", 255, 231, 0, 17, 17, "Route 29" },     // Potion (Route 29), Potion (New Bark Town)
                { "soulsilver", 255, 231, 0, 17, 17, "Route 29" },
                { "black", 306, 177, 267, 4, 580, "Route 2" },        // Poké Ball (Route 2), Balm Mushroom
                { "white", 306, 177, 267, 4, 580, "Route 2" },
                { "black2", 400, 213, 0, 380, 51, "Aspertia City" },  // TM53 (Aspertia City), PP Up
                { "white2", 400, 213, 0, 380, 51, "Aspertia City" },
            };
        }
    }

    [Theory]
    [MemberData(nameof(Known))]
    public void ReadsKnownFieldItems(string rom, int visible, int hidden, int index, int item, int hidden0, string place)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<FieldItem> items = project.LoadFieldItems();
        Assert.Equal(visible, items.Count(i => !i.IsHidden));
        Assert.Equal(hidden, items.Count(i => i.IsHidden));
        FieldItem v = items.Single(i => !i.IsHidden && i.Index == index);
        Assert.Equal(item, v.Item);
        Assert.Equal(1, v.Quantity);
        Assert.Contains(place, v.Locations);
        Assert.Equal(hidden0, items.Single(i => i.IsHidden && i.Index == 0).Item);
        // Locations found for almost all items.
        Assert.True(items.Count(i => i.Locations.Count > 0) >= items.Count * 9 / 10);
        // All the items read are existing items.
        Assert.All(items, i => Assert.InRange(i.Item, 1, project.ItemNames.Count - 1));
    }

    /// <summary>The game finds a hidden item by its flag, not by its rank in the table.</summary>
    [Theory]
    [InlineData("diamond", "Suite Key", "Route 213")]
    [InlineData("platinum", "Suite Key", "Route 213")]
    [InlineData("heartgold", "Star Piece", "Cinnabar Island")]
    public void HiddenItems_AreInTheRightPlace(string rom, string item, string place)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Assert.Contains(project.LoadFieldItems(), i => i.IsHidden && project.ItemNames[i.Item] == item && i.Locations.Contains(place));
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void WriteThenRestoreIsByteExact(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var scriptsBefore = project.GetNarc(GameFile.Scripts).Files.Select(f => f.ToArray()).ToList();
        byte[] arm9Before = project.GetArm9View().ToArray();
        List<FieldItem> items = project.LoadFieldItems(shouldIncludeLocations: false);
        Assert.NotEmpty(items);
        Assert.Equal(0, project.SaveFieldItems(items)); // nothing modified: nothing written

        var originals = items.Select(i => (i.Item, i.Quantity)).ToList();
        foreach (FieldItem it in items)
        {
            it.Item = it.Item == ItemCatalog.Potion ? ItemCatalog.PokeBall : ItemCatalog.Potion;
            it.Quantity = 3;
        }

        Assert.Equal(items.Count, project.SaveFieldItems(items));
        List<FieldItem> reread = project.LoadFieldItems(shouldIncludeLocations: false);
        Assert.Equal(items.Count, reread.Count);
        Assert.All(reread, i => Assert.Equal(3, i.Quantity));

        for (int k = 0; k < items.Count; k++)
        {
            (items[k].Item, items[k].Quantity) = originals[k];
        }

        project.SaveFieldItems(items);

        List<byte[]> scriptsAfter = project.GetNarc(GameFile.Scripts).Files;
        Assert.Equal(scriptsBefore.Count, scriptsAfter.Count);
        for (int f = 0; f < scriptsBefore.Count; f++)
        {
            Assert.True(scriptsBefore[f].AsSpan().SequenceEqual(scriptsAfter[f]), $"script file {f} differs");
        }
        // ARM9: only the "compression end" field (4 bytes) may change, since the ARM9 is decompressed.
        byte[] arm9After = project.GetArm9View();
        Assert.Equal(arm9Before.Length, arm9After.Length);
        Assert.InRange(Enumerable.Range(0, arm9Before.Length).Count(i => arm9Before[i] != arm9After[i]), 0, 4);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ModifiedItemsAndShopsSurviveSaveAndReload(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<FieldItem> items = project.LoadFieldItems(shouldIncludeLocations: false);
        FieldItem v0 = items.First(i => !i.IsHidden);
        FieldItem h0 = items.First(i => i.IsHidden);
        v0.Item = 50; // Rare Candy
        v0.Quantity = 5;
        h0.Item = 1;  // Master Ball
        h0.Quantity = 2;
        Assert.Equal(2, project.SaveFieldItems(items));

        ShopSet? shops = project.LoadShops();
        int shopItem = 0;
        if (shops is not null)
        {
            ShopEntry last = shops.Shops[^1].Entries[^1];
            shopItem = last.Item = last.Item == 26 ? 25 : 26; // Super Potion / Hyper Potion
            project.SaveShops(shops);
        }

        string output = Path.Combine(Path.GetTempPath(), $"pokeds_fielditems_{rom}.nds");
        try
        {
            project.Save(output);
            var reloaded = RomProject.Open(output);
            List<FieldItem> again = reloaded.LoadFieldItems(shouldIncludeLocations: false);
            Assert.Equal(items.Count, again.Count);
            FieldItem rv = again.First(i => !i.IsHidden);
            FieldItem rh = again.First(i => i.IsHidden);
            Assert.Equal((50, 5), (rv.Item, rv.Quantity));
            Assert.Equal((1, 2), (rh.Item, rh.Quantity));
            for (int k = 0; k < items.Count; k++)
            {
                Assert.Equal(items[k].Item, again[k].Item);
            }

            if (shops is not null)
            {
                Assert.Equal(shopItem, reloaded.LoadShops()!.Shops[^1].Entries[^1].Item);
            }

            Assert.True(NdsRom.Load(output).Header.IsCrcValid);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ReadsShops(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        ShopSet? shops = project.LoadShops();
        switch (project.Game.Family)
        {
            case GameFamily.Black2White2:
            {
                Assert.Null(ShopSet.UnsupportedReason(project));
                Assert.NotNull(shops);
                Assert.Equal(32, shops.Shops.Count);
                Assert.Equal([ItemCatalog.PokeBall, ItemCatalog.Potion], shops.Shops[0].Entries.Select(e => e.Item));
                Assert.Equal(19, shops.Shops[5].Entries.Count);
                break;
            }
            case GameFamily.BlackWhite:
            {
                Assert.NotNull(shops);
                Assert.Equal(26, shops.Shops.Count);
                Assert.Equal([ItemCatalog.PokeBall, ItemCatalog.Potion], shops.Shops[0].Entries.Select(e => e.Item));
                Assert.Equal(19, shops.Shops[5].Entries.Count);
                break;
            }
            default:
            {
                Assert.NotNull(shops);
                Shop common = shops.Shops[0];
                Assert.Equal(Gen4Shops.OriginalCommonItems.Select(i => (int)i), common.Entries.Select(e => e.Item));
                Assert.All(common.Entries, e => Assert.InRange(e.Badges ?? -1, 0, 8));
                Assert.Equal([146, 14], shops.Shops[1].Entries.Select(e => e.Item)); // Air Mail, Heal Ball
                break;
            }
        }
        // Without modification, saving touches nothing.
        byte[] arm9 = project.Rom.Arm9;
        shops!.Save(project);
        Assert.Same(arm9, project.Rom.Arm9);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void RandomizationKeepsProgressionItems(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var cat = ItemCatalog.Load(project);
        List<FieldItem> before = project.LoadFieldItems(shouldIncludeLocations: false);
        List<Trainer> trainersBefore = project.LoadTrainers();
        var personalBefore = project.LoadPersonal().Select(p => p.HeldItems.ToArray()).ToList();

        var settings = new RandomizerSettings { Seed = 4242 };
        IReadOnlyList<IRandomizerStep> steps = ItemSteps.Create(new ItemRandomizerSettings
        {
            FieldItems = FieldItemsMode.Random,
            ShouldKeepFieldItemTms = true,
            ShopItems = ShopItemsMode.Random,
            ShouldRandomizeWildHeldItems = true,
            ShouldRandomizeTrainerHeldItems = true,
        });
        new Randomizer(steps).Run(project, settings);

        List<FieldItem> after = project.LoadFieldItems(shouldIncludeLocations: false);
        Assert.Equal(before.Count, after.Count);
        int changed = 0;
        for (int k = 0; k < before.Count; k++)
        {
            int b = before[k].Item;
            int a = after[k].Item;
            if (cat.IsKeyItem(b) || cat.IsHm(b) || !cat.IsOrdinary(b))
            {
                Assert.Equal(b, a); // rare items, HMs, special items: untouched
            }
            else if (cat.IsTm(b))
            {
                Assert.True(cat.IsTm(a), $"la CT n°{k} est devenue {cat.Name(a)}");
            }
            else
            {
                Assert.True(cat.IsOrdinary(a) && !cat.IsTm(a) && !cat.IsKeyItem(a) && !cat.IsHm(a), cat.Name(a));
            }

            if (a != b)
            {
                changed++;
            }
        }

        Assert.True(changed > before.Count / 2);

        ShopSet? shops = project.LoadShops();
        if (shops is not null)
        {
            foreach (Shop shop in shops.Shops)
            {
                Assert.All(shop.Entries, e => Assert.True(e.Item is ItemCatalog.PokeBall or ItemCatalog.Potion
                    || cat.IsOrdinary(e.Item) && e.Item != ItemCatalog.MasterBall && !cat.IsTm(e.Item), cat.Name(e.Item)));
            }

            Assert.Contains(shops.Shops.Where(s => s.IsMart), s => s.Entries.Any(e => e.Item == ItemCatalog.PokeBall));
            Assert.Contains(shops.Shops.Where(s => s.IsMart), s => s.Entries.Any(e => e.Item == ItemCatalog.Potion));
        }

        // Held items: empty slots stay empty, the trainer format does not change.
        List<PokemonPersonal> personalAfter = project.LoadPersonal();
        for (int i = 0; i < personalBefore.Count; i++)
        {
            for (int k = 0; k < 3; k++)
            {
                Assert.Equal(personalBefore[i][k] == 0, personalAfter[i].HeldItems[k] == 0);
            }
        }

        List<Trainer> trainersAfter = project.LoadTrainers();
        for (int t = 0; t < trainersBefore.Count; t++)
        {
            Assert.Equal(trainersBefore[t].HasItems, trainersAfter[t].HasItems);
            for (int m = 0; m < trainersBefore[t].Team.Count; m++)
            {
                int b = trainersBefore[t].Team[m].HeldItem;
                int a = trainersAfter[t].Team[m].HeldItem;
                Assert.Equal(b == 0, a == 0);
                if (a != 0)
                {
                    Assert.True(b == a || cat.HasHoldEffect(a));
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ShuffleKeepsTheSameItems(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var before = project.LoadFieldItems(shouldIncludeLocations: false).Select(i => (i.Item, i.Quantity)).OrderBy(x => x).ToList();
        IReadOnlyList<IRandomizerStep> steps = ItemSteps.Create(new ItemRandomizerSettings { FieldItems = FieldItemsMode.Shuffle, ShouldKeepFieldItemTms = false });
        new Randomizer(steps).Run(project, new RandomizerSettings { Seed = 7 });
        var after = project.LoadFieldItems(shouldIncludeLocations: false).Select(i => (i.Item, i.Quantity)).OrderBy(x => x).ToList();
        Assert.Equal(before, after);
    }
}
