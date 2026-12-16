using System.Buffers.Binary;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trades;
using PokeDsStudio.Core.Tutors;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>In-game trades and move tutors: unit tests then tests on real ROMs (POKEDS_ROM_DIR).</summary>
public class TradeTutorTests
{
    // ------------------------------------------------------------------ Unit tests

    [Fact]
    public void Gen4TradeFieldsAndRoundTrip()
    {
        byte[] raw = new byte[InGameTrade.SizeHgss];
        for (int i = 0; i < raw.Length; i++)
        {
            raw[i] = (byte)(0xA0 + i);
        }

        void W(int o, uint v)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(o), v);
        }

        W(0x00, 95);
        W(0x04, 31);
        W(0x20, 48926);
        W(0x38, 0x1234_5678);
        W(0x3C, 0);
        W(0x40, 0);
        W(0x48, 2);
        W(0x4C, 69);
        var t = InGameTrade.Read(4, 0, raw);
        Assert.Equal(95, t.GivenSpecies);
        Assert.Equal(69, t.RequestedSpecies);
        Assert.Equal(31, t.Ivs[0]);
        Assert.Equal(48926u, t.OtId);
        Assert.Equal((int)(0x1234_5678u % 25), t.EffectiveNature);
        Assert.Equal(raw, t.Write());

        t.SetGen4Nature(3);
        Assert.Equal(3, t.EffectiveNature);
        t.GivenSpecies = 25;
        byte[] w = t.Write();
        Assert.Equal(25u, BinaryPrimitives.ReadUInt32LittleEndian(w));
        Assert.Equal(raw[0x24], w[0x24]); // unknown bytes preserved
        Assert.Equal(raw[0x50], w[0x50]);
    }

    [Fact]
    public void Gen5TradeFieldsAndRoundTrip()
    {
        byte[] raw = new byte[InGameTrade.SizeGen5];
        void W(int o, uint v)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(o), v);
        }

        W(0x00, 7);
        W(0x04, 548);
        W(0x0C, 15);
        W(0x10, 0xFF);
        W(0x2C, 0xFF);
        W(0x30, 1);
        W(0x5C, 546);
        W(0x60, 2);
        W(0x64, 3);
        W(0x68, 16);
        raw[0x54] = 0x77;
        var t = InGameTrade.Read(5, 0, raw);
        Assert.Equal(548, t.GivenSpecies);
        Assert.Equal(15, t.Level);
        Assert.Equal(InGameTrade.Random, t.Ivs[0]);
        Assert.Equal(InGameTrade.Random, t.Nature);
        Assert.Equal(546, t.RequestedSpecies);
        Assert.Equal(3, t.NicknameLine);
        Assert.Equal(16, t.OtNameLine);
        Assert.Equal(raw, t.Write());

        t.Level = 20;
        Assert.Equal(20u, BinaryPrimitives.ReadUInt32LittleEndian(t.Write().AsSpan(0x0C)));
        Assert.Equal(0x77, t.Write()[0x54]);
    }

    [Theory]
    [InlineData(4040, 52, 8)]   // HGSS: 505 records × 8 bytes
    [InlineData(1000, 52, 0)]   // no plausible size
    public void Gen4CompatibilityEntrySize(int length, int moves, int expected)
    {
        Assert.Equal(expected, MoveTutorData.Gen4EntrySize(length, moves));
    }

    // ------------------------------------------------------------------ Real ROMs

    private static string? Rom(string name)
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
            return new() { "diamond", "pearl", "heartgold", "soulsilver", "black", "white", "black2" };
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void TradesRoundTripByteExact(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(p.HasTrades());
        var narc = Nds.Archives.Narc.Parse(p.Rom.GetFile(TradeData.TradePath(p.Game)));
        List<InGameTrade> trades = p.LoadTrades();
        Assert.Equal(narc.Count, trades.Count);
        for (int i = 0; i < trades.Count; i++)
        {
            Assert.Equal(narc[i].ToArray(), trades[i].Write());
        }

        Assert.All(trades.Take(4), t => Assert.False(string.IsNullOrEmpty(t.Nickname)));
    }

    [Theory]
    [InlineData("diamond", 0, 63, 66, "Kazza")]
    [InlineData("pearl", 0, 63, 66, "Kazza")]
    [InlineData("heartgold", 0, 95, 69, "Rocky")]
    [InlineData("soulsilver", 0, 95, 69, "Rocky")]
    [InlineData("black", 0, 548, 546, "Lillil")]
    [InlineData("black2", 24, 548, 546, "Petulia")]
    public void KnownTrades(string name, int index, int given, int requested, string nickname)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        InGameTrade t = RomProject.Open(path).LoadTrades()[index];
        Assert.Equal(given, t.GivenSpecies);
        Assert.Equal(requested, t.RequestedSpecies);
        Assert.Equal(nickname, t.Nickname);
    }

    [Theory]
    [InlineData("diamond", 0)]
    [InlineData("pearl", 0)]
    [InlineData("platinum", 38)]
    [InlineData("heartgold", 52)]
    [InlineData("soulsilver", 52)]
    [InlineData("black", 0)]
    [InlineData("white", 0)]
    [InlineData("black2", 60)]
    [InlineData("white2", 60)]
    public void TutorTableIsFound(string name, int count)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        TutorTable? table = p.LoadTutors();
        if (count == 0)
        {
            Assert.Null(table);
            return;
        }

        Assert.NotNull(table);
        Assert.Equal(count, table.Count);
        Assert.Equal(count, table.Moves.Select(m => m.Move).Distinct().Count());
        // Pikachu can learn Thunder Punch (9) from a tutor in both games.
        int thunderPunch = table.Moves.Single(m => m.Move == 9).Index;
        Assert.True(table.Compatibility[25][thunderPunch]);
        // Ditto learns nothing; Magikarp only learns Bounce (340).
        Assert.DoesNotContain(true, table.Compatibility[132]);
        Assert.Equal([340], table.Moves.Where(m => table.Compatibility[129][m.Index]).Select(m => m.Move));
        if (p.Game.Family == GameFamily.HeartGoldSoulSilver)
        {
            Assert.Contains(table.Moves, m => m.Move == 29 && m.Group == 3); // Headbutt
        }

        if (p.Game.Family == GameFamily.Platinum)
        {
            Assert.Equal([2, 6, 0, 0], table.Moves[6].Costs); // Fire Punch: 2 red and 6 blue Shards
        }

        if (p.Game.Generation == 4)
        {
            // The Egg records have no entry: Deoxys Attack (496) is the one that learns Superpower (276).
            int superpower = table.Moves.Single(m => m.Move == 276).Index;
            Assert.Empty(table.Compatibility[494]);
            Assert.Equal([true, false, false], Enumerable.Range(496, 3).Select(i => table.Compatibility[i][superpower]));
            Assert.Equal(p.LoadPersonal().Count, table.Compatibility.Length);
            Assert.NotEmpty(table.Compatibility[^1]);
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ModifiedTradesAndTutorsSurviveSaveAndReload(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<InGameTrade> trades = p.LoadTrades();
        trades[0].GivenSpecies = 25;
        trades[0].Nickname = "Pikou";
        trades[0].OtName = "Sacha";
        trades[0].HeldItem = 1;
        trades[0].Ivs[2] = 7;
        trades[1].RequestedSpecies = 133;
        p.SaveTrades(trades);

        TutorTable? table = p.LoadTutors();
        List<PokemonPersonal> personalBefore = p.LoadPersonal();
        if (table is not null)
        {
            table.Moves[0].Move = 85;
            table.Moves[0].Cost = 12;
            table.Compatibility[132][0] = true;
            table.Compatibility[25][1] = !table.Compatibility[25][1];
            p.SaveTutors(table);
        }

        string output = Path.Combine(Path.GetTempPath(), $"pokeds_tradetutor_{name}.nds");
        try
        {
            p.Save(output);
            var r = RomProject.Open(output);
            List<InGameTrade> t = r.LoadTrades();
            Assert.Equal(25, t[0].GivenSpecies);
            Assert.Equal("Pikou", t[0].Nickname);
            Assert.Equal("Sacha", t[0].OtName);
            Assert.Equal(1, t[0].HeldItem);
            Assert.Equal(7, t[0].Ivs[2]);
            Assert.Equal(133, t[1].RequestedSpecies);
            Assert.Equal(trades[2].Nickname, t[2].Nickname);

            if (table is not null)
            {
                TutorTable rt = r.LoadTutors()!;
                Assert.Equal(85, rt.Moves[0].Move);
                Assert.Equal(12, rt.Moves[0].Cost);
                Assert.True(rt.Compatibility[132][0]);
                Assert.Equal(table.Compatibility[25][1], rt.Compatibility[25][1]);
                Assert.Equal(table.Moves.Skip(1).Select(m => m.Move), rt.Moves.Skip(1).Select(m => m.Move));
                // The other fields of the personal records are intact.
                List<PokemonPersonal> personalAfter = r.LoadPersonal();
                Assert.Equal(personalBefore[129].BaseStats, personalAfter[129].BaseStats);
                Assert.Equal(personalBefore[25].TmCompatibility, personalAfter[25].TmCompatibility);
            }

            Assert.True(NdsRom.Load(output).Header.IsCrcValid);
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
    public void RandomizerStepsAreDeterministicAndKeepPersonalChanges(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var settings = new RandomizerSettings { Seed = 7, BaseStats = BaseStatsMode.RandomKeepTotal };
        var options = new TradeTutorOptions
        {
            InGameTrades = InGameTradesMode.RandomGivenAndRequested,
            ShouldRandomizeTradeIvs = true,
            ShouldRandomizeTradeItems = true,
            TutorMoves = TutorMovesMode.Random,
            TutorCompatibility = TmCompatibilityMode.Full,
        };

        (RomProject Project, RandomizerResult Result) Run()
        {
            var p = RomProject.Open(path);
            RandomizerResult result = new Randomizer(TradeTutorSteps.All(options)).Run(p, settings);
            return (p, result);
        }

        (RomProject p1, RandomizerResult r1) = Run();
        (RomProject p2, RandomizerResult _) = Run();
        Assert.Empty(r1.Log.Warnings);

        var original = RomProject.Open(path);
        List<InGameTrade> originalTrades = original.LoadTrades();
        List<InGameTrade> t1 = p1.LoadTrades();
        Assert.Equal(t1.Select(t => Convert.ToHexString(t.Write())), p2.LoadTrades().Select(t => Convert.ToHexString(t.Write())));
        Assert.Contains(t1, t => originalTrades[t.Index].GivenSpecies != t.GivenSpecies);
        Assert.All(t1, t => Assert.InRange(t.Ivs[0], 0, 31));

        // Base stats modified by another step: kept despite the tutor writes.
        List<PokemonPersonal> personal = p1.LoadPersonal();
        List<PokemonPersonal> originalPersonal = original.LoadPersonal();
        Assert.Contains(Enumerable.Range(1, 493), s => !personal[s].BaseStats.SequenceEqual(originalPersonal[s].BaseStats));

        TutorTable? table = p1.LoadTutors();
        if (table is not null)
        {
            Assert.Equal(table.Count, table.Moves.Select(m => m.Move).Distinct().Count());
            Assert.DoesNotContain(table.Moves, m => m.Move is 165 or 448);
            Assert.All(Enumerable.Range(1, 493), s => Assert.DoesNotContain(false,
                table.Compatibility[s].Where((_, i) => table.Moves[i].Move != 29)));
        }
    }
}
