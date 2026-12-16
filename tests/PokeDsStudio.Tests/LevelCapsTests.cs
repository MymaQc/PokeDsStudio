using PokeDsStudio.Core;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.Tests;

/// <summary>Level caps by badge count (Gen 4 code tweak), on the real ROMs.</summary>
public class LevelCapsTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    [Theory]
    [InlineData("diamond", 9)]
    [InlineData("pearl", 9)]
    [InlineData("heartgold", 17)]
    [InlineData("soulsilver", 17)]
    public void Gen4_InstallUpdateUninstall_RoundTrips(string name, int count)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(LevelCaps.IsSupported(p));
        Assert.Equal(count, LevelCaps.CapCount(p));
        Assert.Null(LevelCaps.GetCaps(p));

        // Default values: one per badge count, increasing, within [1, 100].
        int[] defaults = LevelCaps.DefaultCaps(p);
        Assert.Equal(count, defaults.Length);
        Assert.All(defaults, c => Assert.InRange(c, 1, LevelCaps.MaxLevel));
        for (int i = 1; i < defaults.Length; i++)
        {
            Assert.True(defaults[i] >= defaults[i - 1]);
        }

        // Set, then read back after saving.
        LevelCaps.SetCaps(p, defaults);
        RomProject q = Reload(p);
        Assert.Equal(defaults, LevelCaps.GetCaps(q));

        // Updating the table only.
        int[] other = [.. defaults.Select((c, i) => Math.Min(LevelCaps.MaxLevel, 10 + i))];
        LevelCaps.SetCaps(q, other);
        RomProject r = Reload(q);
        Assert.Equal(other, LevelCaps.GetCaps(r));

        // Removal: the tweak disappears and the game is still recognized.
        LevelCaps.SetCaps(r, null);
        RomProject u = Reload(r);
        Assert.Null(LevelCaps.GetCaps(u));
        Assert.True(LevelCaps.IsSupported(u));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    public void Gen4_RejectsWrongCaps(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.Throws<ArgumentException>(() => LevelCaps.SetCaps(p, [10, 20]));
        Assert.Throws<ArgumentOutOfRangeException>(() => LevelCaps.SetCaps(p, [.. Enumerable.Repeat(0, LevelCaps.CapCount(p))]));
        Assert.Null(LevelCaps.GetCaps(p));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    public void RandomizerStep_InstallsCaps_DefaultAndCustom(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, HasLevelCaps = true });
        Assert.Equal(LevelCaps.DefaultCaps(p), LevelCaps.GetCaps(p));

        var p2 = RomProject.Open(path);
        int[] custom = [.. Enumerable.Range(0, LevelCaps.CapCount(p2)).Select(i => 5 + i)];
        new Randomizer().Run(p2, new RandomizerSettings { Seed = 1, HasLevelCaps = true, LevelCapsCustom = custom });
        Assert.Equal(custom, LevelCaps.GetCaps(Reload(p2)));
    }

    [Theory]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Gen5_InstallUpdateUninstall_RestoresOriginalCode(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(LevelCaps.IsSupported(p));
        Assert.Equal(9, LevelCaps.CapCount(p));
        Assert.Null(LevelCaps.GetCaps(p));
        LevelCaps.Gen5Sites s = Assert.IsType<LevelCaps.Gen5Sites>(LevelCaps.Find(p));
        p.Rom.DecompressArm9();
        byte[] arm9 = p.Rom.Arm9.ToArray();
        byte[] ov = p.Rom.GetOverlay(s.Overlay).ToArray();

        // Default values read from the trainers (Gym Leaders then League): increasing, within [1, 100].
        int[] defaults = LevelCaps.DefaultCaps(p);
        Assert.Equal(9, defaults.Length);
        Assert.InRange(defaults[0], 10, 20);
        Assert.InRange(defaults[8], 45, 65);
        for (int i = 1; i < defaults.Length; i++)
        {
            Assert.True(defaults[i] >= defaults[i - 1]);
        }

        LevelCaps.SetCaps(p, defaults);
        RomProject q = Reload(p);
        Assert.Equal(defaults, LevelCaps.GetCaps(q));
        // The original functions are found again through the redirected calls.
        LevelCaps.Gen5Sites sq = Assert.IsType<LevelCaps.Gen5Sites>(LevelCaps.Find(q));
        Assert.Equal((s.GetValue, s.ExpAt, s.FormOffset, s.CountBadges, s.Setup, s.Level), (sq.GetValue, sq.ExpAt, sq.FormOffset, sq.CountBadges, sq.Setup, sq.Level));
        Assert.Equal(s.ItcmLo, sq.Block!.Address);
        Assert.True(sq.Block.Size % 4 == 0 && sq.Block.Size < 0x100);

        int[] other = [5, 10, 15, 20, 25, 30, 35, 40, 100];
        LevelCaps.SetCaps(q, other);
        RomProject r = Reload(q);
        Assert.Equal(other, LevelCaps.GetCaps(r));

        LevelCaps.SetCaps(r, null);
        RomProject u = Reload(r);
        Assert.Null(LevelCaps.GetCaps(u));
        Assert.True(LevelCaps.IsSupported(u));
        u.Rom.DecompressArm9();
        Assert.Equal(arm9, u.Rom.Arm9);
        Assert.Equal(ov, u.Rom.GetOverlay(s.Overlay));
    }

    [Theory]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Gen5_RandomizerStep_InstallsCaps(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 1, HasLevelCaps = true });
        Assert.Equal(LevelCaps.DefaultCaps(p), LevelCaps.GetCaps(Reload(p)));
    }
}
