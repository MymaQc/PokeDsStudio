using System.Security.Cryptography;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>Options for evolutions and learned moves (RandomizerSettings.EvoMoves.cs, EvolutionMoveSteps.cs).</summary>
public class EvoMovesRandomizerTests
{
    private static string? Rom(string name)
    {
        var dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        var path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    public static TheoryData<string> Main => new() { "diamond", "heartgold", "black", "black2" };
    public static TheoryData<string> All => new() { "diamond", "pearl", "heartgold", "soulsilver", "black", "white", "black2" };

    private static (RomProject Project, RandomizerResult Result) Run(string path, RandomizerSettings settings)
    {
        var project = RomProject.Open(path);
        var result = new Randomizer().Run(project, settings);
        project.Flush();
        return (project, result);
    }

    private static string Hash(RomProject p, GameFile file) => Convert.ToHexString(SHA256.HashData(p.GetNarc(file).ToBytes()));

    // ------------------------------------------------------------------ Options disabled = same result as before

    [Fact]
    public void NewOptions_DefaultToOff()
    {
        var s = new RandomizerSettings();
        Assert.False(s.EvolutionsSameType);
        Assert.False(s.EvolutionsLimitThreeStages);
        Assert.Equal(0, s.EvolutionsMaxLevel);
        Assert.False(s.RemoveTimeBasedEvolutions);
        Assert.False(s.MovesetsReorderDamaging);
        Assert.False(s.MovesetsBanBrokenMoves);
        Assert.Equal(0, s.MovesetsGoodDamagingPercent);
        // An old share code (without these fields) gives the same settings as before.
        var old = RandomizerSettings.FromJson("{\"Seed\":5,\"Movesets\":\"Random\"}");
        Assert.Equal(new RandomizerSettings { Seed = 5, Movesets = MovesetsMode.Random }, old);
    }

    [Fact]
    public void NewOptions_ShareCodeRoundTrip()
    {
        var s = new RandomizerSettings
        {
            Seed = 77, EvolutionsSameType = true, EvolutionsLimitThreeStages = true, EvolutionsMaxLevel = 35,
            RemoveTimeBasedEvolutions = true, Movesets = MovesetsMode.MetronomeOnly, MovesetsReorderDamaging = true,
            MovesetsBanBrokenMoves = true, MovesetsGoodDamagingPercent = 40,
        };
        Assert.Equal(s, RandomizerSettings.FromShareCode(s.ToShareCode()));
    }

    /// <summary>
    /// Full ROM (SHA-256) obtained BEFORE these options were added, with the same seeds and settings: the modified
    /// steps (evolutions, moves) draw no extra numbers when the new options are disabled.
    /// If another step enabled here (types, stats, impossible evolutions) is changed on purpose, these
    /// fingerprints must be regenerated.
    /// </summary>
    [Theory]
    [InlineData("diamond", "A", "04E290F6177730734EAF586503BA153776A6879A0B2DCEB9A74204B601735887")]
    [InlineData("diamond", "B", "5B3A19F62FEB1665B79CCC04B9CA700BB6A8044D78DAA8D715D328A0088CCAEA")]
    [InlineData("heartgold", "A", "1C23F08E3312497B2C77724C830E2AB4AAC3127827E2A335B50A896AED01AD6D")]
    [InlineData("heartgold", "B", "B7EA7A7C7F58BC8E9614A63E42E988B678F2666A9A9D36FD1002EFEE882B7D51")]
    [InlineData("black", "A", "9E388E4BCC5D7D052C3FC0A5FC72DEAC441692DB97599F05F5530B124530564D")]
    [InlineData("black", "B", "FCBA2CF711B85F3AA4D72564F5D0AB89B8A688A64AA4B9939BD3ED69F42007BD")]
    [InlineData("black2", "A", "0F84F4687A881334A680B02C2EB41D5C9661644F0B41DA9F6AB3BDE53D8FEE89")]
    [InlineData("black2", "B", "57D065B18C1233E77514D99390085CC2C3A949058DE89EDF0C83D3F6876764F2")]
    public void NewOptionsOff_GiveTheSameRomAsBefore(string name, string set, string expected)
    {
        if (Rom(name) is not { } path)
            return;
        var settings = set == "A"
            ? new RandomizerSettings
            {
                Seed = 20261214, Types = TypesMode.Random, BaseStats = BaseStatsMode.Shuffle,
                Evolutions = EvolutionsMode.RandomSimilarStrength, FixImpossibleEvolutions = true,
                Movesets = MovesetsMode.PreferSameType,
            }
            : new RandomizerSettings
            {
                Seed = 99, Evolutions = EvolutionsMode.Random, EvolutionsNoWeaker = false,
                Movesets = MovesetsMode.Random, MovesetsGuaranteeDamagingStart = false,
            };
        var (project, _) = Run(path, settings);
        Assert.Equal(expected, RomTestTools.SavedFileHash(project.Rom));
    }

    // ------------------------------------------------------------------ Random evolutions: same type, 3 stages

    [Theory]
    [MemberData(nameof(Main))]
    public void RandomEvolutions_SameTypeAndThreeStages(string name)
    {
        if (Rom(name) is not { } path)
            return;
        var settings = new RandomizerSettings
        {
            Seed = 314, Evolutions = EvolutionsMode.RandomSimilarStrength, EvolutionsSameType = true,
            EvolutionsLimitThreeStages = true, FixImpossibleEvolutions = true,
        };
        var (project, result) = Run(path, settings);
        int species = GameFiles.SpeciesCount(project.Game);
        var personal = project.LoadPersonal();
        var parent = new Dictionary<int, int>();
        int edges = 0, sameType = 0;
        foreach (var set in project.LoadEvolutions().Where(e => e.Index >= 1 && e.Index <= species))
            foreach (var e in set.Evolutions.Where(e => e.Target >= 1 && e.Target <= species))
            {
                Assert.False(RandomizerContext.IsLegendary(e.Target));
                Assert.True(parent.TryAdd(e.Target, set.Index), $"{e.Target} has two pre-evolutions");
                edges++;
                var (a, b) = (personal[set.Index], personal[e.Target]);
                if (a.Type1 == b.Type1 || a.Type1 == b.Type2 || a.Type2 == b.Type1 || a.Type2 == b.Type2)
                    sameType++;
            }
        foreach (int s in parent.Keys)
        {
            int cur = s, depth = 0;
            while (parent.TryGetValue(cur, out cur))
                Assert.True(++depth <= 2, $"line with more than 3 stages around {project.PokemonNames[s]}");
        }
        Assert.True(edges > 250, $"only {edges} evolutions");
        Assert.True(sameType >= edges * 0.95, $"{sameType}/{edges} evolutions of the same type");
        Assert.True(result.Log.Warnings.Count < 15, string.Join("\n", result.Log.Warnings));

        // Determinism.
        Assert.Equal(Hash(project, GameFile.Evolutions), Hash(Run(path, settings).Project, GameFile.Evolutions));
    }

    // ------------------------------------------------------------------ Evolutions without time of day

    [Theory]
    [MemberData(nameof(All))]
    public void RemoveTimeBasedEvolutions_KeepsEverySpeciesObtainable(string name)
    {
        if (Rom(name) is not { } path)
            return;
        var original = RomProject.Open(path).LoadEvolutions();
        foreach (bool fixImpossible in new[] { false, true })
        {
            var (project, result) = Run(path, new RandomizerSettings { Seed = 1, RemoveTimeBasedEvolutions = true, FixImpossibleEvolutions = fixImpossible });
            Assert.Empty(result.Log.Warnings);
            var sets = project.LoadEvolutions();
            Assert.Equal(original.Count, sets.Count);
            for (int i = 1; i < sets.Count; i++)
            {
                var set = sets[i];
                // All the original evolutions still exist (same targets).
                Assert.True(original[i].Evolutions.Select(e => e.Target).Where(t => t > 0).ToHashSet()
                    .SetEquals(set.Evolutions.Select(e => e.Target).Where(t => t > 0)), $"species {i}");
                foreach (var e in set.Evolutions)
                {
                    var m = set.MethodOf(e);
                    Assert.DoesNotContain(m, new[] { EvolutionMethod.FriendshipDay, EvolutionMethod.FriendshipNight });
                    if (m is EvolutionMethod.HeldItemDay or EvolutionMethod.HeldItemNight)
                    {
                        var other = m == EvolutionMethod.HeldItemDay ? EvolutionMethod.HeldItemNight : EvolutionMethod.HeldItemDay;
                        Assert.Contains(set.Evolutions, x => set.MethodOf(x) == other && x.Parameter == e.Parameter && x.Target == e.Target);
                    }
                }
                // Distinct branches never share the same condition.
                var conditions = set.Evolutions.GroupBy(e => (e.MethodCode, e.Parameter));
                Assert.All(conditions, g => Assert.Single(g.Select(e => e.Target).Distinct()));
            }
            // Eevee: Espeon with the Sun Stone, Umbreon with the Moon Stone.
            var eevee = sets[133];
            Assert.Contains(eevee.Evolutions, e => e.Target == 196 && eevee.MethodOf(e) == EvolutionMethod.UseItem && e.Parameter == TimeBasedEvolutionsStep.SunStone);
            Assert.Contains(eevee.Evolutions, e => e.Target == 197 && eevee.MethodOf(e) == EvolutionMethod.UseItem && e.Parameter == TimeBasedEvolutionsStep.MoonStone);
            Assert.Equal("Sun Stone", project.ItemNames[TimeBasedEvolutionsStep.SunStone], ignoreCase: true);
            Assert.Equal("Moon Stone", project.ItemNames[TimeBasedEvolutionsStep.MoonStone], ignoreCase: true);
            // Riolu → Lucario: happiness at any time of day.
            Assert.Contains(sets[447].Evolutions, e => e.Target == 448 && sets[447].MethodOf(e) == EvolutionMethod.Friendship);
        }
    }

    [Theory]
    [MemberData(nameof(Main))]
    public void RemoveTimeBasedEvolutions_WithRandomEvolutions(string name)
    {
        if (Rom(name) is not { } path)
            return;
        var (project, result) = Run(path, new RandomizerSettings
        {
            Seed = 8, Evolutions = EvolutionsMode.Random, FixImpossibleEvolutions = true, RemoveTimeBasedEvolutions = true,
        });
        Assert.True(result.Log.Warnings.Count == 0, string.Join("\n", result.Log.Warnings));
        foreach (var set in project.LoadEvolutions().Where(s => s.Index >= 1))
        {
            Assert.DoesNotContain(set.Evolutions, e => set.MethodOf(e) is EvolutionMethod.FriendshipDay or EvolutionMethod.FriendshipNight);
            Assert.All(set.Evolutions.GroupBy(e => (e.MethodCode, e.Parameter)), g => Assert.Single(g.Select(e => e.Target).Distinct()));
        }
    }

    // ------------------------------------------------------------------ Easier evolutions

    [Theory]
    [MemberData(nameof(Main))]
    public void EasierEvolutions_LowerLevels(string name)
    {
        if (Rom(name) is not { } path)
            return;
        var original = RomProject.Open(path).LoadEvolutions();
        var (project, result) = Run(path, new RandomizerSettings { Seed = 1, EvolutionsMaxLevel = 40 });
        Assert.Empty(result.Log.Warnings);
        var sets = project.LoadEvolutions();
        int lowered = 0;
        for (int i = 1; i < sets.Count; i++)
        {
            Assert.Equal(original[i].Evolutions.Count, sets[i].Evolutions.Count);
            for (int k = 0; k < sets[i].Evolutions.Count; k++)
            {
                var (before, after) = (original[i].Evolutions[k], sets[i].Evolutions[k]);
                Assert.Equal(before.Target, after.Target);
                Assert.Equal(before.MethodCode, after.MethodCode);
                if (sets[i].MethodOf(after).ParameterKind() != EvolutionParameterKind.Level)
                {
                    Assert.Equal(before.Parameter, after.Parameter);
                    continue;
                }
                bool intermediate = after.Target < sets.Count && sets[after.Target].Evolutions.Count > 0;
                Assert.True(after.Parameter <= (intermediate ? 30 : 40));
                Assert.Equal(Math.Min(before.Parameter, intermediate ? 30 : 40), after.Parameter);
                if (after.Parameter != before.Parameter)
                    lowered++;
            }
        }
        Assert.True(lowered >= 10, $"{lowered} evolutions lowered");
        // Dratini 30 → Dragonair (unchanged), Dragonair 55 → Dragonite 40; Larvitar 30 → Pupitar, Pupitar 55 →
        // Tyranitar 40.
        Assert.Equal(30, sets[147].Evolutions.Single(e => e.Target == 148).Parameter);
        Assert.Equal(40, sets[148].Evolutions.Single(e => e.Target == 149).Parameter);
        Assert.Equal(40, sets[247].Evolutions.Single(e => e.Target == 248).Parameter);
    }

    // ------------------------------------------------------------------ Learned moves

    [Theory]
    [MemberData(nameof(Main))]
    public void RandomMovesets_BanReorderAndGoodMoves(string name)
    {
        if (Rom(name) is not { } path)
            return;
        var settings = new RandomizerSettings
        {
            Seed = 2718, Movesets = MovesetsMode.PreferSameType, MovesetsBanBrokenMoves = true,
            MovesetsReorderDamaging = true, MovesetsGoodDamagingPercent = 50,
        };
        var (project, result) = Run(path, settings);
        Assert.Empty(result.Log.Warnings);
        int species = GameFiles.SpeciesCount(project.Game);
        var moves = project.LoadMoves();
        int Power(int m) => moves[m].Category == Core.Moves.MoveCategory.Status ? 0 : moves[m].Power;
        bool Good(int m) => Power(m) >= 100 || (Power(m) >= 50 && (moves[m].Accuracy >= 90 || moves[m].Accuracy == 0));
        int total = 0, good = 0;
        foreach (var ls in project.LoadLearnsets().Where(l => l.Index >= 1 && l.Index <= species && l.Entries.Count > 0))
        {
            foreach (var e in ls.Entries)
                Assert.DoesNotContain(e.Move, MovesetOptions.BrokenMoves);
            var damaging = ls.Entries.Select(e => Power(e.Move)).Where(p => p > 1).ToList();
            Assert.Equal(damaging.Order(), damaging);
            int first = Math.Max(1, ls.Entries.Min(e => e.Level));
            Assert.Contains(ls.Entries, e => e.Level <= first && Power(e.Move) > 0);
            total += ls.Entries.Count;
            good += ls.Entries.Count(e => Good(e.Move));
        }
        // 50% of "good" moves guaranteed, plus those drawn at random among all moves.
        Assert.True(good >= total * 0.55, $"{good}/{total} bonnes attaques");
        Assert.Equal(Hash(project, GameFile.Learnsets), Hash(Run(path, settings).Project, GameFile.Learnsets));

        // Without the option, the banned moves do appear (the ban has an effect).
        var (plain, _) = Run(path, settings with { MovesetsBanBrokenMoves = false, MovesetsGoodDamagingPercent = 0 });
        Assert.Contains(plain.LoadLearnsets().SelectMany(l => l.Entries), e => MovesetOptions.BrokenMoves.Contains(e.Move));
    }

    [Theory]
    [MemberData(nameof(Main))]
    public void ReorderOnly_KeepsOriginalMovesAndStatusSlots(string name)
    {
        if (Rom(name) is not { } path)
            return;
        var original = RomProject.Open(path).LoadLearnsets();
        var (project, result) = Run(path, new RandomizerSettings { Seed = 1, MovesetsReorderDamaging = true });
        Assert.Empty(result.Log.Warnings);
        var moves = project.LoadMoves();
        int Power(int m) => moves[m].Category == Core.Moves.MoveCategory.Status ? 0 : moves[m].Power;
        var learnsets = project.LoadLearnsets();
        int changed = 0;
        for (int i = 0; i < learnsets.Count; i++)
        {
            var (before, after) = (original[i].Entries, learnsets[i].Entries);
            Assert.Equal(before.Select(e => e.Level), after.Select(e => e.Level));
            Assert.Equal(before.Select(e => e.Move).Order(), after.Select(e => e.Move).Order());
            for (int k = 0; k < before.Count; k++)
                if (Power(before[k].Move) <= 1)
                    Assert.Equal(before[k].Move, after[k].Move);
            var damaging = after.Select(e => Power(e.Move)).Where(p => p > 1).ToList();
            Assert.Equal(damaging.Order(), damaging);
            if (!before.SequenceEqual(after))
                changed++;
        }
        Assert.True(changed > 50, $"{changed} lists reordered");
    }

    [Theory]
    [MemberData(nameof(Main))]
    public void MetronomeOnly_LearnsetsAndTrainers(string name)
    {
        if (Rom(name) is not { } path)
            return;
        foreach (var trainers in new[] { TrainerPokemonMode.Unchanged, TrainerPokemonMode.Random })
        {
            var project = RomProject.Open(path);
            var result = new Randomizer().Run(project, new RandomizerSettings
            {
                Seed = 3, Movesets = MovesetsMode.MetronomeOnly, MovesetsReorderDamaging = true, TrainerPokemon = trainers,
            });
            Assert.Empty(result.Log.Warnings);
            var output = Path.Combine(Path.GetTempPath(), $"pokeds_metronome_{name}_{trainers}.nds");
            try
            {
                project.Save(output);
                var r = RomProject.Open(output);
                int species = GameFiles.SpeciesCount(r.Game);
                var learnsets = r.LoadLearnsets();
                for (int s = 1; s <= species; s++)
                    Assert.Equal(new[] { new LearnsetEntry(1, MovesetOptions.Metronome) }, learnsets[s].Entries);
                var withMoves = r.LoadTrainers().Where(t => t.HasMoves).ToList();
                Assert.NotEmpty(withMoves);
                foreach (var mon in withMoves.SelectMany(t => t.Team))
                    Assert.Equal(new ushort[] { MovesetOptions.Metronome, 0, 0, 0 }, mon.Moves);
            }
            finally
            {
                File.Delete(output);
            }
        }
    }
}
