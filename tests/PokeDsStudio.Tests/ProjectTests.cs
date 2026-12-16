using PokeDsStudio.Core;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>History (undo/redo) and .pdsproj project files, on the real ROMs.</summary>
public class ProjectTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static void Edit(RomProject p, string newName, byte hp)
    {
        p.GetText(p.TextBanks.PokemonNames).Lines[25] = newName;
        p.MarkTextDirty(p.TextBanks.PokemonNames);
        List<PokemonPersonal> personal = p.LoadPersonal();
        personal[25].BaseStats[0] = hp;
        p.SavePersonal([personal[25]]);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void History_UndoRedo_RestoresExactState(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        string originalName = p.PokemonNames[25];
        byte originalHp = p.LoadPersonal()[25].BaseStats[0];
        var history = new RomHistory(p);

        // Rewriting identical data (which the editors do on every validation) is not a change.
        p.SavePersonal(p.LoadPersonal());
        p.MarkTextDirty(p.TextBanks.PokemonNames);
        Assert.False(history.Commit(p, "rien"));

        Edit(p, "Zappy", 123);
        Assert.True(history.Commit(p, "Pikachu changed"));
        Assert.True(history.Current.Size < 16 * 1024 * 1024, "a history point only keeps the changed files");
        Edit(p, "Zappy2", 200);
        Assert.True(history.Commit(p, "encore"));
        Assert.Equal(3, history.Count);
        Assert.Equal("encore", history.UndoLabel);

        RomProject undone = history.Undo();
        Assert.Equal("Zappy", undone.PokemonNames[25]);
        Assert.Equal(123, undone.LoadPersonal()[25].BaseStats[0]);

        RomProject first = history.Undo();
        Assert.Equal(originalName, first.PokemonNames[25]);
        Assert.Equal(originalHp, first.LoadPersonal()[25].BaseStats[0]);
        Assert.False(history.CanUndo);

        RomProject redone = history.Redo();
        Assert.Equal("Zappy", redone.PokemonNames[25]);

        // A new change after an undo discards the "to redo" branch.
        Edit(redone, "Bzzt", 50);
        Assert.True(history.Commit(redone, "branche"));
        Assert.False(history.CanRedo);
        Assert.Equal(3, history.Count);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void ProjectFile_RoundTrip_GivesIdenticalRom(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        string dir = Path.Combine(Path.GetTempPath(), "pokeds_project_" + name);
        Directory.CreateDirectory(dir);
        try
        {
            // A real randomization touches many files, the ARM9 and overlays.
            var p = RomProject.Open(path);
            new Randomizer().Run(p, new RandomizerSettings
            {
                Seed = 7,
                BaseStats = BaseStatsMode.RandomKeepTotal,
                TmMoves = TmMovesMode.Random,
                Starters = StartersMode.Random,
                TrainerPokemon = TrainerPokemonMode.Random,
                WildPokemon = WildPokemonMode.Random,
            });
            Edit(p, "Zappy", 99);
            string expectedRom = Path.Combine(dir, "expected.nds");
            p.Save(expectedRom);

            string projectPath = Path.Combine(dir, "test" + ProjectFile.Extension);
            ProjectManifest manifest = ProjectFile.Save(projectPath, p, notes: "test note");
            Assert.Equal(p.Game.GameCode, manifest.GameCode);
            Assert.True(manifest.ModifiedFileCount > 0);
            Assert.True(new FileInfo(projectPath).Length < 40 * 1024 * 1024, "the project does not contain the ROM");

            (RomProject opened, ProjectManifest readManifest) = ProjectFile.Open(projectPath);
            Assert.Equal("test note", readManifest.Notes);
            Assert.Equal("Zappy", opened.PokemonNames[25]);
            string actualRom = Path.Combine(dir, "actual.nds");
            opened.Save(actualRom);
            Assert.True(RomTestTools.FileHash(expectedRom) == RomTestTools.FileHash(actualRom),
                "the ROM rebuilt from the project must be identical byte for byte");

            // The history of an opened project starts from the project's state, not from the clean ROM.
            var history = new RomHistory(opened);
            Assert.False(history.Commit(opened, "rien"));

            // Source ROM missing or different: explicit errors.
            Assert.Throws<SourceRomNotFoundException>(() => ProjectFile.Open(projectPath, Path.Combine(dir, "absente.nds")));
            Assert.Throws<SourceRomMismatchException>(() => ProjectFile.Open(projectPath, expectedRom));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Validator_CleanRomHasNoError_BrokenDataIsReported(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        List<ValidationIssue> clean = RomValidator.Validate(p);
        Assert.DoesNotContain(clean, i => i.Severity == ValidationSeverity.Error);
        Assert.Contains(clean, i => i.Module == "Pokédex");

        // After a "Chaos total" randomization, still no errors.
        new Randomizer().Run(p, RandomizerPresets.Apply(RandomizerPresets.All.First(x => x.Name == "Chaos total"), 99));
        Assert.DoesNotContain(RomValidator.Validate(p), i => i.Severity == ValidationSeverity.Error);

        // Deliberately broken data.
        List<Trainer> trainers = p.LoadTrainers();
        Trainer victim = trainers.First(t => t.Team.Count > 0);
        victim.Team[0].Species = 9999;
        p.SaveTrainers(trainers);
        List<Learnset> learnsets = p.LoadLearnsets();
        learnsets[25].Entries.Clear();
        p.SaveLearnsets(learnsets);
        p.GetText(p.TextBanks.PokemonNames).Lines[25] = "Pikachuuuuuuuu";
        p.MarkTextDirty(p.TextBanks.PokemonNames);

        List<ValidationIssue> broken = RomValidator.Validate(p);
        Assert.Contains(broken, i => i.Severity == ValidationSeverity.Error && i.Module == "Dresseurs");
        Assert.Contains(broken, i => i.Severity == ValidationSeverity.Error && i.Module == "Attaques apprises");
        Assert.Contains(broken, i => i.Severity == ValidationSeverity.Warning && i.Module == "Noms");
        Assert.Equal(ValidationSeverity.Error, broken[0].Severity); // errors first
    }
}
