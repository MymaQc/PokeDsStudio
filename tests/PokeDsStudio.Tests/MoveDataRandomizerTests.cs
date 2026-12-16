using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>Randomization and update of moves and stats, on the real ROMs.</summary>
public class MoveDataRandomizerTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RandomizerSettings AllMoveOptions(long seed)
    {
        return new()
        {
            Seed = seed,
            ShouldRandomizeMovePower = true,
            ShouldRandomizeMoveAccuracy = true,
            ShouldRandomizeMovePP = true,
            ShouldRandomizeMoveTypes = true,
            ShouldRandomizeMoveCategories = true,
        };
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void RandomMoveData_StaysInBoundsAndKeepsSpecialMoves(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<MoveData> before = p.LoadMoves();
        new Randomizer().Run(p, AllMoveOptions(77));
        List<MoveData> after = p.LoadMoves();
        bool isGen4 = p.Game.Generation == 4;
        List<int> validTypes = isGen4 ? Enumerable.Range(0, 18).Where(t => t != 9).ToList() : Enumerable.Range(0, 17).ToList();
        int count = Math.Min(p.MoveNames.Count - 1, isGen4 ? 467 : 559);

        int powerChanged = 0;
        int typeChanged = 0;
        int categoryChanged = 0;
        for (int i = 1; i <= count; i++)
        {
            (MoveData o, MoveData n) = (before[i], after[i]);
            Assert.Contains((int)n.Type, validTypes);
            Assert.InRange(n.PP, 1, 40);
            Assert.Equal(o.Category == MoveCategory.Status, n.Category == MoveCategory.Status);
            if (o.Power != n.Power)
            {
                powerChanged++;
                Assert.InRange(n.Power, 10, 150);
            }

            if (o.Type != n.Type)
            {
                typeChanged++;
            }

            if (o.Category != n.Category)
            {
                categoryChanged++;
            }

            bool isSureHit = isGen4 ? o.Accuracy == 0 : o.Accuracy > 100;
            if (isSureHit)
            {
                Assert.Equal(o.Accuracy, n.Accuracy);
            }
            else
            {
                Assert.InRange(n.Accuracy, i is 12 or 32 or 90 or 329 ? 1 : 50, 100);
            }
        }
        // Struggle, Seismic Toss (69), Dragon Rage (82), OHKO moves: unchanged where it matters.
        Assert.Equal(before[165].Write(), after[165].Write());
        Assert.Equal(before[69].Power, after[69].Power);
        Assert.Equal(before[82].Power, after[82].Power);
        Assert.Equal(before[12].Accuracy, after[12].Accuracy);
        Assert.True(powerChanged > count / 3, $"{powerChanged} powers changed");
        Assert.True(typeChanged > count / 2, $"{typeChanged} types changed");
        Assert.True(categoryChanged > 50, $"{categoryChanged} categories changed");
        // Multi-hit moves scaled proportionally (Double Kick: 2 hits).
        Assert.InRange(after[24].Power, 10, 75);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void RandomMoveData_IsDeterministic_AndRoundTrips(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var a = RomProject.Open(path);
        var b = RomProject.Open(path);
        new Randomizer().Run(a, AllMoveOptions(5));
        new Randomizer().Run(b, AllMoveOptions(5));
        Assert.Equal(a.LoadMoves().Select(m => Convert.ToHexString(m.Write())), b.LoadMoves().Select(m => Convert.ToHexString(m.Write())));

        string output = Path.Combine(Path.GetTempPath(), $"pokeds-movedata-{rom}.nds");
        try
        {
            a.Save(output);
            var reloaded = RomProject.Open(output);
            Assert.Equal(a.LoadMoves().Select(m => Convert.ToHexString(m.Write())), reloaded.LoadMoves().Select(m => Convert.ToHexString(m.Write())));
        }
        finally
        {
            File.Delete(output);
        }
    }

    /// <summary>Move options have their own generator: the rest of the randomization does not move.</summary>
    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void MoveDataOptions_DoNotShiftOtherSteps(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var baseSettings = new RandomizerSettings
        {
            Seed = 4242,
            WildPokemon = WildPokemonMode.AreaOneToOne,
            TrainerPokemon = TrainerPokemonMode.Random,
            BaseStats = BaseStatsMode.Shuffle,
        };
        var a = RomProject.Open(path);
        var b = RomProject.Open(path);
        new Randomizer().Run(a, baseSettings);
        new Randomizer().Run(b, baseSettings with { ShouldRandomizeMovePower = true, ShouldRandomizeMoveTypes = true, ShouldRandomizeMovePP = true });
        Assert.Equal(a.LoadPersonal().Select(x => string.Join('/', x.BaseStats)), b.LoadPersonal().Select(x => string.Join('/', x.BaseStats)));
        Assert.Equal(a.LoadTrainers().SelectMany(t => t.Team).Select(m => m.Species), b.LoadTrainers().SelectMany(t => t.Team).Select(m => m.Species));
    }

    private static string Letters(string s)
    {
        return new string(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
    }

    /// <summary>Each number in the update table designates the named move / species (English names from
    /// Black).</summary>
    [Fact]
    public void ModernData_IdsMatchEnglishNames()
    {
        if (Rom("black") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.All(ModernData.MoveChanges, c => Assert.Equal(Letters(c.EnglishName), Letters(p.MoveNames[c.Move])));
        Assert.All(ModernData.StatChanges, c => Assert.Equal(Letters(c.EnglishName), Letters(p.PokemonNames[c.Species])));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void UpdateToGen6_AppliesOfficialChanges(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        bool isGen4 = p.Game.Generation == 4;
        Assert.Equal(95, p.LoadMoves()[85].Power);   // Thunderbolt before
        Assert.Equal(30, p.LoadPersonal()[25].BaseStats[2]); // Pikachu's Defense before
        RandomizerResult result = new Randomizer().Run(p, new RandomizerSettings { Seed = 1, UpdateMovesGeneration = 6, UpdateBaseStatsGeneration = 6 });

        List<MoveData> moves = p.LoadMoves();
        Assert.Equal(90, moves[85].Power);           // Thunderbolt 95 → 90
        Assert.Equal(110, moves[126].Power);         // Fire Blast 120 → 110
        Assert.Equal(50, moves[33].Power);           // Tackle: 50 (Gen 5 value, before the Gen 7 reduction)
        Assert.Equal(isGen4 ? 0 : 101, moves[18].Accuracy); // Gust no longer misses
        Assert.Equal(7, moves[174].Type);            // Curse: Ghost
        PokemonPersonal pikachu = p.LoadPersonal()[25];
        Assert.Equal(40, pikachu.BaseStats[2]);
        Assert.Equal(50, pikachu.BaseStats[5]);
        if (!isGen4)
        {
            Assert.Equal(110, p.LoadPersonal()[508].BaseStats[1]); // Herdier (Gen 5)
        }

        Assert.Contains("mises aux valeurs de la 6e génération", result.Log.ToString());
    }

    [Fact]
    public void UpdateToGen9_IsCumulative()
    {
        if (Rom("heartgold") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, UpdateMovesGeneration = 9, UpdateBaseStatsGeneration = 9 });
        List<MoveData> moves = p.LoadMoves();
        Assert.Equal(40, moves[33].Power);   // Tackle: 35 → 50 (Gen 5) → 40 (Gen 7)
        Assert.Equal(50, moves[229].Power);  // Rapid Spin (Gen 8)
        Assert.Equal(5, moves[105].PP);      // Recover (Gen 9)
        Assert.Equal(40, moves[210].Power);  // Fury Cutter: 10 → 20 → 40
        List<PokemonPersonal> personal = p.LoadPersonal();
        Assert.Equal(150, personal[101].BaseStats[3]); // Electrode, Speed (Gen 7)
        Assert.Equal(110, personal[488].BaseStats[2]); // Cresselia (Gen 9)
    }
}
