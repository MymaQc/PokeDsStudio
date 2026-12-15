using PokeDsStudio.Core;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

/// <summary>
/// Regression: updating the starter texts crashed (IndexOf = -1) when a new starter had
/// the name of an old one, with this seed and these settings on HeartGold and Black.
/// </summary>
public class StartersRegressionTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("black")]
    public void RandomThreeStageStarters_DoNotCrash(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        new Randomizer().Run(p, new RandomizerSettings
        {
            Seed = 20261214,
            Types = TypesMode.Random,
            BaseStats = BaseStatsMode.Shuffle,
            Evolutions = EvolutionsMode.RandomSimilarStrength,
            ShouldFixImpossibleEvolutions = true,
            Movesets = MovesetsMode.PreferSameType,
            Starters = StartersMode.RandomThreeStage,
        });
        Assert.Equal(3, Starters.Load(p)!.Length);
    }
}
