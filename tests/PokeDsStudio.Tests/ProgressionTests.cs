using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Core.Tweaks;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>"Tout le monde évolue", added held items, difficulty curve (on the real ROMs).</summary>
public class ProgressionTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(dir is null ? null : Path.Combine(dir, name + ".nds"));
    }

    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void EveryoneEvolves_AddsLevelEvolutions_WithoutLoops(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        int count = GameFiles.SpeciesCount(p.Game);
        var before = p.LoadEvolutions().Where(e => e.Index >= 1 && e.Index <= count).ToDictionary(e => e.Index, e => e.Evolutions.Count);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 3, ShouldEveryoneEvolve = true });
        RomProject q = Reload(p);
        var sets = q.LoadEvolutions().Where(e => e.Index >= 1 && e.Index <= count).ToList();

        // No loop: every evolution chain ends.
        var next = sets.ToDictionary(s => s.Index, s => s.Evolutions.Where(v => v.Target >= 1 && v.Target <= count).Select(v => v.Target).ToList());
        var done = new HashSet<int>();
        bool Loops(int s, HashSet<int> path)
        {
            if (done.Contains(s))
            {
                return false;
            }

            if (!path.Add(s))
            {
                return true;
            }

            bool hasLoop = next.TryGetValue(s, out List<int>? targets) && targets.Any(t => Loops(t, path));
            path.Remove(s);
            done.Add(s);
            return hasLoop;
        }

        Assert.All(next.Keys, s => Assert.False(Loops(s, []), $"evolution loop from #{s}"));

        // The additions: level-based evolution (20 to 80) into a stronger species, never a legendary.
        List<PokemonPersonal> personal = q.LoadPersonal();
        int added = 0;
        foreach (EvolutionSet s in sets.Where(s => s.Evolutions.Count == before[s.Index] + 1))
        {
            added++;
            Assert.Equal(0, before[s.Index]);
            Evolution evo = s.Evolutions[^1];
            Assert.Equal(EvolutionMethod.Level, s.MethodOf(evo));
            Assert.InRange(evo.Parameter, 20, 80);
            Assert.False(RandomizerContext.IsLegendary(evo.Target));
            Assert.True(personal[evo.Target].BaseStats.Sum(b => b) > personal[s.Index].BaseStats.Sum(b => b));
        }
        // Almost all non-legendary final-stage Pokémon evolve (except the strongest ones).
        int finals = before.Count(kv => kv.Value == 0 && !RandomizerContext.IsLegendary(kv.Key));
        Assert.True(added >= finals * 0.9, $"{added} evolutions added for {finals} final species");
        Assert.All(sets.Where(s => s.Evolutions.Count != before[s.Index]), s => Assert.Equal(before[s.Index] + 1, s.Evolutions.Count));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void WildHeldItemsAdd_FillsOnlyEmptySpecies(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        int count = GameFiles.SpeciesCount(p.Game);
        List<PokemonPersonal> before = p.LoadPersonal();
        new Randomizer().Run(p, new RandomizerSettings { Seed = 5, WildHeldItemsAddPercent = 100 });
        List<PokemonPersonal> after = Reload(p).LoadPersonal();
        for (int s = 1; s <= count; s++)
        {
            if (before[s].HeldItems.Any(h => h != 0))
            {
                Assert.Equal(before[s].HeldItems, after[s].HeldItems);
            }
            else
            {
                Assert.NotEqual(0, after[s].HeldItems[0]);
            }
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void DifficultyCurve_SegmentsFollowTheGyms_AndApplyScalesProgressively(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<Trainer> trainers = p.LoadTrainers();
        IReadOnlyList<CurveSegment> curve = DifficultyCurve.Compute(p, trainers);
        Assert.Equal(p.Game.Family == GameFamily.HeartGoldSoulSilver ? 17 : 9, curve.Count);
        Assert.All(curve, c => Assert.True(c.BossLevel > 0));
        // Before the 1st badge, trainers are weak; the League is the strongest.
        Assert.InRange(curve[0].AverageLevel, 2, 20);
        Assert.True(curve[^1].BossLevel >= curve[0].BossLevel + 30);
        Assert.True(curve.Sum(c => c.TrainerCount) > trainers.Count / 2);

        // Adjustment preview 100% → 150%: first tier unchanged, League ×1.5.
        IReadOnlyList<CurveSegment> preview = DifficultyCurve.Compute(p, trainers, 100, 150);
        Assert.Equal(curve[0].BossLevel, preview[0].BossLevel);
        Assert.Equal(Math.Min(100, (int)Math.Round(curve[^1].BossLevel * 1.5)), preview[^1].BossLevel);

        // Applied by the randomizer, read back after saving: the Gym Leaders follow the preview.
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, DifficultyStartPercent = 100, DifficultyEndPercent = 150 });
        IReadOnlyList<CurveSegment> after = DifficultyCurve.Compute(Reload(p), Reload(p).LoadTrainers());
        for (int i = 0; i < curve.Count; i++)
        {
            Assert.Equal(preview[i].BossLevel, after[i].BossLevel);
        }
    }

    [Fact]
    public void Factor_IsLinearBetweenStartAndEnd()
    {
        Assert.Equal(1.0, DifficultyCurve.Factor(0, 9, 100, 150), 6);
        Assert.Equal(1.25, DifficultyCurve.Factor(4, 9, 100, 150), 6);
        Assert.Equal(1.5, DifficultyCurve.Factor(8, 9, 100, 150), 6);
        Assert.Equal(100, DifficultyCurve.ScaleLevel(90, 1.5));
        Assert.Equal(1, DifficultyCurve.ScaleLevel(1, 0.5));
    }

    [Fact]
    public void NewOptions_RoundTripThroughShareCode()
    {
        var s = new RandomizerSettings { Seed = 9, ShouldEveryoneEvolve = true, WildHeldItemsAddPercent = 30, DifficultyStartPercent = 90, DifficultyEndPercent = 130 };
        var back = RandomizerSettings.FromShareCode(s.ToShareCode());
        Assert.Equal((true, 30, 90, 130), (back.ShouldEveryoneEvolve, back.WildHeldItemsAddPercent, back.DifficultyStartPercent, back.DifficultyEndPercent));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void StartingItems_AreAddedReplacedAndRemovedExactly(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(StartingItems.IsSupported(p));
        Assert.Empty(StartingItems.Get(p));
        List<byte[]> original = Scripts(p);

        StartingItem[] first = [new(50, 99), new(1, 5), new(328, 1)];
        StartingItems.Set(p, first);
        RomProject q = Reload(p);
        Assert.Equal(first, StartingItems.Get(q));
        // Only one file changes, and it stays decodable all the way through.
        List<byte[]> changed = Scripts(q);
        int file = Assert.Single(Enumerable.Range(0, original.Count), i => !original[i].AsSpan().SequenceEqual(changed[i]));
        var table = ScriptCommandTable.For(p.Game.Family);
        var before = ScriptFile.Parse(original[file], table);
        var after = ScriptFile.Parse(changed[file], table);
        Assert.Equal(before.Errors, after.Errors);
        ushort give = p.Game.Generation == 5 ? (ushort)0xB5 : p.Game.Family == GameFamily.HeartGoldSoulSilver ? (ushort)0x7D : (ushort)0x7B;
        Assert.Equal(before.Commands.Count(c => c.Opcode == give) + 3, after.Commands.Count(c => c.Opcode == give));
        // All the original commands are still executed, in the same number.
        ushort[] Others(ScriptFile f)
        {
            return [.. f.Commands.Select(c => c.Opcode).Where(o => o != give && o != (p.Game.Generation == 4 ? 0x16 : 0x1E)).Order()];
        }

        Assert.Equal(Others(before), Others(after));

        StartingItem[] second = [new(50, 10)];
        StartingItems.Set(q, second);
        RomProject r = Reload(q);
        Assert.Equal(second, StartingItems.Get(r));
        StartingItems.Set(r, []);
        Assert.Equal(original[file], Scripts(Reload(r))[file]);
    }

    private static List<byte[]> Scripts(RomProject p)
    {
        Narc narc = p.GetNarc(GameFile.Scripts);
        return [.. Enumerable.Range(0, narc.Count).Select(i => narc[i].ToArray())];
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void FrequentPokerus_ChangesASingleByte(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(FrequentPokerus.IsSupported(p));
        Assert.False(FrequentPokerus.IsEnabled(p));
        byte[] original = p.GetArm9View().ToArray();
        FrequentPokerus.SetEnabled(p, true);
        RomProject q = Reload(p);
        Assert.True(FrequentPokerus.IsEnabled(q));
        Assert.Single(original.Zip(q.GetArm9View()), b => b.First != b.Second);
        FrequentPokerus.SetEnabled(q, false);
        Assert.Equal(original, Reload(q).GetArm9View().ToArray());
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void DifficultyMode_IsReadBackAndRestored(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.Equal(name is "black2" or "white2", DifficultyMode.IsSupported(p));
        Assert.Equal(DifficultySetting.Original, DifficultyMode.Get(p));
        if (name is not ("black2" or "white2"))
        {
            Assert.Throws<NotSupportedException>(() => DifficultyMode.Set(p, DifficultySetting.Challenge));
            return;
        }

        byte[] original = p.GetArm9View().ToArray();
        foreach (DifficultySetting setting in new[] { DifficultySetting.Unlocked, DifficultySetting.Easy, DifficultySetting.Normal, DifficultySetting.Challenge, DifficultySetting.Unlocked })
        {
            DifficultyMode.Set(p, setting);
            p = Reload(p);
            Assert.Equal(setting, DifficultyMode.Get(p));
            Assert.Contains("Mode de difficulté", RomDiff.Compare(RomProject.Open(path), p).SelectMany(g => g.Entries).SelectMany(e => e.Changes).Single());
        }

        DifficultyMode.Set(p, DifficultySetting.Original);
        Assert.Equal(original, Reload(p).GetArm9View().ToArray());

        // Level gap per zone: 1 at the start (Route 19), 5 in the Northeast, none in the Entralink.
        ZoneSettingsTable zones = ZoneSettingsTable.Load(p)!;
        Assert.Equal([1, 5, 0], new[] { 437, 0, 279 }.Select(z => zones.Zones[z].ModeLevels));
        zones.Zones[437].ModeLevels = 7;
        zones.Save(p);
        ZoneSettingsTable after = ZoneSettingsTable.Load(Reload(p))!;
        Assert.Equal(7, after.Zones[437].ModeLevels);
        Assert.Equal(zones.Zones.Select(z => (z.Place, z.Weather, z.Background, z.ModeLevels)), after.Zones.Select(z => (z.Place, z.Weather, z.Background, z.ModeLevels)));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Randomizer_AppliesStartingItemsAndPokerus(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, StartingItems = [50, 99, 1, 5000, 99999, 1], HasFrequentPokerus = true });
        RomProject q = Reload(p);
        Assert.Equal([new StartingItem(50, 99), new StartingItem(1, 999)], StartingItems.Get(q)); // unknown item discarded, quantity capped
        Assert.True(FrequentPokerus.IsEnabled(q));
        Assert.Contains(RomDiff.Compare(RomProject.Open(path), q), g => g.Name == "Objets de départ");
    }
}
