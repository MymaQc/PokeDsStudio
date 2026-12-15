using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

public class HiddenGrottoesTests
{
    private static string? Rom(string name)
    {
        var dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        var path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("heartgold")]
    [InlineData("black")]
    public void OtherGames_HaveNoGrottoes(string rom)
    {
        if (Rom(rom) is not { } path)
            return;
        Assert.Null(HiddenGrottoes.Load(RomProject.Open(path)));
    }

    [Fact]
    public void Black2_ReadsKnownData_AndRoundTrips()
    {
        if (Rom("black2") is not { } path)
            return;
        var p = RomProject.Open(path);
        var data = HiddenGrottoes.Load(p)!;
        Assert.Equal(20, data.Grottoes.Count);
        // Grotto 1: Dunsparce (206), Herdier (507), Marill (183); levels 10 to 15.
        var first = data.Grottoes[0];
        Assert.All(first.Groups[0, 0].Slots, s => Assert.Equal(206, s.Species));
        Assert.All(first.Groups[0, 1].Slots, s => Assert.Equal(507, s.Species));
        Assert.All(first.Groups[0, 2].Slots, s => Assert.Equal(183, s.Species));
        Assert.All(first.Groups[0, 0].Slots, s => { Assert.Equal(10, s.MinLevel); Assert.Equal(15, s.MaxLevel); });
        // All species are valid.
        foreach (var g in data.Grottoes)
            foreach (var grp in g.Groups)
                Assert.All(grp.Slots, s => Assert.InRange(s.Species, 1, 649));

        var before = p.Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]);
        data.Save(p);
        p.Flush();
        Assert.Equal(before, p.Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]));
    }

    [Fact]
    public void Black2_Randomized_SavedAndCompared()
    {
        if (Rom("black2") is not { } path)
            return;
        var p = RomProject.Open(path);
        var original = HiddenGrottoes.Load(p)!;
        var result = new Randomizer().Run(p, new RandomizerSettings
        {
            Seed = 7, RandomizeHiddenGrottoes = true, WildNoLegendaries = true, WildLevelPercent = 150,
        });
        var tmp = Path.Combine(Path.GetTempPath(), $"grotto-{Guid.NewGuid():N}.nds");
        try
        {
            p.Save(tmp);
            var after = HiddenGrottoes.Load(RomProject.Open(tmp))!;
            int changed = 0;
            for (int g = 0; g < 20; g++)
                for (int v = 0; v < HiddenGrottoes.Versions; v++)
                    for (int k = 0; k < HiddenGrottoes.Groups; k++)
                    {
                        var (o, n) = (original.Grottoes[g].Groups[v, k].Slots, after.Grottoes[g].Groups[v, k].Slots);
                        for (int i = 0; i < 4; i++)
                        {
                            Assert.False(RandomizerContext.IsLegendary(n[i].Species));
                            if (n[i].Species != o[i].Species) changed++;
                            Assert.Equal(Math.Clamp((int)Math.Round(o[i].MinLevel * 1.5), 1, 100), n[i].MinLevel);
                            // Two slots that are identical in the original stay identical.
                            for (int j = 0; j < i; j++)
                                if (o[i].Species == o[j].Species)
                                    Assert.Equal(n[j].Species, n[i].Species);
                        }
                    }
            Assert.True(changed > 400, $"{changed} slots changed");
            Assert.Contains("Trouée 1 :", result.Log.ToString());

            var groups = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), RomProject.Open(tmp));
            var grottoes = Assert.Single(groups, x => x.Name == "Trouées Cachées");
            Assert.Equal(20, grottoes.Entries.Count(e => e.Changes.Count > 0));
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void Off_LeavesGrottoesUntouched()
    {
        if (Rom("black2") is not { } path)
            return;
        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 7, WildPokemon = WildPokemonMode.Random });
        p.Flush();
        Assert.Equal(RomProject.Open(path).Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]), p.Rom.GetFile(p.Paths[GameFile.HiddenGrottoes]));
    }
}
