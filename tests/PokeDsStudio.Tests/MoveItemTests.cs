using System.Buffers.Binary;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>Moves, items, TMs/HMs and shops: unit tests, then tests on real ROMs (POKEDS_ROM_DIR).</summary>
public class MoveItemTests
{
    // ------------------------------------------------------------------ Unit tests

    [Fact]
    public void Gen4MoveFieldsAndRoundTrip()
    {
        // Thunderbolt (Gen 4): effect 6, special, 95, Electric (13), 100%, 15 PP, 10%, target 0, priority 0.
        byte[] raw = [6, 0, 1, 95, 13, 100, 15, 10, 0, 0, 0, 0x12, 3, 4, 0xAA, 0xBB];
        var m = MoveData.Read(4, 85, raw);
        Assert.Equal(MoveCategory.Special, m.Category);
        Assert.Equal(95, m.Power);
        Assert.Equal(13, m.Type);
        Assert.Equal(100, m.Accuracy);
        Assert.Equal(15, m.PP);
        Assert.Equal(10, m.EffectChance);
        Assert.Equal(0x12u, m.Flags);
        Assert.Equal(raw, m.Write());

        m.Power = 90;
        m.Priority = -1;
        m.Category = MoveCategory.Physical;
        byte[] w = m.Write();
        Assert.Equal(90, w[3]);
        Assert.Equal(0xFF, w[10]);
        Assert.Equal(0, w[2]);
        Assert.Equal(0xAA, w[14]); // unknown bytes preserved
    }

    [Fact]
    public void Gen5MoveFieldsAndRoundTrip()
    {
        byte[] raw = new byte[36];
        raw[0] = 12;
        raw[2] = 2;
        raw[3] = 95;
        raw[4] = 100;
        raw[5] = 15;
        raw[6] = 0;
        raw[7] = 0x52;
        raw[8] = 1;
        raw[10] = 10;
        raw[11] = 0x77;
        raw[18] = 0xE7;
        raw[24] = 0xFE;
        raw[30] = 0x53;
        raw[31] = 0x53;
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(32), 0x48);
        var m = MoveData.Read(5, 85, raw);
        Assert.Equal(MoveCategory.Special, m.Category);
        Assert.Equal(12, m.Type);
        Assert.Equal(2, m.MinHits);
        Assert.Equal(5, m.MaxHits);
        Assert.Equal(-25, m.Recoil);
        Assert.Equal(-2, m.StatChangeStages[0]);
        Assert.Equal(0x48u, m.Flags);
        Assert.Equal(raw, m.Write());

        m.Category = MoveCategory.Status;
        Assert.Equal(0, m.Write()[2]);
    }

    [Fact]
    public void Gen5ItemPriceIsStoredDividedByTen()
    {
        byte[] raw = new byte[36];
        BinaryPrimitives.WriteUInt16LittleEndian(raw, 120);
        raw[8] = 0x80; // pocket 1 (bits 7-10)
        var item = ItemData.Read(5, 2, raw);
        Assert.Equal(1200, item.Price);
        Assert.Equal(1, item.Pocket);
        Assert.Equal(raw, item.Write());

        item.Price = 2500;
        Assert.Equal(250, BinaryPrimitives.ReadUInt16LittleEndian(item.Write()));
    }

    [Fact]
    public void Gen4ItemBitfield()
    {
        byte[] raw = new byte[34];
        BinaryPrimitives.WriteUInt16LittleEndian(raw, 300);
        // Natural Gift type 10, not tossable, registrable, pocket 3, battle pocket 2.
        ushort bits = (ushort)(10 | 1 << 5 | 1 << 6 | 3 << 7 | 2 << 11);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(8), bits);
        var item = ItemData.Read(4, 17, raw);
        Assert.Equal(300, item.Price);
        Assert.Equal(10, item.NaturalGiftType);
        Assert.True(item.IsTossPrevented);
        Assert.True(item.CanRegister);
        Assert.Equal(3, item.Pocket);
        Assert.Equal(2, item.BattlePocket);
        Assert.Equal(raw, item.Write());
    }

    [Fact]
    public void MachineLabels()
    {
        Assert.Equal("CT01", MachineTable.LabelFor(4, 0));
        Assert.Equal("CT92", MachineTable.LabelFor(4, 91));
        Assert.Equal("CS01", MachineTable.LabelFor(4, 92));
        Assert.Equal("CS08", MachineTable.LabelFor(4, 99));
        Assert.Equal("CS06", MachineTable.LabelFor(5, 97));
        Assert.Equal("CT93", MachineTable.LabelFor(5, 98));
        Assert.Equal("CT95", MachineTable.LabelFor(5, 100));
        Assert.True(MachineTable.IsHmIndex(5, 92));
        Assert.False(MachineTable.IsHmIndex(5, 98));
    }

    [Fact]
    public void MachineTableFoundByPatternAndWritten()
    {
        byte[] arm9 = new byte[1024];
        ushort[] moves = [264, 337, 352, 347, .. Enumerable.Range(5, 96).Select(i => (ushort)i)];
        // False start: the pattern with no valid entries (0 after the pattern).
        foreach ((ushort v, int k) in new ushort[] { 264, 337, 352, 347 }.Select((v, k) => (v, k)))
        {
            BinaryPrimitives.WriteUInt16LittleEndian(arm9.AsSpan(10 + k * 2), v);
        }

        for (int k = 0; k < moves.Length; k++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(arm9.AsSpan(300 + k * 2), moves[k]);
        }

        var table = MachineTable.Read(arm9, 4);
        Assert.NotNull(table);
        Assert.Equal(300, table.Arm9Offset);
        Assert.Equal(100, table.Count);
        table.Moves[0] = 85;
        table.WriteTo(arm9);
        Assert.Equal(85, BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(300)));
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
    public void MovesRoundTripAndKnownValues(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        int gen = p.Game.Generation;
        Narc narc = p.GetNarc(GameFile.Moves);
        List<MoveData> moves = p.LoadMoves();
        for (int i = 0; i < narc.Count; i++)
        {
            Assert.Equal(narc[i], moves[i].Write());
        }

        Assert.Equal(gen == 4 ? 16 : 36, narc[1].Length);
        int electric = gen == 4 ? 13 : 12;
        int fire = gen == 4 ? 10 : 9;

        MoveData pound = moves[1];
        Assert.Equal((0, MoveCategory.Physical, 40, 100, 35), (pound.Type, pound.Category, pound.Power, pound.Accuracy, pound.PP));
        Assert.Equal(MoveFlags.Gen4Contact, pound.Flags & 1);

        MoveData thunderbolt = moves[85];
        Assert.Equal((electric, MoveCategory.Special, 95, 100, 15, 10),
            (thunderbolt.Type, thunderbolt.Category, thunderbolt.Power, thunderbolt.Accuracy, thunderbolt.PP, thunderbolt.EffectChance));

        MoveData flamethrower = moves[53];
        Assert.Equal((fire, MoveCategory.Special, 95), (flamethrower.Type, flamethrower.Category, flamethrower.Power));

        MoveData hyperBeam = moves[63];
        Assert.Equal((150, 90, 5), (hyperBeam.Power, hyperBeam.Accuracy, hyperBeam.PP));

        Assert.Equal(1, moves[98].Priority);                       // Quick Attack
        Assert.Equal(MoveCategory.Status, moves[14].Category);     // Swords Dance
        if (gen == 5)
        {
            Assert.Equal(1, thunderbolt.InflictedStatus);           // paralysis
            Assert.Equal((1, 2), (moves[14].StatChangeStats[0], (int)moves[14].StatChangeStages[0]));
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ItemsRoundTripAndKnownValues(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        int gen = p.Game.Generation;
        Narc narc = p.GetNarc(GameFile.Items);
        List<ItemData> data = p.LoadItemData();
        for (int i = 0; i < narc.Count; i++)
        {
            Assert.Equal(narc[i], data[i].Write());
        }

        IReadOnlyList<ItemIndexEntry> index = p.GetItemIndex();
        Assert.Equal(p.ItemNames.Count, index.Count);
        Assert.All(index, e => Assert.InRange(e.DataIndex, 0, narc.Count - 1));

        ItemData Item(int id)
        {
            return data[index[id].DataIndex];
        }

        Assert.Equal(1200, Item(2).Price);       // Ultra Ball
        Assert.Equal(300, Item(17).Price);       // Potion
        Assert.Equal(gen == 4 ? 2 : 0, Item(1).Pocket);  // Master Ball
        Assert.Equal(1, Item(17).Pocket);        // Potion → Medicine
        Assert.Equal(gen == 4 ? 3 : 2, Item(328).Pocket); // TM01 → TMs & HMs
        Assert.Equal(60, Item(149).NaturalGiftPower);     // Cheri Berry
        Assert.Equal(gen == 4 ? 10 : 9, Item(149).NaturalGiftType); // Fire

        if (gen == 4)
        {
            Assert.Equal((1, 2, 3, 1), (index[1].DataIndex, index[1].IconIndex, index[1].PaletteIndex, index[1].Gen3Id));
            RgbaImage? icon = p.GetItemIcon(1);
            Assert.NotNull(icon);
            Assert.Equal((32, 32), (icon.Width, icon.Height));
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void MachineTableIsFound(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] arm9Before = p.Rom.Arm9;
        MachineTable? table = p.LoadMachines();
        Assert.NotNull(table);
        Assert.Same(arm9Before, p.Rom.Arm9); // reading does not modify the ROM
        Assert.Equal(MachineTable.CountFor(p.Game.Generation), table.Count);
        Assert.Equal(337, table.Moves[1]);   // TM02 Dragon Claw
        Assert.Equal(15, table.Moves[92]);   // HM01 Cut
        int hm05 = p.Game.Family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => 432,  // Defog
            GameFamily.HeartGoldSoulSilver => 250,                   // Whirlpool
            _ => 127,                                                // Waterfall
        };
        Assert.Equal(hm05, table.Moves[96]);
        if (p.Game.Generation == 5)
        {
            Assert.Equal(new ushort[] { 528, 249, 555 }, table.Moves[98..]);      // TM93-95
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void Gen4ShopsAreFound(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Gen4Shops? shops = p.LoadGen4Shops();
        if (p.Game.Generation == 5)
        {
            Assert.Null(shops);
            return;
        }

        Assert.NotNull(shops);
        Assert.Equal(19, shops.Common.Count);
        Assert.Equal(Gen4Shops.OriginalCommonItems, shops.Common.Select(c => c.Item));
        Assert.Equal((4, 1), (shops.Common[0].Item, shops.Common[0].Badges));
        Assert.Equal("Max Repel", p.ItemNames[shops.Common[18].Item]);
        Assert.Equal(4, shops.Common[18].Badges);
        Assert.True(shops.Specialty.Count >= 19);
        Assert.Equal(new ushort[] { 146, 14 }, shops.Specialty[0].Items);  // Air Mail, Heal Ball
        int expected = p.Game.Family switch
        {
            GameFamily.HeartGoldSoulSilver => 30,
            GameFamily.Platinum => 20, // one more list: the Berries
            _ => 19,
        };
        Assert.Equal(expected, shops.Specialty.Count);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void EditsSurviveSaveAndReload(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<MoveData> moves = p.LoadMoves();
        moves[85].Power = 123;
        p.SaveMoves([moves[85]]);

        List<ItemData> data = p.LoadItemData();
        ItemData potion = data[p.GetItemIndex()[17].DataIndex];
        potion.Price = 450;
        p.SaveItemData([potion]);

        MachineTable table = p.LoadMachines()!;
        // TM01-04 all modified: the original pattern disappears, the table must be found another way.
        for (int i = 0; i < 4; i++)
        {
            table.Moves[i] = (ushort)(85 + i);
        }

        p.SaveMachines(table);
        Assert.False(p.Rom.IsArm9Compressed);

        Gen4Shops? shops = p.LoadGen4Shops();
        if (shops is not null)
        {
            shops.Common[0].Badges = 2;
            shops.Common[1].Item = 5;
            shops.Specialty[0].Items[1] = 2;
            p.SaveGen4Shops(shops);
        }

        string output = Path.Combine(Path.GetTempPath(), $"pokeds_moveitem_{rom}.nds");
        try
        {
            p.Save(output);
            var r = RomProject.Open(output);
            Assert.Equal(123, r.LoadMoves()[85].Power);
            Assert.Equal(450, r.LoadItemData()[r.GetItemIndex()[17].DataIndex].Price);
            MachineTable t = r.LoadMachines()!;
            Assert.Equal(new ushort[] { 85, 86, 87, 88 }, t.Moves[..4]);
            Assert.Equal(table.Arm9Offset, t.Arm9Offset);
            if (shops is not null)
            {
                Gen4Shops s = r.LoadGen4Shops()!;
                Assert.Equal(2, s.Common[0].Badges);
                Assert.Equal(5, s.Common[1].Item);
                Assert.Equal(shops.Specialty.Count, s.Specialty.Count);
                Assert.Equal(new ushort[] { 146, 2 }, s.Specialty[0].Items);
            }

            Assert.True(NdsRom.Load(output).Header.IsCrcValid);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
