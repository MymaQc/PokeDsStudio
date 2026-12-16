using PokeDsStudio.Core;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Sound;

namespace PokeDsStudio.Tests;

/// <summary>Zone music and sequence names (SDAT archive), on the real ROMs (POKEDS_ROM_DIR).</summary>
public class MusicTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject Reload(RomProject p)
    {
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    public static TheoryData<string, int, int> Games
    {
        get
        {
            return new()
            {
                // ROM, number of headers, periods per zone
                { "diamond", 559, 2 },
                { "pearl", 559, 2 },
                { "heartgold", 540, 2 },
                { "soulsilver", 540, 2 },
                { "black", 427, 4 },
                { "white", 427, 4 },
                { "black2", 615, 4 },
            };
        }
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Loads_AllZones_WithNamedTracks(string rom, int zones, int slots)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var table = MapMusicTable.Load(p);
        Assert.NotNull(table);
        Assert.Equal(zones, table.Entries.Count);
        Assert.Equal(slots, table.SlotNames.Count);
        Assert.All(table.Entries, e => Assert.Equal(slots, e.Music.Length));
        Assert.True(table.Entries.Count(e => e.Location.Length > 0) > zones * 9 / 10, "location names");

        var sdat = SdatInfo.Load(p);
        Assert.NotNull(sdat);
        Assert.True(sdat.HasNames);
        var bgm = sdat.BgmTracks().ToHashSet();
        Assert.True(bgm.Count > 150, $"{bgm.Count} musiques");
        // All zone music tracks are named tracks (no fanfare).
        foreach (MapMusicEntry e in table.Entries)
        {
            foreach (int m in e.Music)
            {
                Assert.Contains(m, bgm);
                Assert.StartsWith("SEQ_", sdat.Name(m));
            }
        }

        Assert.DoesNotContain(bgm, sdat.IsFanfare);
        Assert.Equal("SEQ_DUMMY", sdat.Name(1000).Replace("SEQ_BGM_DUMMY", "SEQ_DUMMY"));
    }

    [Theory]
    [InlineData("diamond", "Twinleaf Town", "SEQ_TOWN01_D", "SEQ_TOWN01_N")]
    [InlineData("pearl", "Twinleaf Town", "SEQ_TOWN01_D", "SEQ_TOWN01_N")]
    [InlineData("heartgold", "New Bark Town", "SEQ_GS_T_WAKABA", "SEQ_GS_T_WAKABA")]
    [InlineData("soulsilver", "New Bark Town", "SEQ_GS_T_WAKABA", "SEQ_GS_T_WAKABA")]
    [InlineData("black", "Nuvema Town", "SEQ_BGM_T_01", "SEQ_BGM_T_01")]
    [InlineData("white", "Nuvema Town", "SEQ_BGM_T_01", "SEQ_BGM_T_01")]
    [InlineData("black2", "Aspertia City", "SEQ_BGM_SW_C_12", "SEQ_BGM_SW_C_12")]
    public void StartingTown_HasItsTheme(string rom, string town, string first, string second)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        MapMusicTable table = MapMusicTable.Load(p)!;
        SdatInfo sdat = SdatInfo.Load(p)!;
        MapMusicEntry zone = table.Entries.First(e => e.Location == town);
        Assert.Equal(first, sdat.Name(zone.Music[0]));
        Assert.Equal(second, sdat.Name(zone.Music[1]));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void UnchangedSave_IsByteIdentical(string rom, int zones, int slots)
    {
        _ = (zones, slots);
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] before = p.Rom.ContentHash();
        MapMusicTable table = MapMusicTable.Load(p)!;
        table.Save(p);
        p.Flush();
        Assert.Equal(before, p.Rom.ContentHash());
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Edit_Save_Reload(string rom, int zones, int slots)
    {
        _ = slots;
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        SdatInfo sdat = SdatInfo.Load(p)!;
        MapMusicTable table = MapMusicTable.Load(p)!;
        int battle = sdat.BgmTracks().First(id => sdat.Name(id).Contains("VS_") || sdat.Name(id).Contains("BA_"));
        MapMusicEntry first = table.Entries.First(e => e.Location.Length > 0 && e.Music[0] > 1002);
        MapMusicEntry last = table.Entries[^1];
        Assert.NotEqual(first.Zone, last.Zone);
        Assert.NotEqual(battle, first.Music[0]);
        Assert.NotEqual(battle, last.Music[^1]);
        first.Music[0] = battle;
        last.Music[^1] = battle;
        Assert.True(table.IsModified);
        table.Save(p);
        Assert.False(table.IsModified);

        RomProject reloaded = Reload(p);
        MapMusicTable again = MapMusicTable.Load(reloaded)!;
        Assert.Equal(zones, again.Entries.Count);
        Assert.Equal(battle, again.Entries[first.Zone].Music[0]);
        Assert.Equal(battle, again.Entries[^1].Music[^1]);
        Assert.Equal(first.Original[1], again.Entries[first.Zone].Music[1]);
        // Only these two zones changed.
        MapMusicTable original = MapMusicTable.Load(RomProject.Open(path))!;
        int changedZones = original.Entries.Zip(again.Entries).Count(x => !x.First.Music.SequenceEqual(x.Second.Music));
        Assert.Equal(2, changedZones);

        // The comparison with the original ROM reports them in the "Musique" group.
        List<DiffGroup> groups = RomDiff.Compare(RomProject.Open(path), reloaded);
        DiffGroup music = Assert.Single(groups, g => g.Name == "Musique");
        Assert.Contains(music.Entries, e => e.Changes.Any(c => c.Contains(sdat.Name(battle))));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Randomizer_Off_IsByteIdentical(string rom, int zones, int slots)
    {
        _ = (zones, slots);
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] before = p.Rom.ContentHash();
        var step = new MapMusicStep();
        var settings = new RandomizerSettings { Seed = 5 };
        Assert.False(step.IsEnabled(settings));
        // Default settings: no step runs, the ROM stays identical.
        new Randomizer().Run(p, settings);
        p.Flush();
        Assert.Equal(before, p.Rom.ContentHash());
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Shuffle_IsOneToOne_AndDeterministic(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var settings = new RandomizerSettings { Seed = 1234, MapMusic = MusicMode.ShuffleMapMusic };
        MapMusicTable original = MapMusicTable.Load(RomProject.Open(path))!;

        RomProject Run()
        {
            var p = RomProject.Open(path);
            new Randomizer().Run(p, settings);
            p.Flush();
            return p;
        }

        RomProject a = Run();
        RomProject b = Run();
        Assert.Equal(a.Rom.ContentHash(), b.Rom.ContentHash());

        MapMusicTable after = MapMusicTable.Load(Reload(a))!;
        Assert.Equal(original.Entries.Count, after.Entries.Count);
        // Same set of tracks before → same set after (a town keeps a single theme),
        // and two different sets never merge.
        var map = new Dictionary<string, string>();
        var reverse = new Dictionary<string, string>();
        int changed = 0;
        foreach ((MapMusicEntry o, MapMusicEntry n) in original.Entries.Zip(after.Entries))
        {
            string ko = string.Join(',', o.Music);
            string kn = string.Join(',', n.Music);
            if (ko != kn)
            {
                changed++;
            }

            if (map.TryGetValue(ko, out string? prev))
            {
                Assert.Equal(prev, kn);
            }

            map[ko] = kn;
            if (reverse.TryGetValue(kn, out string? prevO))
            {
                Assert.Equal(prevO, ko);
            }

            reverse[kn] = ko;
            // Silent zones or zones without music: unchanged.
            if (o.Music.Any(m => m <= 1002))
            {
                Assert.Equal(ko, kn);
            }
        }

        Assert.True(changed > original.Entries.Count / 2, $"{changed} areas changed");
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void Random_UsesOnlyMapTracks(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        MapMusicTable original = MapMusicTable.Load(RomProject.Open(path))!;
        var units = original.Entries.Select(e => string.Join(',', e.Music)).ToHashSet();
        var p = RomProject.Open(path);
        RandomizerResult result = new Randomizer().Run(p, new RandomizerSettings { Seed = 99, MapMusic = MusicMode.Random });
        MapMusicTable after = MapMusicTable.Load(Reload(p))!;
        Assert.All(after.Entries, e => Assert.Contains(string.Join(',', e.Music), units));
        Assert.True(original.Entries.Zip(after.Entries).Count(x => !x.First.Music.SequenceEqual(x.Second.Music)) > 100);
        Assert.Contains("Musique des zones", result.Log.ToString());
    }

    [Fact]
    public void Sdat_ParsesSyntheticArchive()
    {
        // Minimal SDAT: SYMB with 2 names, INFO with 2 sequences (the 1st one empty).
        byte[] d = new byte[0x100];
        "SDAT"u8.CopyTo(d);
        void W32(int o, int v)
        {
            BitConverter.GetBytes(v).CopyTo(d, o);
        }

        void W16(int o, int v)
        {
            BitConverter.GetBytes((ushort)v).CopyTo(d, o);
        }

        W32(0x10, 0x40);
        W32(0x18, 0x90);
        "SYMB"u8.CopyTo(d.AsSpan(0x40));
        W32(0x48, 0x28);              // SEQ list at SYMB+0x28
        W32(0x68, 2);
        W32(0x6C, 0);
        W32(0x70, 0x34);
        "SEQ_TEST"u8.CopyTo(d.AsSpan(0x74));
        "INFO"u8.CopyTo(d.AsSpan(0x90));
        W32(0x98, 0x28);              // SEQ list at INFO+0x28
        W32(0xB8, 2);
        W32(0xBC, 0);
        W32(0xC0, 0x34);
        W16(0xC4, 7);
        W16(0xC8, 42);
        d[0xCA] = 100;
        d[0xCD] = 1;
        var sdat = SdatInfo.Parse(d);
        Assert.Equal(2, sdat.Sequences.Count);
        Assert.Null(sdat.Sequences[0]);
        Assert.Equal(new SoundSequence(1, "SEQ_TEST", 7, 42, 100, 1), sdat.Sequences[1]);
        Assert.Equal("Séquence 0", sdat.Name(0));
        Assert.Equal("SEQ_TEST", sdat.Name(1));
    }
}
