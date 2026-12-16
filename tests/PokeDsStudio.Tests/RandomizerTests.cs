using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Patching;

namespace PokeDsStudio.Tests;

public class RandomizerTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Fact]
    public void Redistribute_KeepsTotalAndBounds()
    {
        var rng = new Random(1);
        for (int t = 0; t < 1000; t++)
        {
            int total = rng.Next(180, 721);
            double[] weights = Enumerable.Range(0, 6).Select(_ => 0.5 + rng.NextDouble()).ToArray();
            int[] stats = BaseStatsStep.Redistribute(total, weights, keepHpOne: false);
            Assert.Equal(total, stats.Sum());
            Assert.True(stats[0] >= 20 && stats.All(s => s is >= 10 and <= 255));
        }
    }

    [Fact]
    public void ShareCode_RoundTrip()
    {
        var s = new RandomizerSettings { Seed = 123456789, BaseStats = BaseStatsMode.Shuffle, Types = TypesMode.Random, DualTypePercent = 42 };
        string code = s.ToShareCode();
        Assert.StartsWith("PDS1-", code);
        Assert.Equal(s, RandomizerSettings.FromShareCode(code));
        Assert.Equal(s, RandomizerSettings.FromJson(s.ToJson()));
    }

    [Fact]
    public void Bps_RoundTrip_WithMovedBlocks()
    {
        byte[] source = CompressionTests.MakeData(200_000, 5);
        // Target: reordered blocks + a few modified bytes + data appended at the end.
        byte[] target = source.AsSpan(100_000).ToArray().Concat(source.AsSpan(0, 100_000).ToArray()).ToArray();
        target[500] ^= 0xFF;
        target[150_000] ^= 0x55;
        target = [.. target, .. new byte[] { 1, 2, 3 }];

        byte[] patch = BpsPatch.Create(source, target, "test");
        Assert.True(patch.Length < 2000, $"Patch trop gros : {patch.Length}");
        Assert.Equal(target, BpsPatch.Apply(source, patch));
    }

    [Fact]
    public void Bps_RejectsWrongSource()
    {
        byte[] source = CompressionTests.MakeData(10_000, 1);
        byte[] patch = BpsPatch.Create(source, CompressionTests.MakeData(10_000, 2));
        Assert.Throws<InvalidDataException>(() => BpsPatch.Apply(CompressionTests.MakeData(10_000, 3), patch));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Randomizer_IsDeterministic_AndSaves(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var settings = new RandomizerSettings
        {
            Seed = 42,
            BaseStats = BaseStatsMode.RandomKeepTotal,
            Types = TypesMode.Random,
            Abilities = AbilitiesMode.Random,
            TmCompatibility = TmCompatibilityMode.Random,
            MinimumCatchRate = 100,
        };

        string Run()
        {
            var project = RomProject.Open(path);
            new Randomizer().Run(project, settings);
            return string.Join(";", project.LoadPersonal().Take(494).Select(p => Convert.ToHexString(p.Write())));
        }

        string first = Run();
        Assert.Equal(first, Run());

        var p1 = RomProject.Open(path);
        List<PokemonPersonal> original = p1.LoadPersonal();
        RandomizerResult result = new Randomizer().Run(p1, settings);
        List<PokemonPersonal> randomized = p1.LoadPersonal();
        Assert.Contains("Graine : 42", result.Log.ToString());
        for (int s = 1; s <= 493; s++)
        {
            Assert.Equal(original[s].BaseStatTotal, randomized[s].BaseStatTotal);
            Assert.True(randomized[s].CatchRate >= 100);
            if (p1.Game.Generation == 4)
            {
                Assert.True(randomized[s].Type1 != 9 && randomized[s].Type2 != 9);
            }

            Assert.NotEqual(25, randomized[s].Abilities[0]);
        }

        string output = Path.Combine(Path.GetTempPath(), $"pokeds_rando_{name}.nds");
        try
        {
            p1.Save(output);
            List<PokemonPersonal> reloaded = RomProject.Open(output).LoadPersonal();
            Assert.Equal(randomized[25].Write(), reloaded[25].Write());

            // The BPS patch exactly reproduces the randomized ROM from the original
            // (checked on ROMs of 128 MiB at most: the patch loads both whole ROMs into memory).
            if (new FileInfo(path).Length <= 128L << 20)
            {
                byte[] src = File.ReadAllBytes(path);
                byte[] dst = File.ReadAllBytes(output);
                byte[] patch = BpsPatch.Create(src, dst);
                Assert.True(patch.Length < dst.Length / 50, $"Patch trop gros : {patch.Length:N0} octets");
                Assert.Equal(dst, BpsPatch.Apply(src, patch));
            }
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("diamond", "PIKACHU")]
    [InlineData("black", "Pikachu")]
    public void TextTools_SearchReplaceAndCsv(string name, string pikachu)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Assert.NotEmpty(TextTools.Search(project, pikachu, isCaseSensitive: true));

        string csv = Path.Combine(Path.GetTempPath(), $"pokeds_text_{name}.csv");
        try
        {
            TextTools.ExportCsv(project, csv);
            string lines = File.ReadAllText(csv).Replace(pikachu, "Pikatchou");
            File.WriteAllText(csv, lines, new System.Text.UTF8Encoding(true));

            var fresh = RomProject.Open(path);
            int changed = TextTools.ImportCsv(fresh, csv);
            Assert.True(changed > 0);
            Assert.Equal("Pikatchou", fresh.PokemonNames[25]);
            // No other change: an import without modification must not touch anything.
            var again = RomProject.Open(path);
            TextTools.ExportCsv(again, csv);
            Assert.Equal(0, TextTools.ImportCsv(RomProject.Open(path), csv));
        }
        finally
        {
            File.Delete(csv);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void ContentSteps_KeepGamePlayable(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var original = RomProject.Open(path);
        List<PokemonPersonal> origPersonal = original.LoadPersonal();
        MachineTable origMachines = original.LoadMachines()!;
        var settings = new RandomizerSettings
        {
            Seed = 7,
            TmMoves = TmMovesMode.Random,
            TmCompatibility = TmCompatibilityMode.PreferSameType,
            Evolutions = EvolutionsMode.RandomSimilarStrength,
            ShouldFixImpossibleEvolutions = true,
            Movesets = MovesetsMode.PreferSameType,
            WildPokemon = WildPokemonMode.GlobalOneToOne,
            WildLevelPercent = 150,
            TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
            TrainerLevelPercent = 120,
        };
        var project = RomProject.Open(path);
        RandomizerResult result = new Randomizer().Run(project, settings);
        Assert.Empty(result.Log.Warnings);

        int species = GameFiles.SpeciesCount(project.Game);
        string output = Path.Combine(Path.GetTempPath(), $"pokeds_content_{name}.nds");
        try
        {
            project.Save(output);
            var r = RomProject.Open(output);

            // HMs: original moves and compatibilities (otherwise the adventure can be blocked).
            MachineTable machines = r.LoadMachines()!;
            List<PokemonPersonal> personal = r.LoadPersonal();
            int changedTms = 0;
            for (int i = 0; i < machines.Count; i++)
            {
                if (machines.IsHm(i))
                {
                    Assert.Equal(origMachines.Moves[i], machines.Moves[i]);
                    for (int s = 1; s <= species; s++)
                    {
                        Assert.Equal(origPersonal[s].TmCompatibility[i], personal[s].TmCompatibility[i]);
                    }
                }
                else if (machines.Moves[i] != origMachines.Moves[i])
                {
                    changedTms++;
                }
            }

            Assert.True(changedTms > machines.Count / 2);

            // Evolutions: no loop, no legendary target.
            var parent = new Dictionary<int, int>();
            foreach (EvolutionSet set in r.LoadEvolutions().Where(e => e.Index >= 1 && e.Index <= species))
            {
                foreach (Evolution e in set.Evolutions.Where(e => e.Target >= 1 && e.Target <= species))
                {
                    Assert.False(RandomizerContext.IsLegendary(e.Target), $"{set.Index} → {e.Target}");
                    Assert.DoesNotContain(set.MethodOf(e), new[] { EvolutionMethod.Trade, EvolutionMethod.TradeItem, EvolutionMethod.TradeSpecies });
                    parent[e.Target] = set.Index;
                }
            }

            foreach (int s in parent.Keys)
            {
                int cur = s;
                int depth = 0;
                while (parent.TryGetValue(cur, out cur))
                {
                    Assert.True(++depth < 10, $"evolution loop around {s}");
                }
            }

            // Moves: at least one offensive move at the start, never Struggle.
            List<MoveData> moves = r.LoadMoves();
            foreach (Learnset ls in r.LoadLearnsets().Where(l => l.Index >= 1 && l.Index <= species && l.Entries.Count > 0))
            {
                Assert.DoesNotContain(ls.Entries, e => e.Move == 165);
                int first = Math.Max(1, ls.Entries.Min(e => e.Level));
                Assert.Contains(ls.Entries, e => e.Level <= first && moves[e.Move].Category != Core.Moves.MoveCategory.Status);
            }

            // Trainers: valid species, learnable moves (or empty), increased levels.
            List<Trainer> origTrainers = original.LoadTrainers();
            List<Trainer> trainers = r.LoadTrainers();
            Assert.Equal(origTrainers.Count, trainers.Count);
            var learn = r.LoadLearnsets().ToDictionary(l => l.Index);
            for (int t = 0; t < trainers.Count; t++)
            {
                for (int i = 0; i < trainers[t].Team.Count; i++)
                {
                    TrainerPokemon mon = trainers[t].Team[i];
                    Assert.InRange(mon.Species, 1, species);
                    Assert.True(mon.Level >= origTrainers[t].Team[i].Level);
                    if (trainers[t].HasMoves)
                    {
                        foreach (ushort m in mon.Moves.Where(m => m != 0 && m != 33))
                        {
                            Assert.Contains(learn[mon.Species].Entries, e => e.Move == m);
                        }
                    }
                }
            }

            // Wild: valid species, non-legendary, levels within 1..100.
            foreach (EncounterSlot slot in r.LoadEncounters(false).SelectMany(z => z.AllSlots).Where(x => x.Species != 0))
            {
                Assert.InRange(slot.Species, 1, species);
                Assert.False(RandomizerContext.IsLegendary(slot.Species));
                if (slot.HasLevels)
                {
                    Assert.InRange(slot.MinLevel, 1, 100);
                }
            }
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("diamond", 387)]
    [InlineData("pearl", 387)]
    [InlineData("heartgold", 152)]
    [InlineData("soulsilver", 152)]
    public void Gen4Starters_CustomAreWrittenEverywhere(string name, int firstOriginal)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Assert.Equal(firstOriginal, Starters.Load(project)![0]);
        Assert.True(Starters.FindLocations(project).Count >= 2);

        var settings = new RandomizerSettings { Seed = 1, Starters = StartersMode.Custom, CustomStarters = [25, 133, 147] };
        Assert.Empty(new Randomizer().Run(project, settings).Log.Warnings);
        string output = Path.Combine(Path.GetTempPath(), $"pokeds_starters_{name}.nds");
        try
        {
            project.Save(output);
            var reloaded = RomProject.Open(output);
            // The original pattern has disappeared everywhere, and the new trio is present in the same number of
            // places.
            Assert.False(Starters.IsSupported(reloaded));
            byte[] arm9 = reloaded.GetArm9View();
            var blobs = new List<byte[]> { arm9 };
            blobs.AddRange(reloaded.Rom.Arm9Overlays.Select(o => reloaded.Rom.GetOverlay((int)o.Id)));
            byte[] trio = [25, 0, 0, 0, 133, 0, 0, 0, 147, 0, 0, 0];
            int count = blobs.Sum(b => Enumerable.Range(0, b.Length / 4).Count(i => b.AsSpan(i * 4).StartsWith(trio)));
            Assert.Equal(Starters.FindLocations(project).Count, count);

            // Intro texts: the old starter is no longer mentioned, Pikachu is mentioned more.
            var original = RomProject.Open(path);
            string oldName = original.PokemonNames[firstOriginal];
            int Hits(RomProject r, string q)
            {
                return TextTools.Search(r, q).Count(h => h.Text.Contains("Pokémon", StringComparison.OrdinalIgnoreCase));
            }

            Assert.True(Hits(reloaded, "Pikachu") > Hits(original, "Pikachu"));
            Assert.True(Hits(reloaded, oldName) < Hits(original, oldName));
        }
        finally
        {
            File.Delete(output);
        }
    }
}
