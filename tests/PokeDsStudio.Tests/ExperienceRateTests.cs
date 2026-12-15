using PokeDsStudio.Core;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.Tests;

/// <summary>Experience multiplier (recomputed growth curves), on the real ROMs.</summary>
public class ExperienceRateTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    public static TheoryData<string> Roms
    {
        get
        {
            return new() { "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2" };
        }
    }

    [Fact]
    public void Formulas_MatchKnownValues()
    {
        Assert.Equal(1_000_000, ExperienceRate.Formula(ExperienceRate.GrowthRate.MediumFast, 100));
        Assert.Equal(600_000, ExperienceRate.Formula(ExperienceRate.GrowthRate.Erratic, 100));
        Assert.Equal(1_640_000, ExperienceRate.Formula(ExperienceRate.GrowthRate.Fluctuating, 100));
        Assert.Equal(1_059_860, ExperienceRate.Formula(ExperienceRate.GrowthRate.MediumSlow, 100));
        Assert.Equal(9, ExperienceRate.Formula(ExperienceRate.GrowthRate.MediumSlow, 2));
        Assert.Equal(0, ExperienceRate.Formula(ExperienceRate.GrowthRate.Slow, 1));
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void Original_IsRecognizedAsX1(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(ExperienceRate.IsSupported(p));
        // The formulas exactly reproduce the game's tables.
        Assert.Equal(ExperienceRate.OriginalPercent, ExperienceRate.GetPercent(p));
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void SetPercent_RoundTrips(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        string file = ExperienceRate.FindPath(p)!;
        byte[] original = (byte[])p.Rom.GetFile(file).Clone();

        Assert.False(ExperienceRate.SetPercent(p, 100));
        Assert.True(ExperienceRate.SetPercent(p, 200));
        var reloaded = RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
        Assert.Equal(200, ExperienceRate.GetPercent(reloaded));
        // Level 100 of the Medium Fast curve: 500,000 instead of 1,000,000.
        Assert.Equal(500_000u, ExperienceRate.Table(ExperienceRate.GrowthRate.MediumFast, 200)[100]);

        Assert.True(ExperienceRate.SetPercent(reloaded, 100));
        Assert.Equal(original, reloaded.Rom.GetFile(file));
    }

    [Fact]
    public void Tables_StayStrictlyIncreasing()
    {
        foreach (ExperienceRate.GrowthRate rate in Enum.GetValues<ExperienceRate.GrowthRate>())
        {
            foreach (int percent in ExperienceRate.SupportedPercents)
            {
                uint[] t = ExperienceRate.Table(rate, percent);
                Assert.Equal(0u, t[1]);
                for (int l = 2; l <= 100; l++)
                {
                    Assert.True(t[l] > t[l - 1], $"{rate} {percent} % niveau {l}");
                }
            }
        }
    }
}
