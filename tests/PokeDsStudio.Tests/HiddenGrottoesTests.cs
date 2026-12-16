using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

public class HiddenGrottoesTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    public void OtherGames_HaveNoGrottoes(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        Assert.Null(HiddenGrottoes.Load(RomProject.Open(path)));
    }

    [Fact]
    public void Black2_ReadsKnownData_AndRoundTrips()
    {
        if (Rom("black2") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        HiddenGrottoes data = HiddenGrottoes.Load(p)!;
        Assert.Equal(20, data.Grottoes.Count);
        Assert.Equal(["Blanc 2", "Noir 2"], [HiddenGrottoes.VersionName(0), HiddenGrottoes.VersionName(1)]);
        // Grotto 1: Dunsparce (206), Herdier (507), Marill (183); levels 10 to 15.
        HiddenGrottoes.Grotto first = data.Grottoes[0];
        Assert.All(first.Groups[0, 0].Slots, s => Assert.Equal(206, s.Species));
        Assert.All(first.Groups[0, 1].Slots, s => Assert.Equal(507, s.Species));
        Assert.All(first.Groups[0, 2].Slots, s => Assert.Equal(183, s.Species));
        Assert.All(first.Groups[0, 0].Slots, s =>
        {
            Assert.Equal(10, s.MinLevel);
            Assert.Equal(15, s.MaxLevel);
        });
        // All species are valid.
        foreach (HiddenGrottoes.Grotto g in data.Grottoes)
        {
            foreach (HiddenGrottoes.Group grp in g.Groups)
            {
                Assert.All(grp.Slots, s => Assert.InRange(s.Species, 1, 649));
            }
        }

        byte[] before = p.Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]);
        data.Save(p);
        p.Flush();
        Assert.Equal(before, p.Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]));
    }

    [Fact]
    public void Black2_Randomized_SavedAndCompared()
    {
        if (Rom("black2") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        HiddenGrottoes original = HiddenGrottoes.Load(p)!;
        RandomizerResult result = new Randomizer().Run(p, new RandomizerSettings
        {
            Seed = 7,
            ShouldRandomizeHiddenGrottoes = true,
            ShouldExcludeWildLegendaries = true,
            WildLevelPercent = 150,
        });
        string tmp = Path.Combine(Path.GetTempPath(), $"grotto-{Guid.NewGuid():N}.nds");
        try
        {
            p.Save(tmp);
            HiddenGrottoes after = HiddenGrottoes.Load(RomProject.Open(tmp))!;
            int changed = 0;
            for (int g = 0; g < 20; g++)
            {
                for (int v = 0; v < HiddenGrottoes.Versions; v++)
                {
                    for (int k = 0; k < HiddenGrottoes.Groups; k++)
                    {
                        (HiddenGrottoes.Slot[] o, HiddenGrottoes.Slot[] n) = (original.Grottoes[g].Groups[v, k].Slots, after.Grottoes[g].Groups[v, k].Slots);
                        for (int i = 0; i < 4; i++)
                        {
                            Assert.False(RandomizerContext.IsLegendary(n[i].Species));
                            if (n[i].Species != o[i].Species)
                            {
                                changed++;
                            }

                            Assert.Equal(Math.Clamp((int)Math.Round(o[i].MinLevel * 1.5), 1, 100), n[i].MinLevel);
                            // Two slots that are identical in the original stay identical.
                            for (int j = 0; j < i; j++)
                            {
                                if (o[i].Species == o[j].Species)
                                {
                                    Assert.Equal(n[j].Species, n[i].Species);
                                }
                            }
                        }
                    }
                }
            }

            Assert.True(changed > 400, $"{changed} slots changed");
            Assert.Contains("Trouée 1 :", result.Log.ToString());

            List<DiffGroup> groups = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), RomProject.Open(tmp));
            DiffGroup grottoes = Assert.Single(groups, x => x.Name == "Trouées Cachées");
            Assert.Equal(20, grottoes.Entries.Count(e => e.Changes.Count > 0));
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    [Fact]
    public void Off_LeavesGrottoesUntouched()
    {
        if (Rom("black2") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 7, WildPokemon = WildPokemonMode.Random });
        p.Flush();
        Assert.Equal(RomProject.Open(path).Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]), p.Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]));
    }
}
