using System.Reflection;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>
/// Extra trainer options (additional Pokémon, forced evolutions, double battles, shuffled names) on real ROMs
/// (active only with POKEDS_ROM_DIR).
/// </summary>
public class TrainerExtrasTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    /// <summary>First Gym Leader of each game (trainer no.).</summary>
    private static int FirstLeader(string rom)
    {
        return rom switch
        {
            "diamond" or "pearl" or "platinum" => 246,
            "heartgold" or "soulsilver" => 20,
            "black" or "white" => 12,
            _ => 156,
        };
    }

    private static readonly RandomizerSettings s_base = new()
    {
        Seed = 20261214,
        Starters = StartersMode.RandomThreeStage,
        ShouldRivalCarryStarter = true,
        TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
        TrainerLevelPercent = 120,
        WildPokemon = WildPokemonMode.AreaOneToOne,
        Movesets = MovesetsMode.PreferSameType,
    };

    private static bool IsNewStep(IRandomizerStep s)
    {
        return s is TrainerExtraPokemonStep or TrainerForceEvolvedStep or TrainerDoubleBattlesStep or TrainerNamesStep;
    }

    /// <summary>Randomizes then saves to a temporary file; returns the path.</summary>
    private static (string Path, RandomizerResult Result) RunAndSave(string source, RandomizerSettings settings, string tag,
        bool shouldSkipNewSteps = false)
    {
        var project = RomProject.Open(source);
        var randomizer = new Randomizer();
        if (shouldSkipNewSteps)
        {
            // List of steps from before the trainer options were added.
            var steps = (List<IRandomizerStep>)typeof(Randomizer)
                .GetField("_steps", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(randomizer)!;
            Assert.Equal(4, steps.RemoveAll(IsNewStep));
        }

        RandomizerResult result = randomizer.Run(project, settings);
        string output = Path.Combine(Path.GetTempPath(), $"pokeds_trextra_{tag}_{Guid.NewGuid():N}.nds");
        project.Save(output);
        return (output, result);
    }

    [Fact]
    public void NewOptionsAreOffByDefault()
    {
        var s = new RandomizerSettings();
        Assert.Equal(0, s.TrainerExtraPokemon);
        Assert.Equal(0, s.TrainerExtraPokemonImportant);
        Assert.Equal(0, s.TrainerForceFullyEvolvedLevel);
        Assert.False(s.HasTrainerDoubleBattles || s.ShouldRandomizeTrainerNames || s.ShouldRandomizeTrainerClassNames || s.ShouldIncludeImportantTrainerNames);
        IReadOnlyList<IRandomizerStep> steps = new Randomizer().Steps;
        Assert.DoesNotContain(steps, st => IsNewStep(st) && st.IsEnabled(s));
        // The new steps come after all the others (after the game tweaks).
        int tweaks = steps.ToList().FindIndex(st => st is CodeTweaksStep);
        Assert.All(steps.Where(IsNewStep), st => Assert.True(steps.ToList().IndexOf(st) > tweaks));

        RandomizerSettings on = s with { TrainerExtraPokemon = 2, HasTrainerDoubleBattles = true, TrainerForceFullyEvolvedLevel = 40, ShouldRandomizeTrainerNames = true };
        Assert.Equal(on, RandomizerSettings.FromShareCode(on.ToShareCode()));
    }

    /// <summary>Added items: useful to the holder, no duplicates within the team, original items kept, rest of the team
    /// unchanged.</summary>
    [Theory]
    [InlineData("diamond", false)]
    [InlineData("heartgold", true)]
    [InlineData("black", false)]
    [InlineData("black2", true)]
    public void HeldItems_AreAddedToTrainersWithoutItems(string name, bool isImportantOnly)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        List<Trainer> before = RomProject.Open(path).LoadTrainers();
        (string output, RandomizerResult _) = RunAndSave(path, new RandomizerSettings
        { Seed = 7, TrainerHeldItemsAddPercent = 100, ShouldLimitHeldItemsToImportantTrainers = isImportantOnly }, name + "_items");
        try
        {
            var p = RomProject.Open(output);
            List<Trainer> after = p.LoadTrainers();
            var roles = TrainerRoles.Analyse(p);
            var catalog = PokeDsStudio.Core.Items.ItemCatalog.Load(p);
            List<PokemonPersonal> personal = p.LoadPersonal();
            int given = 0;
            for (int i = 0; i < before.Count; i++)
            {
                Assert.Equal(before[i].Team.Select(m => (m.Species, m.Level, m.Form, m.Moves[0])), after[i].Team.Select(m => (m.Species, m.Level, m.Form, m.Moves[0])));
                if (isImportantOnly && roles.RoleOf(i) != TrainerRole.Important)
                {
                    Assert.Equal(before[i].HasItems, after[i].HasItems);
                }

                for (int k = 0; k < before[i].Team.Count; k++)
                {
                    int old = before[i].Team[k].HeldItem;
                    int now = after[i].Team[k].HeldItem;
                    int sp = after[i].Team[k].Species;
                    if (old != 0)
                    {
                        Assert.Equal(old, now);
                    }

                    if (old != 0 || now == 0)
                    {
                        continue;
                    }

                    given++;
                    Assert.Contains(now, PokeDsStudio.Core.Items.BattleItems.For(catalog, p.Game.Generation, sp, personal[sp].Type1, personal[sp].Type2));
                    Assert.Single(after[i].Team, m => m.HeldItem == now);
                }
            }

            Assert.True(given > (isImportantOnly ? 50 : 500), $"{given} objets");
        }
        finally
        {
            File.Delete(output);
        }
    }

    /// <summary>The BattleItems item numbers do designate the intended items (checked against the English
    /// names).</summary>
    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void BattleItems_MatchTypesAndSpecies(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var catalog = PokeDsStudio.Core.Items.ItemCatalog.Load(p);
        int fire = p.Game.Generation == 4 ? 10 : 9;
        var pika = PokeDsStudio.Core.Items.BattleItems.For(catalog, p.Game.Generation, 25, fire, fire).Select(catalog.Name).ToList();
        Assert.Contains("Light Ball", pika);
        Assert.Contains("Charcoal", pika);
        Assert.Contains("Flame Plate", pika);
        Assert.Contains("Leftovers", pika);
        Assert.DoesNotContain("Mystic Water", pika);
        Assert.DoesNotContain("Flame Orb", pika);
        if (p.Game.Generation == 5)
        {
            Assert.Contains("Fire Gem", pika);
        }
        else
        {
            Assert.Equal(["Draco Plate", "Dragon Fang"], PokeDsStudio.Core.Items.BattleItems.For(catalog, 4, 1, 16, 16).Select(catalog.Name)
                .Except(PokeDsStudio.Core.Items.BattleItems.For(catalog, 4, 1, 9, 9).Select(catalog.Name)).Order());
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void OptionsOff_GiveTheSameRomAsBefore(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        (string a, RandomizerResult _) = RunAndSave(path, s_base, name + "_a");
        (string b, RandomizerResult _) = RunAndSave(path, s_base, name + "_b", shouldSkipNewSteps: true);
        try
        {
            Assert.Equal(RomTestTools.FileHash(b), RomTestTools.FileHash(a));
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void OptionsOn_DoNotChangeEarlierSteps(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        RandomizerSettings on = s_base with { TrainerExtraPokemon = 2, TrainerExtraPokemonImportant = 1, TrainerForceFullyEvolvedLevel = 35 };
        var p1 = RomProject.Open(path);
        new Randomizer().Run(p1, s_base);
        var p2 = RomProject.Open(path);
        new Randomizer().Run(p2, on);
        // Starters, wild encounters and learned moves: identical (the new steps draw after the others).
        Assert.Equal(Starters.Load(p1), Starters.Load(p2));
        Assert.Equal(p1.GetNarc(GameFile.WildEncounters).Files.SelectMany(f => f), p2.GetNarc(GameFile.WildEncounters).Files.SelectMany(f => f));
        Assert.Equal(p1.GetNarc(GameFile.Learnsets).Files.SelectMany(f => f), p2.GetNarc(GameFile.Learnsets).Files.SelectMany(f => f));
        Assert.NotEqual(p1.GetNarc(GameFile.TrainerPokemon).Files.SelectMany(f => f), p2.GetNarc(GameFile.TrainerPokemon).Files.SelectMany(f => f));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void ExtraPokemon_FitTheTeamAndSurviveReload(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var original = RomProject.Open(path);
        List<Trainer> before = original.LoadTrainers();
        var roles = TrainerRoles.Analyse(original);
        RandomizerSettings settings = s_base with { TrainerExtraPokemon = 2, TrainerExtraPokemonImportant = 3 };
        (string output, RandomizerResult result) = RunAndSave(path, settings, name);
        try
        {
            Assert.True(result.Log.Warnings.Count == 0, string.Join(" | ", result.Log.Warnings));
            Assert.Contains("Pokémon supplémentaires des dresseurs", result.Log.ToString());
            var reloaded = RomProject.Open(output);
            Assert.True(NdsRom.Load(output).Header.IsCrcValid);
            List<Trainer> after = reloaded.LoadTrainers();
            Assert.Equal(before.Count, after.Count);
            int species = GameFiles.SpeciesCount(reloaded.Game);
            Narc data = reloaded.GetNarc(GameFile.TrainerData);
            Narc teams = reloaded.GetNarc(GameFile.TrainerPokemon);
            int grown = 0;
            for (int i = 1; i < before.Count; i++)
            {
                Trainer b = before[i];
                Trainer a = after[i];
                // The format read back is consistent: number of Pokémon, identical rewrite.
                Assert.Equal(a.Team.Count, data[i][3]);
                (byte[] d, byte[] t) = a.Write();
                Assert.Equal(data[i], d);
                Assert.Equal(teams[i], t);
                Assert.Equal(b.HasMoves, a.HasMoves);
                Assert.Equal(b.HasItems, a.HasItems);
                Assert.InRange(a.Team.Count, b.Team.Count, Trainer.MaxTeamSize);
                if (b.Team.Count == 0)
                {
                    continue;
                }

                TrainerRole role = roles.RoleOf(i);
                int add = role switch
                {
                    TrainerRole.Partner => 0,
                    TrainerRole.Important => b.Team.Count == 1 ? 0 : 3,
                    _ => 2,
                };
                int max = roles.IsMultiBattle(i) ? Math.Max(3, b.Team.Count) : Trainer.MaxTeamSize;
                Assert.Equal(Math.Min(max, b.Team.Count + add), a.Team.Count);
                if (a.Team.Count > b.Team.Count)
                {
                    grown++;
                }
                // The newcomers (inserted before the last one): valid species, level within the team's range.
                int added = a.Team.Count - b.Team.Count;
                var kept = a.Team.Take(b.Team.Count - 1).Append(a.Team[^1]).ToList();
                var fresh = a.Team.Skip(b.Team.Count - 1).Take(added).ToList();
                foreach (TrainerPokemon p in fresh)
                {
                    Assert.InRange(p.Species, 1, species);
                    Assert.InRange(p.Level, kept.Min(k => k.Level), kept.Max(k => k.Level));
                    Assert.Equal(0, p.HeldItem);
                    if (a.HasMoves)
                    {
                        Assert.Contains(p.Moves, m => m != 0);
                    }
                }
                // The last Pokémon stays the last one (rival's ace or starter): same level (+20%).
                Assert.Equal(Math.Clamp((int)Math.Round(b.Team[^1].Level * 120 / 100.0), 1, 100), a.Team[^1].Level);
            }

            Assert.True(grown > 300, $"Only {grown} teams extended.");
            Assert.Equal(Math.Min(6, before[FirstLeader(name)].Team.Count + 3), after[FirstLeader(name)].Team.Count);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("black")]
    public void SameSeed_SameResult(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        RandomizerSettings settings = s_base with
        {
            TrainerExtraPokemon = 1,
            TrainerExtraPokemonImportant = 2,
            TrainerForceFullyEvolvedLevel = 30,
            HasTrainerDoubleBattles = true,
            ShouldRandomizeTrainerNames = true,
            ShouldRandomizeTrainerClassNames = true,
        };
        (string a, RandomizerResult ra) = RunAndSave(path, settings, name + "_1");
        (string b, RandomizerResult rb) = RunAndSave(path, settings, name + "_2");
        try
        {
            Assert.Equal(ra.Log.ToString(), rb.Log.ToString());
            Assert.Equal(RomTestTools.FileHash(a), RomTestTools.FileHash(b));
            (string c, RandomizerResult _) = RunAndSave(path, settings with { Seed = settings.Seed + 1 }, name + "_3");
            try
            {
                Assert.NotEqual(RomTestTools.FileHash(a), RomTestTools.FileHash(c));
            }
            finally
            {
                File.Delete(c);
            }
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Theory]
    [InlineData("diamond", 30)]
    [InlineData("soulsilver", 25)]
    [InlineData("white", 40)]
    [InlineData("black2", 35)]
    public void ForceFullyEvolved_FromLevel(string name, int level)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var settings = new RandomizerSettings { Seed = 5, TrainerForceFullyEvolvedLevel = level };
        (string output, RandomizerResult result) = RunAndSave(path, settings, name);
        try
        {
            Assert.True(result.Log.Warnings.Count == 0, string.Join(" | ", result.Log.Warnings));
            List<Trainer> original = RomProject.Open(path).LoadTrainers();
            var reloaded = RomProject.Open(output);
            var evolvesInto = reloaded.LoadEvolutions()
                .ToDictionary(e => e.Index, e => e.Evolutions.Where(v => v.MethodCode != 0 && v.Target > 0).ToList());
            List<Trainer> after = reloaded.LoadTrainers();
            int evolved = 0;
            for (int i = 0; i < after.Count; i++)
            {
                for (int k = 0; k < after[i].Team.Count; k++)
                {
                    TrainerPokemon mon = after[i].Team[k];
                    TrainerPokemon orig = original[i].Team[k];
                    Assert.Equal(orig.Level, mon.Level);
                    if (mon.Level >= level)
                    {
                        Assert.True(!evolvesInto.TryGetValue(mon.Species, out List<Evolution>? evos) || evos.Count == 0,
                            $"#{i} : {reloaded.PokemonNames[mon.Species]} Lv. {mon.Level} can still evolve");
                    }
                    else
                    {
                        Assert.Equal(orig.Species, mon.Species);
                    }

                    if (mon.Species != orig.Species)
                    {
                        evolved++;
                    }
                }
            }

            Assert.True(evolved > 20, $"Only {evolved} Pokémon evolved.");
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void DoubleBattles_ConvertTrainersAndPatchCode(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var source = RomProject.Open(path);
        List<Trainer> before = source.LoadTrainers();
        var roles = TrainerRoles.Analyse(source);
        var settings = new RandomizerSettings { Seed = 9, TrainerExtraPokemon = 1, HasTrainerDoubleBattles = true };
        (string output, RandomizerResult result) = RunAndSave(path, settings, name);
        try
        {
            Assert.True(result.Log.Warnings.Count == 0, string.Join(" | ", result.Log.Warnings));
            var reloaded = RomProject.Open(output);
            List<Trainer> after = reloaded.LoadTrainers();
            Narc data = reloaded.GetNarc(GameFile.TrainerData);
            int converted = 0;
            for (int i = 1; i < after.Count; i++)
            {
                Trainer a = after[i];
                Trainer b = before[i];
                if (b.BattleType != BattleType.Single)
                {
                    Assert.Equal(b.BattleType, a.BattleType);
                    if (reloaded.Game.Generation == 4)
                    {
                        Assert.Equal(2, data[i][16]); // original pairs: value 2 kept
                    }

                    continue;
                }

                bool isExpected = a.Team.Count >= 2 && roles.RoleOf(i) != TrainerRole.Partner && !roles.IsAlwaysMultiBattle(i);
                Assert.Equal(isExpected ? BattleType.Double : BattleType.Single, a.BattleType);
                if (!isExpected)
                {
                    continue;
                }

                converted++;
                if (reloaded.Game.Generation == 4)
                {
                    Assert.Equal(DoubleBattles.Gen4ConvertedFlag, data[i][16]);
                }
                else
                {
                    Assert.Equal(b.AiFlags | DoubleBattles.Gen5DoubleAiFlag, a.AiFlags);
                }
            }

            Assert.True(converted > 300, $"Seulement {converted} dresseurs convertis.");
            // Ordinary trainers with a single Pokémon received a 2nd one, so they fight in a double battle.
            Assert.Equal(BattleType.Double, after[FirstLeader(name)].BattleType);

            // The tweaked code is recognized (ROM already tweaked): a 2nd preparation changes nothing.
            byte[] arm9 = (byte[])reloaded.Rom.Arm9.Clone();
            Assert.Null(DoubleBattles.PrepareCode(reloaded, new HashSet<int>()));
            Assert.Equal(arm9, reloaded.Rom.Arm9);
            // The original ROM is not tweaked yet, but it is prepared without error.
            Assert.Null(DoubleBattles.PrepareCode(RomProject.Open(path), new HashSet<int>()));
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Names_AreShuffledFromTheRomOwnNames(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var source = RomProject.Open(path);
        List<Trainer> trainers = source.LoadTrainers();
        var roles = TrainerRoles.Analyse(source);
        var names = source.TrainerNames().Lines.ToList();
        var classNames = source.TrainerClassNames().ToList();
        var settings = new RandomizerSettings { Seed = 77, ShouldRandomizeTrainerNames = true, ShouldRandomizeTrainerClassNames = true };
        (string output, RandomizerResult result) = RunAndSave(path, settings, name);
        try
        {
            Assert.True(result.Log.Warnings.Count == 0, string.Join(" | ", result.Log.Warnings));
            var reloaded = RomProject.Open(output);
            List<string> newNames = reloaded.TrainerNames().Lines;
            IReadOnlyList<string> newClasses = reloaded.TrainerClassNames();
            Assert.Equal(names.Count, newNames.Count);
            Assert.Equal(classNames.Count, newClasses.Count);
            // Only names from the ROM, with the same maximum length, and the important ones did not change.
            var known = names.Select(n => n.Trim()).ToHashSet();
            int changed = 0;
            for (int i = 1; i < names.Count; i++)
            {
                Assert.Contains(newNames[i].Trim(), known);
                if (roles.RoleOf(i) != TrainerRole.Regular)
                {
                    Assert.Equal(names[i], newNames[i]);
                }
                else if (newNames[i] != names[i])
                {
                    changed++;
                }

                Assert.Equal(names[i].Contains('&'), newNames[i].Contains('&'));
            }

            Assert.True(changed > 200, $"Only {changed} names changed.");
            // The same name becomes the same other name everywhere.
            foreach (IGrouping<string, int> group in Enumerable.Range(1, names.Count - 1).Where(i => roles.RoleOf(i) == TrainerRole.Regular).GroupBy(i => names[i].Trim()))
            {
                Assert.Single(group.Select(i => newNames[i]).Distinct());
            }

            Assert.Equal(names[FirstLeader(name)], newNames[FirstLeader(name)]);
            Assert.Equal(classNames[trainers[FirstLeader(name)].Class], newClasses[trainers[FirstLeader(name)].Class]);
            Assert.Equal(classNames[0], newClasses[0]);
            Assert.All(newClasses, c => Assert.Contains(c, classNames));
            Assert.True(Enumerable.Range(0, classNames.Count).Count(i => classNames[i] != newClasses[i]) > 20);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Roles_FindLeadersAndRivals(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var roles = TrainerRoles.Analyse(project);
        List<Trainer> trainers = project.LoadTrainers();
        IReadOnlyList<string> classes = project.TrainerClassNames();
        Assert.Equal(TrainerRole.Important, roles.RoleOf(FirstLeader(name)));
        // All the "Leader", "Elite Four" and "Champion" classes (English ROMs) are important.
        foreach (Trainer t in trainers.Where(t => t.Index > 0 && t.Team.Count > 0))
        {
            string cls = classes[t.Class];
            if (cls is "Leader" or "Elite Four" or "Champion")
            {
                Assert.Equal(TrainerRole.Important, roles.RoleOf(t.Index));
            }

            if (cls is "Youngster" or "Lass" or "Hiker")
            {
                Assert.Equal(TrainerRole.Regular, roles.RoleOf(t.Index));
            }
        }

        foreach (int rival in RivalBattles.Find(project).SelectMany(g => g.Trainers))
        {
            Assert.NotEqual(TrainerRole.Regular, roles.RoleOf(rival)); // rival, or partner assistant (Gen 4)
        }
    }
}
