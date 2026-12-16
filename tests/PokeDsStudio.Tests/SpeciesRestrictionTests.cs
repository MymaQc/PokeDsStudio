using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>Randomizer species restrictions ("Gen 1 uniquement", "Monotype"), on the real ROMs.</summary>
public class SpeciesRestrictionTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RandomizerPreset Preset(string name)
    {
        return RandomizerPresets.All.Single(p => p.Name == name);
    }

    private static IEnumerable<int> WildSpecies(RomProject p)
    {
        return p.LoadEncounters(shouldIncludeLocationNames: false)
            .SelectMany(z => z.Tables).SelectMany(t => t.Sections).SelectMany(s => s.Slots)
            .Select(s => s.Species).Where(s => s > 0);
    }

    private static IEnumerable<int> TrainerSpecies(RomProject p)
    {
        return p.LoadTrainers().SelectMany(t => t.Team).Select(m => (int)m.Species).Where(s => s > 0);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Gen1Only_UsesOnlyKantoSpecies(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        RandomizerSettings settings = RandomizerPresets.Apply(Preset("Pokémon de Gen 1 uniquement"), 1234);
        RandomizerResult result = new Randomizer().Run(p, settings);

        Assert.All(Starters.Load(p)!, s => Assert.InRange(s, 1, 151));
        Assert.All(WildSpecies(p), s => Assert.InRange(s, 1, 151));
        Assert.All(TrainerSpecies(p), s => Assert.InRange(s, 1, 151));
        // "Catch 'em all" within the 151 (excluding legendaries): many different species.
        Assert.True(WildSpecies(p).Distinct().Count() > 100, $"{WildSpecies(p).Distinct().Count()} wild species");
        Assert.Contains("générations : 1", result.Log.ToString());
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black")]
    public void Monotype_UsesOneTypeEverywhere(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        RandomizerSettings settings = RandomizerPresets.Apply(Preset("Monotype"), 99);
        RandomizerResult result = new Randomizer().Run(p, settings);
        List<PokemonPersonal> personal = p.LoadPersonal();
        int type = new[] { 0 }.Concat(Enumerable.Range(1, 17))
            .First(t => Starters.Load(p)!.All(s => personal[s].Type1 == t || personal[s].Type2 == t));

        bool Has(int s)
        {
            return personal[s].Type1 == type || personal[s].Type2 == type;
        }

        Assert.All(WildSpecies(p), s => Assert.True(Has(s), $"#{s}"));
        Assert.All(TrainerSpecies(p), s => Assert.True(Has(s), $"#{s}"));
        Assert.Contains("Monotype : uniquement des Pokémon de type", result.Log.ToString());

        // Same seed: same type (draw independent of the steps).
        var again = RomProject.Open(path);
        new Randomizer().Run(again, settings);
        Assert.Equal(Starters.Load(p), Starters.Load(again));
    }

    [Fact]
    public void NoRestriction_KeepsPreviousResults()
    {
        if (Rom("diamond") is not { } path)
        {
            return;
        }
        // Settings without restriction do not go through the filter: same draws as before it was added.
        var a = RomProject.Open(path);
        var b = RomProject.Open(path);
        RandomizerSettings s1 = RandomizerPresets.Apply(Preset("Découverte"), 42);
        new Randomizer().Run(a, s1);
        new Randomizer().Run(b, s1 with { AllowedGenerations = [1, 2, 3, 4, 5] });
        Assert.Equal(WildSpecies(a), WildSpecies(b));
    }

    [Theory]
    [InlineData("diamond", true)]
    [InlineData("heartgold", true)]
    [InlineData("black2", false)]
    public void Randomizer_AppliesGameTweaks(string rom, bool isGen4)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        RandomizerResult result = new Randomizer().Run(p, new RandomizerSettings
        {
            Seed = 3,
            ExperiencePercent = 200,
            HasInstantText = true,
            HasReusableTms = true,
            HasNationalDexAtStart = true,
        });
        Assert.Equal(200, Core.Tweaks.ExperienceRate.GetPercent(p));
        // Instant text and the National Pokédex also exist in Gen 5; reusable TMs do not (already the case in the
        // game).
        Assert.True(Core.Tweaks.InstantText.IsEnabled(p));
        Assert.Equal(isGen4, Core.Tweaks.ReusableTms.IsEnabled(p));
        Assert.True(Core.Tweaks.NationalDexAtStart.IsEnabled(p));
        Assert.Equal(isGen4 ? 0 : 1, result.Log.Warnings.Count(w => w.Contains("non disponible")));
    }
}
