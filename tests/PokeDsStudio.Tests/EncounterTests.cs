using System.Buffers.Binary;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Wild encounters: codec (synthetic data) and real ROMs (POKEDS_ROM_DIR).</summary>
public class EncounterTests
{
    // ------------------------------------------------------------------ Synthetic data

    private static byte[] RandomBytes(int length, int seed)
    {
        byte[] data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Theory]
    [InlineData(GameFamily.DiamondPearl, EncounterCodec.DpptSize, 1)]
    [InlineData(GameFamily.Platinum, EncounterCodec.DpptSize, 1)]
    [InlineData(GameFamily.HeartGoldSoulSilver, EncounterCodec.HgssSize, 1)]
    [InlineData(GameFamily.BlackWhite, EncounterCodec.Gen5SeasonSize, 1)]
    [InlineData(GameFamily.BlackWhite, EncounterCodec.Gen5SeasonSize * 4, 4)]
    [InlineData(GameFamily.Black2White2, EncounterCodec.Gen5SeasonSize * 4, 4)]
    public void RoundTripIsByteExact(GameFamily family, int size, int tables)
    {
        for (int seed = 0; seed < 20; seed++)
        {
            byte[] data = RandomBytes(size, seed);
            EncounterZone zone = EncounterCodec.Read(family, 0, data);
            Assert.Equal(tables, zone.Tables.Count);
            Assert.Equal(data, EncounterCodec.Write(family, zone));
        }
    }

    [Fact]
    public void ReadAndWriteDpptFields()
    {
        byte[] data = new byte[EncounterCodec.DpptSize];
        EncounterZone zone = EncounterCodec.Read(GameFamily.DiamondPearl, 0, data);
        List<EncounterSection> sections = zone.Tables[0].Sections;
        EncounterSection grass = sections.Single(s => s.Kind == EncounterKind.Grass);
        Assert.Equal(12, grass.Slots.Count);
        Assert.False(grass.Slots[0].HasLevelRange);
        Assert.Equal(20, grass.Slots[0].Percent);

        grass.Rate = 30;
        grass.Slots[1].Species = 399;
        grass.Slots[1].MinLevel = 3;
        EncounterSection surf = sections.Single(s => s.Kind == EncounterKind.Surf);
        surf.Slots[0].Species = 54;
        surf.Slots[0].MinLevel = 20;
        surf.Slots[0].MaxLevel = 30;
        sections.Single(s => s.Kind == EncounterKind.PokeRadar).Slots[3].Species = 25;

        byte[] output = EncounterCodec.Write(GameFamily.DiamondPearl, zone);
        Assert.Equal(30, BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(0)));
        Assert.Equal(3, output[4 + 8]);
        Assert.Equal(399, BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(4 + 8 + 4)));
        Assert.Equal(30, output[0xD0]); // max then min
        Assert.Equal(20, output[0xD1]);
        Assert.Equal(54, BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(0xD4)));
        Assert.Equal(25, BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(0x7C + 12)));

        EncounterZone again = EncounterCodec.Read(GameFamily.DiamondPearl, 0, output);
        Assert.Equal(399, again.Tables[0].Sections[0].Slots[1].Species);
        Assert.Equal(30, again.Tables[0].Sections.Single(s => s.Kind == EncounterKind.Surf).Slots[0].MaxLevel);
    }

    [Fact]
    public void HgssGrassLevelsAreShared()
    {
        byte[] data = new byte[EncounterCodec.HgssSize];
        EncounterZone zone = EncounterCodec.Read(GameFamily.HeartGoldSoulSilver, 0, data);
        List<EncounterSection> sections = zone.Tables[0].Sections;
        EncounterSection morning = sections.Single(s => s.Kind == EncounterKind.GrassMorning);
        EncounterSection night = sections.Single(s => s.Kind == EncounterKind.GrassNight);
        Assert.True(morning.Slots[0].HasLevels);
        Assert.False(night.Slots[0].HasLevels);

        morning.Slots[2].MinLevel = 7;
        night.Slots[2].Species = 163;
        night.Slots[2].MinLevel = 99; // ignored: shared levels
        sections.Single(s => s.Kind == EncounterKind.RockSmash).Slots[1].Species = 74;
        sections.Single(s => s.Kind == EncounterKind.Surf).Rate = 10;

        byte[] output = EncounterCodec.Write(GameFamily.HeartGoldSoulSilver, zone);
        Assert.Equal(7, output[0x08 + 2]);
        Assert.Equal(163, BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(0x44 + 4)));
        Assert.Equal(74, BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(0x78 + 4 + 2)));
        Assert.Equal(10, output[1]);

        EncounterZone again = EncounterCodec.Read(GameFamily.HeartGoldSoulSilver, 0, output);
        Assert.Equal(7, again.Tables[0].Sections.Single(s => s.Kind == EncounterKind.GrassNight).Slots[2].MinLevel);
    }

    [Fact]
    public void Gen5SeasonsAndForms()
    {
        byte[] data = new byte[EncounterCodec.Gen5SeasonSize * 4];
        EncounterZone zone = EncounterCodec.Read(GameFamily.BlackWhite, 0, data);
        Assert.Equal(["Printemps", "Été", "Automne", "Hiver"], zone.Tables.Select(t => t.Name));

        EncounterSection winterSurf = zone.Tables[3].Sections.Single(s => s.Kind == EncounterKind.Surf);
        winterSurf.Rate = 10;
        winterSurf.Slots[1].Species = 550;
        winterSurf.Slots[1].Form = 1;
        winterSurf.Slots[1].MinLevel = 20;
        winterSurf.Slots[1].MaxLevel = 25;

        byte[] output = EncounterCodec.Write(GameFamily.BlackWhite, zone);
        int b = 3 * EncounterCodec.Gen5SeasonSize;
        Assert.Equal(10, output[b + 3]);
        Assert.Equal(550 | 1 << 11, BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(b + 0x98 + 4)));
        Assert.Equal(20, output[b + 0x98 + 6]);
        Assert.Equal(25, output[b + 0x98 + 7]);

        EncounterZone again = EncounterCodec.Read(GameFamily.BlackWhite, 0, output);
        EncounterSlot slot = again.Tables[3].Sections.Single(s => s.Kind == EncounterKind.Surf).Slots[1];
        Assert.Equal((550, 1), (slot.Species, slot.Form));
    }

    [Fact]
    public void SlotPercentagesSumTo100()
    {
        foreach ((GameFamily family, int size) in new[]
        {
            (GameFamily.DiamondPearl, EncounterCodec.DpptSize),
            (GameFamily.HeartGoldSoulSilver, EncounterCodec.HgssSize),
            (GameFamily.BlackWhite, EncounterCodec.Gen5SeasonSize),
        })
        {
            EncounterZone zone = EncounterCodec.Read(family, 0, new byte[size]);
            foreach (EncounterSection s in zone.Tables[0].Sections.Where(s => s.Rate is not null))
            {
                Assert.Equal(100, s.Slots.Sum(x => x.Percent));
            }
        }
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
    public void RealRomRoundTripAndNames(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        byte[] arm9Before = (byte[])project.Rom.Arm9.Clone();
        Narc narc = project.GetNarc(GameFile.WildEncounters);

        List<EncounterZone> zones = project.LoadEncounters();
        Assert.Equal(narc.Count, zones.Count);
        foreach (EncounterZone zone in zones)
        {
            Assert.Equal(narc[zone.Index], EncounterCodec.Write(project.Game.Family, zone));
        }

        // No file changes if nothing is modified, and the ARM9 is not touched.
        Assert.Equal(0, project.SaveEncounters(zones));
        Assert.False(project.IsDirty);
        Assert.Equal(arm9Before, project.Rom.Arm9);

        // Almost all zones are linked to a location.
        int named = zones.Count(z => z.LocationNames.Count > 0);
        Assert.True(named >= zones.Count * 3 / 4, $"{named}/{zones.Count} named areas");
        Assert.True(zones.Count(z => z.HasEncounters) > zones.Count / 2);
    }

    private static EncounterZone ZoneNamed(List<EncounterZone> zones, string location)
    {
        return zones.First(z => z.LocationNames.Contains(location) && z.HasEncounters);
    }

    private static HashSet<int> Species(EncounterSection section)
    {
        return section.Slots.Select(s => s.Species).Where(s => s > 0).ToHashSet();
    }

    [Theory]
    [InlineData("diamond", 140)]
    [InlineData("pearl", 140)]
    public void Route201HasStarlyAndBidoof(string rom, int expectedIndex)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        List<EncounterZone> zones = RomProject.Open(path).LoadEncounters();
        EncounterZone zone = ZoneNamed(zones, "Route 201");
        Assert.Equal(expectedIndex, zone.Index);
        EncounterSection grass = zone.Tables[0].Sections.Single(s => s.Kind == EncounterKind.Grass);
        Assert.Equal(new HashSet<int> { 396, 399 }, Species(grass));
        Assert.All(grass.Slots, s => Assert.InRange(s.MinLevel, 2, 3));
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    public void Route29HasPidgeySentretAndHoothootAtNight(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        List<EncounterZone> zones = RomProject.Open(path).LoadEncounters();
        EncounterZone zone = ZoneNamed(zones, "Route 29");
        Assert.Equal(1, zone.Index);
        List<EncounterSection> sections = zone.Tables[0].Sections;
        HashSet<int> morning = Species(sections.Single(s => s.Kind == EncounterKind.GrassMorning));
        HashSet<int> night = Species(sections.Single(s => s.Kind == EncounterKind.GrassNight));
        Assert.Contains(16, morning);   // Pidgey
        Assert.Contains(161, morning);  // Sentret
        Assert.Contains(163, night);    // Hoothoot
        Assert.DoesNotContain(163, morning);
        Assert.All(sections[0].Slots, s => Assert.InRange(s.MinLevel, 2, 4));
    }

    [Theory]
    [InlineData("black", "Route 1", 77)]
    [InlineData("white", "Route 1", 77)]
    public void Route1HasPatratAndLillipup(string rom, string location, int expectedIndex)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        List<EncounterZone> zones = RomProject.Open(path).LoadEncounters();
        EncounterZone zone = ZoneNamed(zones, location);
        Assert.Equal(expectedIndex, zone.Index);
        EncounterSection grass = zone.Tables[0].Sections.Single(s => s.Kind == EncounterKind.Grass);
        Assert.Equal(new HashSet<int> { 504, 506 }, Species(grass));
        Assert.All(grass.Slots, s => Assert.InRange(s.MinLevel, 2, 4));
    }

    [Fact]
    public void Black2Route19HasPatratAndPurrloin()
    {
        if (RomPath("black2") is not { } path)
        {
            return;
        }

        List<EncounterZone> zones = RomProject.Open(path).LoadEncounters();
        EncounterZone zone = ZoneNamed(zones, "Route 19");
        HashSet<int> grass = Species(zone.Tables[0].Sections.Single(s => s.Kind == EncounterKind.Grass));
        Assert.Contains(504, grass); // Patrat
        Assert.Contains(509, grass); // Purrloin
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    public void EditedEncountersSurviveSaveAndReload(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<EncounterZone> zones = project.LoadEncounters(shouldIncludeLocationNames: false);
        EncounterZone zone = zones.First(z => z.HasEncounters);
        EncounterSlot slot = zone.Tables[0].Sections.First(s => !s.IsEmpty).Slots[0];
        slot.Species = 25;
        if (slot.HasLevels)
        {
            slot.MinLevel = slot.MaxLevel = 42;
        }

        Assert.Equal(1, project.SaveEncounters(zones));
        string output = Path.Combine(Path.GetTempPath(), $"pokeds-enc-{Guid.NewGuid():N}.nds");
        try
        {
            project.Save(output);
            List<EncounterZone> reloaded = RomProject.Open(output).LoadEncounters(shouldIncludeLocationNames: false);
            EncounterSlot again = reloaded[zone.Index].Tables[0].Sections.First(s => !s.IsEmpty).Slots[0];
            Assert.Equal(25, again.Species);
            if (slot.HasLevels)
            {
                Assert.Equal(42, again.MinLevel);
            }
            // The other zones are untouched.
            for (int i = 0; i < zones.Count; i++)
            {
                if (i != zone.Index)
                {
                    Assert.Equal(EncounterCodec.Write(project.Game.Family, zones[i]),
                        EncounterCodec.Write(project.Game.Family, reloaded[i]));
                }
            }
        }
        finally
        {
            File.Delete(output);
        }
    }
}
