using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>Trainer format: tests on synthetic data (always active).</summary>
public class TrainerTests
{
    private static GameInfo Game(string code)
    {
        return GameDetector.Detect(code)!;
    }

    private static readonly GameInfo s_diamond = Game("ADAE");
    private static readonly GameInfo s_heartGold = Game("IPKE");
    private static readonly GameInfo s_black = Game("IRBO");

    private static void AssertRoundTrip(GameInfo game, byte[] data, byte[] team)
    {
        var t = Trainer.Read(game, 1, data, team);
        (byte[] d, byte[] tm) = t.Write();
        Assert.Equal(data, d);
        Assert.Equal(team, tm);
    }

    [Fact]
    public void Gen4DiamondPearlParsesAndRoundTrips()
    {
        // Moves + held items, class 5, 2 Pokémon, items 17/17, AI 7, double battle.
        byte[] data = [3, 5, 0, 2, 17, 0, 17, 0, 0, 0, 0, 0, 7, 0, 0, 0, 2, 0, 0, 0];
        byte[] team =
        [
            // difficulty, gender, level u16, species u16 (form 1 << 10), item, 4 moves
            50, 0, 12, 0, 74, 4, 0, 0, 33, 0, 111, 0, 0, 0, 0, 0,
            255, 0, 14, 0, 152, 1, 234, 0, 1, 0, 2, 0, 3, 0, 4, 0,
        ];
        var t = Trainer.Read(s_diamond, 1, data, team);
        Assert.True(t.HasMoves);
        Assert.True(t.HasItems);
        Assert.Equal(5, t.Class);
        Assert.Equal(BattleType.Double, t.BattleType);
        Assert.Equal(7u, t.AiFlags);
        Assert.Equal(2, t.Team.Count);
        Assert.Equal(74, t.Team[0].Species);
        Assert.Equal(1, t.Team[0].Form);
        Assert.Equal(12, t.Team[0].Level);
        Assert.Equal(33, t.Team[0].Moves[0]);
        Assert.Equal(408, t.Team[1].Species);
        Assert.Equal(234, t.Team[1].HeldItem);
        Assert.Equal(31, t.Team[1].Ivs);
        AssertRoundTrip(s_diamond, data, team);
    }

    [Fact]
    public void Gen4SealFieldAndPaddingAreKept()
    {
        // HGSS: seal u16 after each Pokémon; 1 Pokémon of 8 bytes + non-zero padding preserved.
        byte[] data = [0, 9, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0];
        byte[] team = [0, 0, 9, 0, 16, 0, 0x34, 0x12];
        var t = Trainer.Read(s_heartGold, 1, data, team);
        Assert.Equal(0x1234, t.Team[0].Extra);
        Assert.Equal(16, t.Team[0].Species);
        AssertRoundTrip(s_heartGold, data, team);

        // Diamond: 6 bytes per Pokémon, file padded to 8 (original padding preserved).
        byte[] dpData = [0, 9, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0];
        byte[] dpTeam = [0, 0, 9, 0, 16, 0, 0xAA, 0xBB];
        AssertRoundTrip(s_diamond, dpData, dpTeam);
    }

    [Fact]
    public void Gen5ParsesAndRoundTrips()
    {
        // Moves, class 10, triple battle, 1 Pokémon, heal, money 12, gift item 50.
        byte[] data = [1, 10, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 0, 0, 1, 12, 50, 0];
        byte[] team = [30, 0x10, 14, 0, 0xFA, 0x01, 1, 0, 33, 0, 44, 0, 55, 0, 66, 0];
        var t = Trainer.Read(s_black, 1, data, team);
        Assert.Equal(BattleType.Triple, t.BattleType);
        Assert.Equal(1, t.Healer);
        Assert.Equal(12, t.Money);
        Assert.Equal(50, t.PrizeItem);
        Assert.Equal(506, t.Team[0].Species);
        Assert.Equal(1, t.Team[0].Form);
        Assert.Equal(14, t.Team[0].Level);
        Assert.Equal([33, 44, 55, 66], t.Team[0].Moves);
        AssertRoundTrip(s_black, data, team);
    }

    [Theory]
    [InlineData("ADAE")]
    [InlineData("IPKE")]
    [InlineData("IRBO")]
    public void EnablingMovesAndGrowingTeamRewritesLayout(string code)
    {
        GameInfo game = Game(code);
        byte[] data = [0, 3, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        int entry = game.Generation == 4 ? (game.Family == GameFamily.DiamondPearl ? 6 : 8) : 8;
        byte[] team = new byte[entry + (game.Generation == 4 ? (4 - entry % 4) % 4 : 0)];
        team[2] = 5;
        team[4] = 25;
        var t = Trainer.Read(game, 1, data, team);

        t.HasMoves = true;
        t.HasItems = true;
        t.Team[0].Moves[0] = 85;
        t.Team[0].HeldItem = 213;
        t.Team.Add(new TrainerPokemon { Species = 26, Level = 30, Difficulty = 255, Moves = { [0] = 87, [3] = 9 } });
        (byte[] d, byte[] tm) = t.Write();

        Assert.Equal(3, d[0] & 3);
        Assert.Equal(2, d[3]);
        int size = entry + 10;
        Assert.Equal(2 * size + (game.Generation == 4 ? (4 - 2 * size % 4) % 4 : 0), tm.Length);

        var back = Trainer.Read(game, 1, d, tm);
        Assert.True(back.HasMoves);
        Assert.Equal(2, back.Team.Count);
        Assert.Equal(25, back.Team[0].Species);
        Assert.Equal(85, back.Team[0].Moves[0]);
        Assert.Equal(213, back.Team[0].HeldItem);
        Assert.Equal(26, back.Team[1].Species);
        Assert.Equal(30, back.Team[1].Level);
        Assert.Equal([87, 0, 0, 9], back.Team[1].Moves);

        // Back to the original state: same bytes as at the start.
        back.HasMoves = back.HasItems = false;
        back.Team.RemoveAt(1);
        back.Team[0].Moves[0] = 0;
        back.Team[0].HeldItem = 0;
        (byte[] d2, byte[] tm2) = back.Write();
        Assert.Equal(data, d2);
        Assert.Equal(team, tm2);
    }

    [Fact]
    public void MoreThanSixPokemonIsRejected()
    {
        byte[] data = [0, 3, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var t = Trainer.Read(s_black, 1, data, new byte[8]);
        for (int i = 0; i < 6; i++)
        {
            t.Team.Add(new TrainerPokemon { Species = 1 });
        }

        Assert.Throws<InvalidOperationException>(() => t.Write());
    }
}

/// <summary>Trainers on real ROMs (active only with POKEDS_ROM_DIR, see <see cref="RealRomTests"/>).</summary>
public class RealRomTrainerTests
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

    /// <summary>ROM, trainer number and species of <see cref="Leaders"/>.</summary>
    public static TheoryData<string, int, int[]> LeaderTeams
    {
        get
        {
            var teams = new TheoryData<string, int, int[]>();
            foreach (object[] leader in Leaders)
            {
                teams.Add((string)leader[0], (int)leader[1], (int[])leader[3]);
            }

            return teams;
        }
    }

    public static TheoryData<string, int, string, int[], int[]> Leaders
    {
        get
        {
            return new()
            {
                // ROM, no. of the first Gym Leader, name, species, levels
                { "diamond", 246, "Roark", [74, 95, 408], [12, 12, 14] },
                { "pearl", 246, "Roark", [74, 95, 408], [12, 12, 14] },
                { "platinum", 246, "Roark", [74, 95, 408], [12, 12, 14] },
                { "heartgold", 20, "Falkner", [16, 17], [9, 13] },
                { "soulsilver", 20, "Falkner", [16, 17], [9, 13] },
                { "black", 12, "Cilan", [506, 511], [12, 14] },
                { "white", 12, "Cilan", [506, 511], [12, 14] },
                { "black2", 156, "Cheren", [504, 506], [11, 13] },
                { "white2", 156, "Cheren", [504, 506], [11, 13] },
            };
        }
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

    [Theory]
    [MemberData(nameof(Roms))]
    public void EveryTrainerRoundTripsByteForByte(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Narc data = project.GetNarc(GameFile.TrainerData);
        Narc teams = project.GetNarc(GameFile.TrainerPokemon);
        List<Trainer> trainers = project.LoadTrainers();
        Assert.True(trainers.Count > 500);
        Assert.Equal(trainers.Count, project.TrainerNames().Count);
        foreach (Trainer t in trainers)
        {
            (byte[] d, byte[] team) = t.Write();
            Assert.Equal(data[t.Index], d);
            Assert.Equal(teams[t.Index], team);
            Assert.InRange(t.Team.Count, t.Index == 0 ? 0 : 1, Trainer.MaxTeamSize);
        }
    }

    [Theory]
    [MemberData(nameof(Leaders))]
    public void FirstGymLeaderIsReadCorrectly(string rom, int index, string name, int[] species, int[] levels)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Trainer leader = project.LoadTrainers()[index];
        Assert.Equal(name, project.TrainerNames()[index]);
        Assert.Contains("eader", project.TrainerClassNames()[leader.Class], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(species, leader.Team.Select(p => p.Species));
        Assert.Equal(levels, leader.Team.Select(p => p.Level));

        // Sprite of the class: decoded, transparent top-left corner.
        RgbaImage? sprite = new TrainerSprites(project).GetFront(leader.Class);
        Assert.NotNull(sprite);
        Assert.Equal(80, sprite.Width);
        int opaque = Enumerable.Range(0, 80 * 80).Count(i => sprite.Pixels[i * 4 + 3] != 0);
        Assert.InRange(opaque, 800, 80 * 80 * 3 / 4);
        Assert.Equal(0, sprite.Pixels[3]);
    }

    [Theory]
    [MemberData(nameof(LeaderTeams))]
    public void ModifiedTeamSurvivesSaveAndReload(string rom, int index, int[] species)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<Trainer> trainers = project.LoadTrainers();
        Trainer leader = trainers[index];

        leader.HasMoves = true;
        leader.HasItems = true;
        leader.Team[0].Species = 25;
        leader.Team[0].Level = 42;
        leader.Team[0].HeldItem = 1;
        leader.Team[0].Moves[0] = 85;
        leader.Team[0].Moves[1] = 0;
        leader.Team.Add(new TrainerPokemon { Species = 150, Level = 70, Difficulty = 255, Moves = { [0] = 94 } });
        leader.Items[0] = 28;
        project.SaveTrainers([leader]);
        string newName = project.Game.Generation == 4 ? "TESTEUR" : "Testeur";
        project.TrainerNames()[index] = newName;
        project.MarkTrainerNamesDirty();

        string output = Path.Combine(Path.GetTempPath(), $"pokeds_trainer_test_{rom}.nds");
        try
        {
            project.Save(output);
            var reloaded = RomProject.Open(output);
            List<Trainer> all = reloaded.LoadTrainers();
            Trainer t = all[index];
            Assert.True(t.HasMoves);
            Assert.True(t.HasItems);
            Assert.Equal(species.Length + 1, t.Team.Count);
            Assert.Equal(25, t.Team[0].Species);
            Assert.Equal(42, t.Team[0].Level);
            Assert.Equal(1, t.Team[0].HeldItem);
            Assert.Equal(85, t.Team[0].Moves[0]);
            Assert.Equal(150, t.Team[^1].Species);
            Assert.Equal(70, t.Team[^1].Level);
            Assert.Equal(94, t.Team[^1].Moves[0]);
            Assert.Equal(28, t.Items[0]);
            Assert.Equal(newName, reloaded.TrainerNames()[index]);

            // The other trainers are intact.
            Narc originalData = project.GetNarc(GameFile.TrainerData);
            Narc reloadedData = reloaded.GetNarc(GameFile.TrainerData);
            Narc reloadedTeams = reloaded.GetNarc(GameFile.TrainerPokemon);
            Narc originalTeams = RomProject.Open(path).GetNarc(GameFile.TrainerPokemon);
            for (int i = 0; i < all.Count; i++)
            {
                if (i == index)
                {
                    continue;
                }

                Assert.Equal(originalData[i], reloadedData[i]);
                Assert.Equal(originalTeams[i], reloadedTeams[i]);
            }

            Assert.True(NdsRom.Load(output).Header.IsCrcValid);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
