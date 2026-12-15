using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

/// <summary>Pickup items and type-themed wild zones, on the real ROMs.</summary>
public class PickupAndThemeTests
{
    private static string? Rom(string name)
    {
        var dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        var path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    [InlineData("diamond", 11, 108)]
    [InlineData("pearl", 11, 108)]
    [InlineData("heartgold", 12, 80)]
    [InlineData("soulsilver", 12, 80)]
    [InlineData("black", 92, 80)]
    [InlineData("white", 92, 80)]
    [InlineData("black2", 166, 80)]
    public void Pickup_IsFoundInEveryGame(string rom, int overlay, int twelfthCommon)
    {
        if (Rom(rom) is not { } path)
            return;
        var pickup = PickupItems.Load(RomProject.Open(path));
        Assert.NotNull(pickup);
        Assert.Equal(overlay, pickup!.Overlay);
        Assert.Equal(17, pickup.Common[0]);          // Potion
        Assert.Equal(41, pickup.Common[^1]);         // Max Elixir
        Assert.Equal(twelfthCommon, pickup.Common[11]);
        Assert.Equal(25, pickup.Rare[0]);            // Hyper Potion
        Assert.Equal(234, pickup.Rare[9]);           // Leftovers
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public void Pickup_RandomizedAndSaved(string rom)
    {
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var original = PickupItems.Load(p)!;
        var result = new Randomizer().Run(p, new RandomizerSettings { Seed = 3, RandomizePickupItems = true });
        Assert.Contains("Objets courants", result.Log.ToString());

        var output = Path.Combine(Path.GetTempPath(), $"pokeds-pickup-{rom}.nds");
        try
        {
            p.Save(output);
            var reloaded = RomProject.Open(output);
            // The modified lists are no longer recognized by their content: read back at the same positions.
            var data = reloaded.Rom.GetOverlay(original.Overlay);
            var common = Enumerable.Range(0, 18).Select(k => (int)BitConverter.ToUInt16(data, original.CommonOffset + k * 2)).ToList();
            var rare = Enumerable.Range(0, 11).Select(k => (int)BitConverter.ToUInt16(data, original.RareOffset + k * 2)).ToList();
            var cat = ItemCatalog.Load(reloaded);
            Assert.NotEqual(original.Common, common);
            Assert.Equal(18, common.Distinct().Count());
            Assert.Equal(11, rare.Distinct().Count());
            Assert.All(common, i => Assert.True(cat.IsOrdinary(i) && !cat.IsTm(i), cat.Name(i)));
            Assert.All(rare, i => Assert.True(cat.IsOrdinary(i), cat.Name(i)));
        }
        finally { File.Delete(output); }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("black")]
    public void ThemedAreas_OneTypePerZone(string rom)
    {
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var result = new Randomizer().Run(p, new RandomizerSettings
        {
            Seed = 11,
            WildPokemon = WildPokemonMode.AreaOneToOne,
            WildTypeThemedAreas = true,
        });
        var personal = p.LoadPersonal();
        int checkedZones = 0;
        foreach (var zone in p.LoadEncounters(withLocationNames: false).Where(z => z.HasEncounters))
        {
            var species = zone.AllSlots.Select(s => s.Species).Where(s => s > 0 && s < personal.Count).Distinct().ToList();
            if (species.Count < 2)
                continue;
            // A type shared by all the species of the zone.
            var common = species.Select(s => new[] { (int)personal[s].Type1, (int)personal[s].Type2 }.ToHashSet())
                .Aggregate((a, b) => { a.IntersectWith(b); return a; });
            Assert.NotEmpty(common);
            checkedZones++;
        }
        Assert.True(checkedZones > 20, $"{checkedZones} areas checked");
        Assert.Matches(@"\[[^\]]+\] :", result.Log.ToString());
    }

    [Fact]
    public void Pickup_ReRandomizedProject_AndComparison()
    {
        if (Rom("diamond") is not { } path)
            return;
        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, RandomizePickupItems = true });
        // Second pass on an already modified project: lists found thanks to the original ROM.
        var second = new Randomizer().Run(p, new RandomizerSettings { Seed = 2, RandomizePickupItems = true });
        Assert.DoesNotContain(second.Log.Warnings, w => w.Contains("Ramassage"));
        Assert.Contains("Objets courants", second.Log.ToString());
        p.Flush();
        var groups = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), p);
        var pickup = Assert.Single(groups, g => g.Name == "Ramassage");
        Assert.Contains(pickup.Entries, e => e.Title == "Objets courants" && e.Changes.Count > 0);
    }
}

/// <summary>"IA experte partout" option.</summary>
public class TrainerAiTests
{
    private static string? Rom(string name)
    {
        var dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        var path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public void SmartAi_AddsExpertFlags_KeepsTutorials(string rom)
    {
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var before = PokeDsStudio.Core.Trainers.TrainerData.LoadTrainers(p);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, TrainersSmartAi = true });
        var after = PokeDsStudio.Core.Trainers.TrainerData.LoadTrainers(p);
        for (int i = 0; i < before.Count; i++)
        {
            var (o, n) = (before[i], after[i]);
            if (o.Team.Count == 0 || p.Game.Generation == 5 && (o.AiFlags & 0x10) != 0)
                Assert.Equal(o.AiFlags, n.AiFlags);
            else
                Assert.Equal(o.AiFlags | 0x7u, n.AiFlags);
            Assert.Equal(o.Team.Select(m => m.Species), n.Team.Select(m => m.Species));
        }
    }
}
