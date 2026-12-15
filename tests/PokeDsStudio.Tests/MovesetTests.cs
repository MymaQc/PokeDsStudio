using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Level-up moves, evolutions and Egg moves.</summary>
public class MovesetTests
{
    private static byte[] Hex(string s)
    {
        return Convert.FromHexString(s);
    }

    // ------------------------------------------------------------------ Unit tests

    [Fact]
    public void Gen4LearnsetRoundTripsWithPadding()
    {
        // Bulbasaur (DP): Tackle lv. 1, Growl lv. 3, … ; FFFF then padding to 4 bytes.
        byte[] raw = Hex("2102" + "2D06" + "FFFF" + "0000");
        var l = Learnset.Read(4, 1, raw);
        Assert.Equal([new LearnsetEntry(1, 33), new LearnsetEntry(3, 45)], l.Entries);
        Assert.Equal(raw, l.Write());

        l.Entries.Add(new LearnsetEntry(100, 0x1FF));
        byte[] w = l.Write();
        Assert.Equal(8, w.Length); // 3 words + FFFF = 8 bytes, already aligned
        Assert.Equal(l.Entries, Learnset.Read(4, 1, w).Entries);
    }

    [Fact]
    public void Gen4LearnsetRejectsOutOfRangeValues()
    {
        var l = new Learnset(4, 1, [new LearnsetEntry(101, 600)]);
        Assert.Throws<InvalidOperationException>(() => l.Write());
        l = new Learnset(4, 1, [new LearnsetEntry(128, 1)]);
        Assert.Throws<InvalidOperationException>(() => l.Write());
    }

    [Fact]
    public void Gen5LearnsetRoundTrips()
    {
        byte[] raw = Hex("21000100" + "2D000300" + "FFFFFFFF");
        var l = Learnset.Read(5, 1, raw);
        Assert.Equal([new LearnsetEntry(1, 33), new LearnsetEntry(3, 45)], l.Entries);
        Assert.Equal(raw, l.Write());
    }

    [Fact]
    public void LearnsetSortAndMovesAtLevel()
    {
        var l = new Learnset(5, 1,
        [
            new(10, 5), new(1, 1), new(3, 2), new(7, 3), new(9, 4), new(9, 1),
        ]);
        l.SortByLevel();
        Assert.Equal([1, 3, 7, 9, 9, 10], l.Entries.Select(e => e.Level));
        // At level 9: 1,2,3,4 then 1 reappears → the last 4 distinct ones.
        Assert.Equal(4, l.MovesAtLevel(9).Count);
        Assert.Contains(1, l.MovesAtLevel(9));
    }

    [Fact]
    public void EvolutionCodesDifferBetweenGenerations()
    {
        Assert.Equal(EvolutionMethod.UseItem, EvolutionMethods.FromCode(4, 7));
        Assert.Equal(EvolutionMethod.TradeSpecies, EvolutionMethods.FromCode(5, 7));
        Assert.Equal(EvolutionMethod.UseItem, EvolutionMethods.FromCode(5, 8));
        Assert.Equal(EvolutionMethod.LevelIceRock, EvolutionMethods.FromCode(4, 26));
        Assert.Equal(EvolutionMethod.LevelIceRock, EvolutionMethods.FromCode(5, 27));
        Assert.Throws<NotSupportedException>(() => EvolutionMethods.ToCode(4, EvolutionMethod.TradeSpecies));
        foreach (EvolutionMethod m in EvolutionMethods.Available(5))
        {
            Assert.Equal(m, EvolutionMethods.FromCode(5, EvolutionMethods.ToCode(5, m)));
        }

        Assert.Equal(EvolutionParameterKind.Item, EvolutionMethod.UseItem.ParameterKind());
        Assert.Equal(EvolutionParameterKind.Species, EvolutionMethod.TradeSpecies.ParameterKind());
        Assert.Equal("Niveau", EvolutionMethod.Level.Label());
    }

    [Fact]
    public void EvolutionSetRoundTripsAndCompacts()
    {
        byte[] raw = new byte[44];
        raw[0] = 4;
        raw[2] = 16;
        raw[4] = 2;      // Level 16 → Ivysaur
        var set = EvolutionSet.Read(4, 1, raw);
        Assert.Single(set.Evolutions);
        Assert.Equal(EvolutionMethod.Level, set.MethodOf(set.Evolutions[0]));
        Assert.Equal(raw, set.Write());

        set.Evolutions.Add(new Evolution(7, 82, 3));
        byte[] w = set.Write();
        Assert.Equal(44, w.Length);
        var back = EvolutionSet.Read(4, 1, w);
        Assert.Equal(2, back.Evolutions.Count);
        Assert.Equal(82, back.Evolutions[1].Parameter);
    }

    [Fact]
    public void Gen4EggTableRoundTripsAndChecksSize()
    {
        // 20001 (Bulbasaur): 130, 204; 20004 (Charmander): 246; FFFF.
        ushort[] words = new ushort[] { 20001, 130, 204, 20004, 246, 0xFFFF };
        byte[] raw = words.SelectMany(BitConverter.GetBytes).ToArray();
        var t = EggMoveTable.ReadGen4(raw, 0, out int len);
        Assert.Equal(raw.Length, len);
        Assert.Equal([130, 204], t.Get(1));
        Assert.Equal(raw, t.WriteGen4());

        t.MaxGen4Bytes = raw.Length;
        t.Set(4, [246, 1]);
        Assert.Throws<InvalidOperationException>(() => t.WriteGen4());
        t.Set(4, []);
        Assert.Equal(8, t.WriteGen4().Length); // species with no move removed from the table
    }

    [Fact]
    public void Gen5EggEntriesRoundTrip()
    {
        byte[][] entries = [[], Hex("02008200CC00"), Hex("0000")];
        var t = EggMoveTable.ReadGen5(entries);
        Assert.Equal([130, 204], t.Get(1));
        for (int s = 0; s < entries.Length; s++)
        {
            Assert.Equal(entries[s], t.WriteGen5Entry(s));
        }

        t.Set(0, [1]);
        Assert.Equal(Hex("01000100"), t.WriteGen5Entry(0));
    }

    // ------------------------------------------------------------------ Real ROMs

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
    public void RealRomLearnsetsRoundTripAndKnownValues(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Narc narc = p.GetNarc(GameFile.Learnsets);
        List<Learnset> all = p.LoadLearnsets();
        Assert.Equal(narc.Count, all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            Assert.True(narc[i].AsSpan().SequenceEqual(all[i].Write()), $"Moves #{i}: round trip differs");
        }

        // Bulbasaur: Tackle (33) lv. 1 in Gen 4; Growl (45) lv. 3.
        List<LearnsetEntry> bulba = all[1].Entries;
        Assert.Contains(new LearnsetEntry(3, 45), bulba);
        if (p.Game.Generation == 4)
        {
            Assert.Equal(new LearnsetEntry(1, 33), bulba[0]);
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void RealRomEvolutionsRoundTripAndKnownValues(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Narc narc = p.GetNarc(GameFile.Evolutions);
        List<EvolutionSet> all = p.LoadEvolutions();
        for (int i = 0; i < all.Count; i++)
        {
            Assert.True(narc[i].AsSpan().SequenceEqual(all[i].Write()), $"Evolutions #{i}: round trip differs");
        }

        EvolutionSet bulba = all[1];
        Assert.Equal(EvolutionMethod.Level, bulba.MethodOf(bulba.Evolutions[0]));
        Assert.Equal(16, bulba.Evolutions[0].Parameter);
        Assert.Equal(2, bulba.Evolutions[0].Target);

        EvolutionSet eevee = all[133];
        Assert.True(eevee.Evolutions.Count(e => eevee.MethodOf(e) == EvolutionMethod.UseItem) >= 3);
        Assert.Contains(eevee.Evolutions, e => eevee.MethodOf(e) == EvolutionMethod.LevelMossRock && e.Target == 470);
        Assert.Contains(eevee.Evolutions, e => eevee.MethodOf(e) == EvolutionMethod.LevelIceRock && e.Target == 471);
        Assert.DoesNotContain(all.SelectMany(s => s.Evolutions.Select(s.MethodOf)), m => m == EvolutionMethod.Unknown);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void RealRomEggMovesRoundTripAndKnownValues(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        MovesetData.EggMoveLocation? loc = p.FindEggMoves();
        Assert.NotNull(loc);
        EggMoveTable table = p.LoadEggMoves()!;
        Assert.Contains(130, table.Get(1));        // Bulbasaur: Skull Bash
        Assert.True(table.Species.Count(s => table.Get(s).Count > 0) > 150);

        if (p.Game.Generation == 5)
        {
            var narc = Narc.Parse(p.Rom.GetFile(loc.NarcPath!));
            for (int s = 0; s < narc.Count; s++)
            {
                Assert.True(narc[s].AsSpan().SequenceEqual(table.WriteGen5Entry(s)), $"Egg moves #{s}: round trip differs");
            }
        }
        else if (loc.NarcPath is not null)
        {
            Assert.Equal(Narc.Parse(p.Rom.GetFile(loc.NarcPath))[0], table.WriteGen4());
        }
        else
        {
            byte[] before = p.Rom.GetOverlay(loc.Overlay!.Value);
            Assert.Equal(before.AsSpan(loc.Offset, loc.Length).ToArray(), table.WriteGen4());
            p.SaveEggMoves(table);
            Assert.Equal(before, p.Rom.GetOverlay(loc.Overlay.Value));
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void RealRomModifySaveReload(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);

        List<Learnset> learnsets = p.LoadLearnsets();
        learnsets[1].Entries.Insert(0, new LearnsetEntry(1, 85)); // Thunderbolt lv. 1
        p.SaveLearnsets([learnsets[1]]);

        List<EvolutionSet> evolutions = p.LoadEvolutions();
        evolutions[1].Evolutions[0].Parameter = 20;
        evolutions[1].Evolutions.Add(new Evolution(EvolutionMethods.ToCode(p.Game.Generation, EvolutionMethod.UseItem), 82, 3));
        p.SaveEvolutions([evolutions[1]]);

        int eggSpace = p.FindEggMoves()!.Length;
        EggMoveTable eggs = p.LoadEggMoves()!;
        var bulbaEggs = eggs.Get(1).ToList();
        bulbaEggs.RemoveAt(bulbaEggs.Count - 1);         // removing a move: still fits in the available space
        bulbaEggs[0] = 57;                              // Surf
        eggs.Set(1, bulbaEggs);
        p.SaveEggMoves(eggs);

        string tmp = Path.Combine(Path.GetTempPath(), $"pokeds_moveset_{rom}_{Guid.NewGuid():N}.nds");
        try
        {
            p.Save(tmp);
            var q = RomProject.Open(tmp);
            Assert.Equal(new LearnsetEntry(1, 85), q.LoadLearnsets()[1].Entries[0]);
            Assert.Equal(learnsets[1].Entries, q.LoadLearnsets()[1].Entries);
            EvolutionSet evo = q.LoadEvolutions()[1];
            Assert.Equal(20, evo.Evolutions[0].Parameter);
            Assert.Equal(EvolutionMethod.UseItem, evo.MethodOf(evo.Evolutions[1]));
            Assert.Equal(bulbaEggs, q.LoadEggMoves()!.Get(1));
            Assert.Equal(eggs.Get(4), q.LoadEggMoves()!.Get(4));
            Assert.Equal(eggSpace, q.FindEggMoves()!.Length); // the freed space remains available
            // The other species do not move.
            Assert.Equal(p.LoadLearnsets()[4].Entries, q.LoadLearnsets()[4].Entries);
        }
        finally
        {
            File.Delete(tmp);
        }
    }
}
