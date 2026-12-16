using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Places;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

/// <summary>Special places: reading, writing, randomizer.</summary>
public class SpecialPlacesTests
{
    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    private static PlaceTable Table(SpecialPlaces s, string name)
    {
        return s.Tables.Single(t => t.Name == name);
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    public void HeartGold_ReadsKnownValues(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        SpecialPlaces s = SpecialPlaces.Load(p)!;
        Assert.Equal([("Coup d'Boule", 60), ("Parc Safari", 60), ("Concours de capture", 4), ("Pokéwalker", 27), ("Boutique du Pokéathlon", 8), ("Casino", 2), ("Fossiles", 1), ("Noigrumes", 23), ("Balls de Fargas", 1), ("Baies", 1)],
            s.Tables.Select(t => (t.Name, t.Groups.Count)));
        // The original values are all within the proposed limits.
        Assert.All(s.Tables.SelectMany(t => t.Rows).SelectMany(r => r.Fields), f => Assert.InRange(f.Value, f.Min, f.Max));
        var contest = Table(s, "Concours de capture").Groups[0].Rows.ToList();
        Assert.Equal(("20 %", 10), (contest[0].Label, contest[0].Species!.Value)); // Caterpie
        Assert.Equal(100, contest.Sum(r => int.Parse(r.Label.Split(' ')[0])));
        Assert.Equal(115, Table(s, "Pokéwalker").Groups[0].Sections[1].Rows[0].Species!.Value); // Kangaskhan
        PlaceGroup coins = Table(s, "Casino").Groups[0]; // Goldenrod City: Abra, Ekans, Dratini, Sandshrew
        Assert.Equal([(63, 200), (23, 700), (147, 2100), (27, 700)], coins.Sections[2].Rows.Select(r => (r.Species!.Value, r.Fields[1].Value)));
        Assert.Equal(0x3FFF, coins.Rows.First().Fields[1].Max); // above, the game would read a variable
        Assert.Equal((417, 2000), (coins.Rows.First().Fields[0].Value, coins.Rows.First().Fields[1].Value)); // TM90
        Assert.Equal([(122, 3333), (133, 6666), (137, 9999)], Table(s, "Casino").Groups[1].Sections[2].Rows.Select(r => (r.Species!.Value, r.Fields[1].Value)));
        Assert.Equal([142, 138, 140, 345, 347, 410, 408], Table(s, "Fossiles").Rows.Select(r => r.Species!.Value));
        // Trees in game order: Route 1 black, Route 37 red, blue, black.
        PlaceTable trees = Table(s, "Noigrumes");
        Assert.Equal(7, trees.Groups[0].Rows.Single().Fields[0].Value);
        Assert.Equal([1, 3, 7], trees.Groups.Single(g => g.Name.Contains("37")).Rows.Select(r => r.Fields[0].Value));
        Assert.Equal([493, 498, 494, 497, 496, 492, 495], Table(s, "Balls de Fargas").Rows.Select(r => r.Fields[0].Value)); // Level Ball, Moon Ball, Lure Ball…
        Assert.Equal((3, 1, 15), Table(s, "Baies").Rows.First().Fields is [var h, var n, var w] ? (h.Value, n.Value, w.Value) : default); // Cheri Berry
    }

    [Theory]
    [InlineData("diamond", 30)]
    [InlineData("pearl", 22)]
    public void Diamond_ReadsKnownValues(string name, int prismWeight)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        SpecialPlaces s = SpecialPlaces.Load(RomProject.Open(path))!;
        Assert.Equal(["Souterrain", "Casino", "Fossiles", "Arbres à Baies", "Baies"], s.Tables.Select(t => t.Name));
        PlaceTable mining = Table(s, "Souterrain");
        Assert.Equal(prismWeight, mining.Rows.First().Fields[0].Value);
        Assert.Equal(100, mining.Rows.Sum(r => mining.Share(r.Fields[0])!.Value), 6);
        Assert.Equal((19, 1000, 20000), (Table(s, "Casino").Rows.Count(), Table(s, "Casino").Rows.First().Fields[1].Value, Table(s, "Casino").Rows.Last().Fields[1].Value));
        PlaceTable trees = Table(s, "Arbres à Baies");
        Assert.Equal(118, trees.Rows.Count());
        Assert.Equal([(155, 1), (149, 1)], trees.Groups[0].Rows.Select(r => (r.Fields[0].Value, r.Fields[1].Value))); // Floaroma Town: Oran, Cheri
        Assert.DoesNotContain(trees.Groups, g => g.Name == "Autres");
        Assert.Equal(64, Table(s, "Baies").Groups.Count);
        Assert.Equal([3, 1, 15, 10, 0, 0, 0, 0, 25, 20, 2], Table(s, "Baies").Groups[0].Rows.SelectMany(r => r.Fields).Select(f => f.Value));
        foreach (PlaceRow r in mining.Rows)
        {
            r.Set(r.Fields[0], 0);
        }

        Assert.Throws<InvalidOperationException>(() => s.Save(RomProject.Open(path)));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    public void EditReload(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        SpecialPlaces s = SpecialPlaces.Load(p)!;
        // All values change: the tables remain locatable after modification.
        foreach (PlaceRow r in s.Tables.SelectMany(t => t.Rows))
        {
            foreach (PlaceField f in r.Fields)
            {
                r.Set(f, f.Value == f.Max ? f.Value - 1 : f.Value + 1);
            }
        }

        var expected = s.Tables.SelectMany(t => t.Rows).SelectMany(r => r.Fields).Select(f => f.Value).ToList();
        s.Save(p);
        Assert.False(s.IsModified);
        RomProject q = Reload(p);
        SpecialPlaces t2 = SpecialPlaces.Load(q)!;
        Assert.Equal(s.Tables.Select(t => t.Name), t2.Tables.Select(t => t.Name));
        Assert.Equal(expected, t2.Tables.SelectMany(t => t.Rows).SelectMany(r => r.Fields).Select(f => f.Value));
        // The HGSS Game Corner prizes are in the scripts, and the menus mention them: both groups show them too.
        DiffGroup group = Assert.Single(RomDiff.Compare(RomProject.Open(path), q), g => g.Name is not ("Textes" or "Scripts"));
        Assert.Equal("Lieux spéciaux", group.Name);
        Assert.Equal(s.Tables.Sum(t => t.Groups.Count), group.Entries.Count);

        // Back to the original: no difference anymore.
        SpecialPlaces original = SpecialPlaces.Load(RomProject.Open(path))!;
        foreach ((PlaceRow a, PlaceRow b) in original.Tables.SelectMany(t => t.Rows).Zip(t2.Tables.SelectMany(t => t.Rows)))
        {
            for (int pass = 0; pass < 2; pass++)
            {
                foreach ((PlaceField fa, PlaceField fb) in a.Fields.Zip(b.Fields))
                {
                    b.Set(fb, fa.Value);
                }
            }
        }

        t2.Save(q);
        Assert.Empty(RomDiff.Compare(RomProject.Open(path), q));
    }

    [Theory]
    [InlineData(@"ABRA{0203:0067}200 Coins", "Mew", 12345, @"MEW{0203:0054}12,345 Coins")]
    [InlineData(@"DRATINI{0203:005A}2,100 Coins", null, 50, @"DRATINI{0203:0067}50 Coins")]
    [InlineData(@"REST\n6,000 Coins", "Séisme", null, @"SÉISME\n6,000 Coins")]
    [InlineData(@"Repos\n6.000 Jetons", "Séisme", 10000, @"Séisme\n10.000 Jetons")]
    [InlineData(@"CANCEL", "Mew", 5, @"CANCEL")]
    public void CasinoMenuLine(string line, string? name, int? price, string expected)
    {
        Assert.Equal(expected, SpecialPlaces.MenuLine(line, name, price));
    }

    [Fact]
    public void Casino_WritesEveryCopyAndMenu()
    {
        if (Rom("heartgold") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        SpecialPlaces s = SpecialPlaces.Load(p)!;
        IReadOnlyList<PlaceRow> rows = Table(s, "Casino").Groups[0].Sections[2].Rows;
        rows[0].Set(rows[0].Species!, 151);
        rows[0].Set(rows[0].Fields[1], 1234);
        s.Save(p);
        byte[] script = p.GetNarc(Core.Games.GameFile.Scripts)[910];
        int Count(int value)
        {
            return Enumerable.Range(0, script.Length - 1).Count(i => script[i] == (value & 0xFF) && script[i + 1] == value >> 8);
        }

        Assert.Equal(0, Count(200));
        Assert.Equal(2, Count(1234));
        Assert.Equal("MEW{0203:005A}1,234 Coins", p.GetText(603).Lines[0x18]);
        // The same Pokémon twice: rejected, nothing is written.
        rows[1].Set(rows[1].Species!, 151);
        Assert.Throws<InvalidOperationException>(() => s.Save(p));
        Assert.Equal("EKANS{0203:0067}700 Coins", p.GetText(603).Lines[0x19]);
        // Changing a TM prize updates the menu.
        MachineTable machines = p.LoadMachines()!;
        machines.Moves[89] = 89; // TM90: Earthquake
        p.SaveMachines(machines);
        Assert.Equal(@"EARTHQUAKE\n2,000 Coins", p.GetText(603).Lines[0x0E]);
    }

    [Fact]
    public void Set_KeepsRowConsistent()
    {
        if (Rom("heartgold") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        SpecialPlaces s = SpecialPlaces.Load(p)!;
        PlaceRow tree = Table(s, "Coup d'Boule").Rows.First();
        tree.Set(tree.Fields[1], 40);
        Assert.Equal((40, 40), (tree.Fields[1].Value, tree.Fields[2].Value));
        tree.Set(tree.Fields[2], 12);
        Assert.Equal((12, 12), (tree.Fields[1].Value, tree.Fields[2].Value));

        // Pokéwalker: possible gender and moves of the new Pokémon; full return to the original.
        PlaceRow walker = Table(s, "Pokéwalker").Groups[0].Sections[1].Rows[0];
        var before = walker.Fields.Select(f => f.Value).ToList();
        PlaceField Gender()
        {
            return walker.Fields.Single(f => f.Role == PlaceRole.Gender);
        }

        walker.Set(walker.Species!, 81); // Magnemite, genderless
        Assert.Equal(2, Gender().Value);
        IReadOnlyList<int> moves = p.LoadLearnsets().Single(l => l.Index == 81).MovesAtLevel(8);
        Assert.Equal(moves.Concat(new int[4]).Take(4), walker.Fields.Where(f => f.Role == PlaceRole.Move).Select(f => f.Value));
        walker.Set(walker.Species!, 128); // Tauros, always male
        Assert.Equal(0, Gender().Value);
        walker.Set(walker.Species!, 115);
        Assert.Equal(before, walker.Fields.Select(f => f.Value));
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void Randomizer_ChangesSpeciesAndPrizes(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        SpecialPlaces? Run(long seed, bool shouldIncludeSpecies, bool shouldIncludePrizes)
        {
            var p = RomProject.Open(path);
            new Randomizer().Run(p, new RandomizerSettings { Seed = seed, ShouldRandomizeSpecialPlaces = shouldIncludeSpecies, ShouldRandomizeSpecialPrizes = shouldIncludePrizes, WildLevelPercent = shouldIncludeSpecies ? 120 : 100 });
            return SpecialPlaces.Load(p);
        }

        static List<int> Values(SpecialPlaces s, Func<PlaceField, bool> which)
        {
            return [.. s.Tables.SelectMany(t => t.Rows).SelectMany(r => r.Fields).Where(which).Select(f => f.Value)];
        }

        if (Run(1, true, true) is not { } both)
        {
            Assert.Equal("black", name); // no special places: step skipped without error
            return;
        }

        SpecialPlaces original = SpecialPlaces.Load(RomProject.Open(path))!;
        bool Species(PlaceField f)
        {
            return f.Kind == PlaceFieldKind.Species;
        }

        bool Item(PlaceField f)
        {
            return f.Kind == PlaceFieldKind.Item;
        }

        Assert.Equal(Values(both, _ => true), Values(Run(1, true, true)!, _ => true));
        Assert.NotEqual(Values(original, Species), Values(both, Species));
        Assert.DoesNotContain(Values(both, Species), RandomizerContext.IsLegendary);
        SpecialPlaces prizes = Run(1, false, true)!;
        Assert.Equal(Values(original, f => !Item(f)), Values(prizes, f => !Item(f)));
        Assert.NotEqual(Values(original, Item), Values(prizes, Item));
        var catalog = ItemCatalog.Load(RomProject.Open(path));
        Assert.Equal(Values(original, Item).Select(catalog.IsTm), Values(prizes, Item).Select(catalog.IsTm));

        // Trees: only the Berries or Apricorns change, never any other item.
        var r = RomProject.Open(path);
        new Randomizer().Run(r, new RandomizerSettings { Seed = 5, ShouldRandomizeTrees = true });
        SpecialPlaces trees = SpecialPlaces.Load(r)!;
        foreach ((PlaceTable a, PlaceTable b) in original.Tables.Zip(trees.Tables))
        {
            Assert.Equal(a.Content != PlaceContent.Trees, a.Rows.SelectMany(x => x.Fields).Select(f => f.Value).SequenceEqual(b.Rows.SelectMany(x => x.Fields).Select(f => f.Value)));
        }
    }
}
