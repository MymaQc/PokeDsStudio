using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Statics;

namespace PokeDsStudio.Tests;

/// <summary>Command names, links between scripts and maps, ready-made events.</summary>
public class ScriptLibraryTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    [Theory]
    [InlineData(GameFamily.DiamondPearl)]
    [InlineData(GameFamily.Platinum)]
    [InlineData(GameFamily.HeartGoldSoulSilver)]
    [InlineData(GameFamily.BlackWhite)]
    [InlineData(GameFamily.Black2White2)]
    public void Catalog_MatchesTheCommandTable(GameFamily family)
    {
        var catalog = ScriptCatalog.For(family);
        var table = ScriptCommandTable.For(family);
        Assert.InRange(catalog.Commands.Count, 80, 200);
        Assert.Equal(catalog.Commands.Count, catalog.Commands.Select(c => c.Opcode).Distinct().Count());
        foreach (ScriptCommandInfo c in catalog.Commands)
        {
            ScriptParameter[] parameters = table.Parameters(c.Opcode)!;
            Assert.Equal(parameters.Length, c.Arguments.Count);
            (ScriptFlow flow, int target) = table.FlowOf(c.Opcode);
            for (int i = 0; i < parameters.Length; i++)
            {
                // An address is always shown as a line or a movement, and nothing else is.
                ScriptArgumentType expected = flow == ScriptFlow.Movement ? ScriptArgumentType.Movement : ScriptArgumentType.Line;
                Assert.Equal(i == target, c.Arguments[i].Type == expected);
            }
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public void Templates_CanBeAddedAndReadBack(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var library = new ScriptLibrary(p);
        ScriptFileInfo file = library.Files.First(f => f.TextBank >= 0 && library.Open(f.Index) is { CanRestructure: true } d && d.Commands.Count() > 50);
        ScriptDocument doc = library.Open(file.Index)!;
        List<string> texts = [.. library.Texts(file)!.Lines];
        int originalLines = texts.Count;
        int flag = library.SuggestFreeFlag();
        Assert.False(library.FlagUses.ContainsKey(flag));
        Assert.InRange(flag, 100, library.LastStoryFlag); // not the flag of a beaten trainer
        var builder = new ScriptTemplateBuilder(doc, library.Catalog, p.Game.Family, AddText, () => flag);
        foreach ((ScriptTemplate template, _) in ScriptTemplateBuilder.All)
        {
            doc.AddScript(builder.Build(template));
        }

        Assert.DoesNotContain(doc.Check(), i => i.Level == ScriptIssueLevel.Error);
        library.Save(file.Index, doc);
        library.SaveTexts(file, texts);

        string output = Path.Combine(Path.GetTempPath(), $"pokeds-scripts-{Guid.NewGuid():N}.nds");
        try
        {
            p.Save(output);
            var again = new ScriptLibrary(RomProject.Open(output));
            DiffGroup changes = RomDiff.Compare(RomProject.Open(path), p).Single(g => g.Name == "Scripts");
            DiffEntry changed = Assert.Single(changes.Entries);
            Assert.Contains($"scripts : {file.ScriptCount} → {file.ScriptCount + ScriptTemplateBuilder.All.Count}", changed.Changes);
            ScriptFileInfo saved = again.Files.Single(f => f.Index == file.Index);
            Assert.Equal(file.ScriptCount + ScriptTemplateBuilder.All.Count, saved.ScriptCount);
            ScriptDocument read = again.Open(file.Index)!;
            Assert.True(read.CanRestructure);
            Assert.Equal(doc.Commands.Select(c => c.Opcode), read.Commands.Select(c => c.Opcode));
            Assert.Equal(texts, again.Texts(saved)!.Lines);
            Assert.Equal("Bonjour !", again.Texts(saved)!.Lines[originalLines]);
        }
        finally
        {
            File.Delete(output);
        }

        int AddText(string line)
        {
            texts.Add(line);
            return texts.Count - 1;
        }
    }

    /// <summary>The other editors find their data again after commands were added in front of it.</summary>
    [Theory]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    public void OtherEditors_FollowTheMovedCommands(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        string[] before = [.. p.LoadStaticEncounters().Select(Describe)];
        Assert.NotEmpty(before);
        var library = new ScriptLibrary(p);
        foreach (ScriptFileInfo file in library.Files.Where(f => f.TextBank >= 0))
        {
            if (library.Open(file.Index) is not { CanRestructure: true } doc)
            {
                continue;
            }

            foreach (ScriptNode entry in doc.Entries.Distinct().ToList())
            {
                doc.InsertBefore(entry, doc.CreateCommand(0));
            }

            library.Save(file.Index, doc);
        }

        Assert.Equal(before, p.LoadStaticEncounters().Select(Describe));

        static string Describe(StaticEncounter e)
        {
            return $"{e.ScriptFile} {e.Kind} {e.Species} {e.Level} {e.Location}";
        }
    }
}
