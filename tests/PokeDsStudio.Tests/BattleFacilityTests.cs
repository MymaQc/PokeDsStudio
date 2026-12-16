using PokeDsStudio.Core;
using PokeDsStudio.Core.Facilities;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

public class BattleFacilityTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    // rom, trainers, sets, species of set 1, item of set 1, nature of set 1, EVs of set 1
    [InlineData("diamond", 307, 951, 1, 213, 3, 0x03)]
    [InlineData("pearl", 307, 951, 1, 213, 3, 0x03)]
    [InlineData("heartgold", 315, 951, 1, 213, 15, 0x30)]
    [InlineData("soulsilver", 315, 951, 1, 213, 15, 0x30)]
    [InlineData("black", 315, 1000, 504, 149, 13, 0x0A)]
    [InlineData("white", 315, 1000, 504, 149, 13, 0x0A)]
    [InlineData("black2", 315, 1000, 504, 149, 13, 0x0A)]
    public void ReadsKnownData_AndRoundTrips(string rom, int trainers, int sets, int species, int item, int nature, int evs)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        BattleFacility data = BattleFacility.Load(p)!;
        Assert.Equal(trainers, data.Trainers.Count);
        Assert.Equal(sets, data.Pokemon.Count);
        Assert.True(data.Pokemon[0].IsEmpty);
        BattleFacility.FacilityPokemon first = data.Pokemon[1];
        Assert.Equal((species, item, nature, evs, 0), (first.Species, first.Item, first.Nature, first.EvFlags, first.Form));

        int speciesCount = GameFiles.SpeciesCount(p.Game);
        foreach (BattleFacility.FacilityPokemon mon in data.Pokemon.Skip(1).Where(m => !m.IsEmpty))
        {
            Assert.InRange(mon.Species, 1, speciesCount);
            Assert.InRange(mon.Nature, 0, 24);
            Assert.InRange(mon.Item, 0, p.ItemNames.Count - 1);
            Assert.All(mon.Moves, m => Assert.InRange(m, 0, p.MoveNames.Count - 1));
            Assert.True(mon.Moves[0] > 0);
        }
        // Every trainer (except Gen 5's dummy trainer 0) has a name and a valid class.
        List<string> classes = p.GetText(p.TextBanks.TrainerClasses).Lines;
        foreach (BattleFacility.FacilityTrainer t in data.Trainers.Where(t => p.Game.Generation == 4 || t.Index > 0))
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Name), $"dresseur {t.Index} sans nom");
            Assert.InRange(t.Class, 0, classes.Count - 1);
        }
        // Last trainer: Battle Tower → Darach (HGSS) / Palmer (DP); Subway → Ingo/Emmet (class "Subway Boss").
        Assert.InRange(data.Trainers[^1].PokemonIndices.Count, 2, 6);

        byte[] pokemonBefore = p.Rom.GetFile(p.Paths[GameFile.FacilityPokemon]);
        byte[] trainersBefore = p.Rom.GetFile(p.Paths[GameFile.FacilityTrainers]);
        // Forced rewrite of every set: byte for byte identical.
        Narc narc = p.GetNarc(GameFile.FacilityPokemon);
        foreach (BattleFacility.FacilityPokemon mon in data.Pokemon)
        {
            Assert.Equal(narc[mon.Index], mon.Write());
        }

        data.Save(p);
        p.MarkDirty(GameFile.FacilityPokemon);
        p.Flush();
        Assert.Equal(pokemonBefore, p.Rom.GetFile(p.Paths[GameFile.FacilityPokemon]));
        Assert.Equal(trainersBefore, p.Rom.GetFile(p.Paths[GameFile.FacilityTrainers]));
    }

    [Fact]
    public void Black2_ReadsAndWritesTowerAndWorldTournament()
    {
        if (Rom("black2") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<BattleFacility> all = BattleFacility.LoadAll(p);
        Assert.Equal(["Métro de Combat", "Tour Noire", "PWT · Tournoi de Port Yoneuve", "PWT · Champions, équipes 1", "PWT · Champions, équipes 2, et Maîtres"],
            all.Select(f => f.Source.Name));
        Assert.Equal((660, "Allen"), (all[1].Trainers.Count - 1, all[1].Trainers[1].Name));
        string Team(int facility, int trainer)
        {
            return string.Join(" ", all[facility].Trainers[trainer].PokemonIndices.Select(i => all[facility].Pokemon[i].Species));
        }

        Assert.Equal(("Cheren", "508 335 573 428 351 626"), (all[3].Trainers[1].Name, Team(3, 1))); // Stoutland, Zangoose…
        Assert.Equal(("Brock", "95 76 141 248 142 464"), (all[4].Trainers[21].Name, Team(4, 21)));
        Assert.Equal("Red", all[4].Trainers[54].Name);
        Assert.Equal([3, 6, 9, 25, 131, 143], all[4].Trainers[54].PokemonIndices.Select(i => all[4].Pokemon[i].Species).Order());
        // Rewrite without changes: identical files.
        var before = all.Select(f => p.Rom.GetFile(f.Source.PokemonPath).ToArray()).ToList();
        foreach (BattleFacility f in all)
        {
            f.Save(p);
        }

        p.Flush();
        Assert.All(all.Zip(before), x => Assert.Equal(x.Second, p.Rom.GetFile(x.First.Source.PokemonPath).ToArray()));

        // A Wash Rotom becomes Mew: the form disappears, nothing else changes.
        BattleFacility.FacilityPokemon rotom = all[4].Pokemon.First(m => m.Species == 479 && m.Write()[14] != 0);
        rotom.Species = 151;
        all[4].Pokemon[all[4].Trainers[21].PokemonIndices[0]].Species = 150;
        all[4].Save(p);
        p.Flush();
        var q = RomProject.FromRom(path, RomTestTools.Reload(p.Rom));
        List<BattleFacility> after = BattleFacility.LoadAll(q);
        Assert.Equal((151, 0), (after[4].Pokemon[rotom.Index].Species, after[4].Pokemon[rotom.Index].Write()[14]));
        var changes = Core.Projects.RomDiff.Compare(RomProject.Open(path), q).SelectMany(g => g.Entries).ToList();
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.StartsWith("PWT · Champions, équipes 2", c.Title));
    }

    [Fact]
    public void Gen5_TrainerNamesAreShiftedByOne()
    {
        if (Rom("black") is not { } path)
        {
            return;
        }

        BattleFacility data = BattleFacility.Load(RomProject.Open(path))!;
        Assert.Equal("", data.Trainers[0].Name);
        // The two Subway Bosses each have their own class (88 and 102): with the one-line offset,
        // each class still carries the same name, and the two names differ.
        var boss88 = data.Trainers.Where(t => t.Class == 88).Select(t => t.Name).Distinct().ToList();
        var boss102 = data.Trainers.Where(t => t.Class == 102).Select(t => t.Name).Distinct().ToList();
        Assert.Single(boss88);
        Assert.Single(boss102);
        Assert.NotEqual(boss88[0], boss102[0]);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Randomized_SetsAreLegal_AndCompared(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        BattleFacility original = BattleFacility.Load(p)!;
        RandomizerResult result = new Randomizer().Run(p, new RandomizerSettings
        {
            Seed = 99,
            ShouldRandomizeFacilityPokemon = true,
            Movesets = MovesetsMode.Random,
            TmCompatibility = TmCompatibilityMode.Random,
        });
        string tmp = Path.Combine(Path.GetTempPath(), $"facility-{Guid.NewGuid():N}.nds");
        try
        {
            p.Save(tmp);
            var saved = RomProject.Open(tmp);
            BattleFacility after = BattleFacility.Load(saved)!;
            var learnsets = saved.LoadLearnsets().GroupBy(l => l.Index).ToDictionary(g => g.Key, g => g.First());
            List<PokemonPersonal> personal = saved.LoadPersonal();
            ushort[] machines = saved.LoadMachines()!.Moves;
            var originalItems = original.Pokemon.Select(m => m.Item).Where(i => i > 0).ToHashSet();
            bool hadLegendaries = original.Pokemon.Any(m => RandomizerContext.IsLegendary(m.Species));
            int changed = 0;
            for (int i = 1; i < original.Pokemon.Count; i++)
            {
                (BattleFacility.FacilityPokemon o, BattleFacility.FacilityPokemon n) = (original.Pokemon[i], after.Pokemon[i]);
                if (o.IsEmpty)
                {
                    continue;
                }

                if (n.Species != o.Species)
                {
                    changed++;
                }

                Assert.Equal(0, n.Form);
                Assert.Equal(o.Nature, n.Nature);
                Assert.Equal(o.EvFlags, n.EvFlags);
                Assert.True(hadLegendaries || !RandomizerContext.IsLegendary(n.Species));
                Assert.True(o.Item == 0 ? n.Item == 0 : originalItems.Contains(n.Item), $"objet {n.Item}");
                var legal = learnsets[n.Species].Entries.Select(e => e.Move)
                    .Concat(machines.Where((m, k) => personal[n.Species].TmCompatibility[k]).Select(m => (int)m))
                    .ToHashSet();
                var moves = n.Moves.Where(m => m > 0).ToList();
                Assert.NotEmpty(moves);
                Assert.Equal(moves.Count, moves.Distinct().Count());
                Assert.All(moves, m => Assert.True(legal.Contains(m), $"set {i}: illegal move {m} for {n.Species}"));
            }

            Assert.True(changed > original.Pokemon.Count * 9 / 10, $"{changed} sets changed");
            // Short lists (bosses): distinct species and items, as in the original.
            foreach (BattleFacility.FacilityTrainer t in after.Trainers.Where(t => t.PokemonIndices.Count is >= 2 and <= 6))
            {
                var team = t.PokemonIndices.Distinct().Select(k => after.Pokemon[k]).Where(m => !m.IsEmpty).ToList();
                Assert.Equal(team.Count, team.Select(m => m.Species).Distinct().Count());
                Assert.Equal(team.Count(m => m.Item > 0), team.Where(m => m.Item > 0).Select(m => m.Item).Distinct().Count());
            }

            Assert.Contains("## Installations de combat", result.Log.ToString());
            Assert.Contains("#1 ", result.Log.ToString());

            List<DiffGroup> groups = RomDiff.Compare(RomProject.Open(path), RomProject.Open(tmp));
            DiffGroup facility = Assert.Single(groups, g => g.Name == "Installations de combat");
            Assert.Equal(changed, facility.Entries.Count(e => e.Title.StartsWith(after.Source.Name) && e.Changes.Any(c => c.StartsWith("Espèce"))));
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    [Fact]
    public void Monotype_IsRespected()
    {
        if (Rom("black2") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 5, ShouldRandomizeFacilityPokemon = true, MonotypeType = 10 });
        p.Flush();
        List<PokemonPersonal> personal = p.LoadPersonal();
        BattleFacility data = BattleFacility.Load(p)!;
        Assert.All(data.Pokemon.Where(m => !m.IsEmpty),
            m => Assert.True(personal[m.Species].Type1 == 10 || personal[m.Species].Type2 == 10, $"species {m.Species}"));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void TooFewChoices_AreReported(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.All(BattleFacility.LoadAll(p), f => Assert.Empty(f.TrainersWithTooFewChoices()));

        BattleFacility data = BattleFacility.Load(p)!;
        BattleFacility.FacilityTrainer trainer = data.Trainers.Last(t => t.PokemonIndices.Select(i => data.Pokemon[i].Species).Distinct().Count() > 3);
        foreach (int i in trainer.PokemonIndices)
        {
            data.Pokemon[i].Species = 133;
        }

        Assert.Contains(trainer, data.TrainersWithTooFewChoices());

        // The randomizer never creates this situation.
        new Randomizer().Run(p, new RandomizerSettings { Seed = 7, ShouldRandomizeFacilityPokemon = true });
        foreach (BattleFacility original in BattleFacility.LoadAll(RomProject.Open(path)))
        {
            BattleFacility now = BattleFacility.LoadAll(p).Single(f => f.Source.Name == original.Source.Name);
            for (int i = 0; i < original.Pokemon.Count; i++)
            {
                original.Pokemon[i].Species = now.Pokemon[i].Species;
                original.Pokemon[i].Item = now.Pokemon[i].Item;
            }

            Assert.Empty(original.TrainersWithTooFewChoices());
        }
    }

    private static string Hash(RomProject p)
    {
        p.Flush();
        return Convert.ToHexString(p.Rom.ContentHash());
    }

    /// <summary>
    /// Option disabled: the battle facilities file is not touched, and enabling the option changes nothing else
    /// (the step is the last one: existing seeds give the same ROM, checked by SHA-256 fingerprint).
    /// </summary>
    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Off_RomIdentical_On_OnlyFacilityFileChanges(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var settings = new RandomizerSettings
        {
            Seed = 1234,
            WildPokemon = WildPokemonMode.Random,
            TrainerPokemon = TrainerPokemonMode.Random,
            Movesets = MovesetsMode.Random,
            ShouldRandomizeHiddenGrottoes = true,
        };
        var off = RomProject.Open(path);
        new Randomizer().Run(off, settings);
        string offHash = Hash(off);
        string facilityPath = off.Paths[GameFile.FacilityPokemon];
        Assert.Equal(RomProject.Open(path).Rom.GetFile(facilityPath), off.Rom.GetFile(facilityPath));

        var offAgain = RomProject.Open(path);
        new Randomizer().Run(offAgain, settings with { ShouldFacilitiesKeepSimilarStrength = true });
        Assert.Equal(offHash, Hash(offAgain));

        var on = RomProject.Open(path);
        new Randomizer().Run(on, settings with { ShouldRandomizeFacilityPokemon = true });
        on.Flush();
        Assert.NotEqual(off.Rom.GetFile(facilityPath), on.Rom.GetFile(facilityPath));
        foreach (BattleFacility f in BattleFacility.LoadAll(off))
        {
            on.Rom.SetFile(f.Source.PokemonPath, off.Rom.GetFile(f.Source.PokemonPath));
        }

        Assert.Equal(offHash, Convert.ToHexString(on.Rom.ContentHash()));
    }
}
