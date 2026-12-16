using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Text;

namespace PokeDsStudio.Tests;

/// <summary>Readable comparison between the original ROM and the project, on the real ROMs.</summary>
public class RomDiffTests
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

    [Theory]
    [MemberData(nameof(Roms))]
    public void UnchangedProject_HasNoDifferences(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        List<DiffGroup> diff = RomDiff.Compare(RomProject.Open(path), RomProject.Open(path));
        Assert.Empty(diff);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void Changes_AreListedWithGameNames(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<PokemonPersonal> personal = p.LoadPersonal();
        personal[25].BaseStats[0] = 99; // Pikachu's HP
        p.SavePersonal([personal[25]]);
        new Randomizer().Run(p, new RandomizerSettings { Seed = 5, TrainerPokemon = TrainerPokemonMode.Random, ShinyOdds = 512 });

        List<DiffGroup> diff = RomDiff.Compare(RomProject.Open(path), p);
        Assert.DoesNotContain(diff, g => g.Name.StartsWith("⚠"));
        DiffGroup pokemon = diff.Single(g => g.Name == "Pokémon");
        DiffEntry pikachu = Assert.Single(pokemon.Entries);
        Assert.Equal(25, pikachu.Species);
        Assert.Contains("PV : 35 → 99", pikachu.Changes);
        Assert.Contains(diff, g => g.Name == "Dresseurs" && g.Entries.Count > 50);
        Assert.Contains(diff.Single(g => g.Name == "Retouches du jeu").Entries[0].Changes, c => c.Contains("1 sur 512"));
    }
}

/// <summary>Check for dialogues that are too long (game font).</summary>
public class DialogueOverflowValidationTests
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
    [InlineData("black2")]
    [InlineData("white2")]
    public void LongDialogue_IsReported_OriginalIsNot(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.DoesNotContain(RomValidator.Validate(p), i => i.Module == "Textes");

        GameFile file = p.Has(Core.Games.GameFile.TextStory) ? Core.Games.GameFile.TextStory : Core.Games.GameFile.TextSystem;
        GameFont font = Core.Text.GameFont.Load(p)!;
        for (int b = 0; ; b++)
        {
            TextBank bank = p.GetText(b, file);
            int line = bank.Lines.FindIndex(l => l.Contains(@"\r") || l.Contains(@"\f"));
            if (line < 0)
            {
                continue;
            }

            bank.Lines[line] = "Ceci est une phrase beaucoup trop longue pour tenir dans la boîte de dialogue du jeu\\rFin.";
            p.MarkTextDirty(b, file);
            break;
        }

        ValidationIssue issue = Assert.Single(RomValidator.Validate(p), i => i.Module == "Textes");
        Assert.Equal(ValidationSeverity.Warning, issue.Severity);
    }
}
