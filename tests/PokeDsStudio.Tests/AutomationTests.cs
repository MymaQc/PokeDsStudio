using PokeDsStudio.Automation;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>C# scripts: compiler, context given to the scripts, and every example on the real ROMs.</summary>
public class AutomationTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static async Task<List<string>> RunAsync(RomProject project, string source, params string[] arguments)
    {
        (AutomationScript? script, IReadOnlyList<ScriptProblem> problems) = AutomationScript.Compile(source);
        Assert.True(script is not null, string.Join("\n", problems));
        var output = new List<string>();
        await script.RunAsync(new AutomationContext(project, output.Add, arguments));
        return output;
    }

    private static string Example(string name)
    {
        return AutomationExamples.All.Single(e => e.Name == name).Source;
    }

    [Fact]
    public void Errors_AreLocated()
    {
        (AutomationScript? script, IReadOnlyList<ScriptProblem> problems) = AutomationScript.Compile("int a = 1;\nPrint(b);\n");
        Assert.Null(script);
        ScriptProblem problem = Assert.Single(problems, p => p.IsError);
        Assert.Equal((2, 7), (problem.Line, problem.Column));
    }

    [Fact]
    public void Examples_Compile()
    {
        Assert.True(AutomationExamples.All.Count >= 5);
        foreach (AutomationExample example in AutomationExamples.All)
        {
            Assert.Empty(AutomationScript.Compile(example.Source).Problems);
        }
    }

    /// <summary>The methods listed in docs/AUTOMATION.md.</summary>
    [Fact]
    public void DocumentedMethods_Exist()
    {
        const string Source = """
            Project.SavePersonal(Project.LoadPersonal());
            Project.SaveLearnsets(Project.LoadLearnsets());
            Project.SaveEvolutions(Project.LoadEvolutions());
            Project.SaveMoves(Project.LoadMoves());
            Project.SaveItemData(Project.LoadItemData());
            Project.SaveTrainers(Project.LoadTrainers());
            Project.SaveEncounters(Project.LoadEncounters());
            Project.SaveStaticEncounters(Project.LoadStaticEncounters());
            Project.SaveTrades(Project.LoadTrades());
            Project.SaveTutors(Project.LoadTutors()!);
            Project.SaveFieldItems(Project.LoadFieldItems());
            Project.SaveShops(Project.LoadShops()!);
            Project.SaveMachines(Project.LoadMachines()!);
            Starters.Save(Project, Starters.Load(Project)!);
            Project.GetText(1, GameFile.TextSystem);
            Project.MarkTextDirty(1, GameFile.TextSystem);
            Project.Rom.SetFile("a", Project.Rom.GetFile("a"));
            Print(Project.MoveNames[FindMove("a")] + Project.ItemNames[FindItem("a")] + Project.TrainerNames().Lines[0]);
            Print(Project.AbilityNames[FindAbility("a")] + Project.TypeNames[FindType("a")] + Cancellation.CanBeCanceled);
            """;
        Assert.Empty(AutomationScript.Compile(Source).Problems);
    }

    [Fact]
    public void Arguments_AreSplitAtSpaces()
    {
        Assert.Equal(["a", "Mr. Mime", "", "3"], AutomationContext.SplitArguments("  a \"Mr. Mime\" \"\"  3"));
        Assert.Empty(AutomationContext.SplitArguments("  "));
    }

    [Fact]
    public async Task Script_CanDeclareMethodsAwaitAndFailAsync()
    {
        if (Rom("diamond") is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<string> output = await RunAsync(project, """
            record Pair(int A, int B);
            int Add(Pair p)
            {
                return p.A + p.B;
            }

            await Task.Delay(1);
            Print(Add(new Pair(2, 3)));
            Print(FindPokemon("pikachu"));
            Print(Number(0, 7) + Number(1, 7));
            """.Insert(0, "using System.Threading.Tasks;\n"), "5");
        Assert.Equal(["5", "25", "12"], output);

        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(project, "FindPokemon(\"Agumon\");"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(project, "throw new InvalidOperationException();"));

        AutomationScript failing = AutomationScript.Compile("Print();\nFindPokemon(\"Agumon\");").Script!;
        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => failing.RunAsync(new AutomationContext(project, _ => { })));
        Assert.Equal(2, failing.LineOf(error));

        (AutomationScript? script, _) = AutomationScript.Compile("while (true) { Print(); }");
        using (var stop = new CancellationTokenSource(50))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => Task.Run(() => script!.RunAsync(new AutomationContext(project, _ => { }, cancellation: stop.Token))));
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public async Task Examples_ChangeWhatTheySayAsync(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var original = RomProject.Open(path);
        var project = RomProject.Open(path);
        Assert.Equal(original.LoadMoves().Count(m => m.Index > 0 && m.Index < original.MoveNames.Count) + 1,
            (await RunAsync(project, Example("Liste des capacités"))).Count);
        Assert.Empty(RomDiff.Compare(original, project));

        await RunAsync(project, Example("Niveaux des dresseurs"), "150");
        Trainer before = original.LoadTrainers().First(t => t.Team.Count > 0 && t.Team[0].Level is > 1 and < 60);
        Assert.Equal(before.Team[0].Level * 150 / 100, project.LoadTrainers()[before.Index].Team[0].Level);

        List<string> stronger = await RunAsync(project, Example("Renforcer les Pokémon faibles"), "500");
        Assert.True(stronger.Count > 50);
        Assert.All(project.LoadPersonal().Where(p => stronger.Any(l => l.StartsWith(project.PokemonNames[Math.Min(p.Index, 493)] + " :", StringComparison.Ordinal)) && p.Index < 494),
            p => Assert.InRange(p.BaseStatTotal, 490, 500));

        int wild = original.LoadEncounters(false).SelectMany(z => z.AllSlots).First(s => s.Species > 0).Species;
        List<string> places = await RunAsync(project, Example("Remplacer un Pokémon sauvage"), original.PokemonNames[wild], original.PokemonNames[150]);
        Assert.NotEmpty(places);
        Assert.DoesNotContain(project.LoadEncounters(false).SelectMany(z => z.AllSlots), s => s.Species == wild);

        string word = original.PokemonNames[25];
        Assert.NotEmpty(await RunAsync(project, Example("Remplacer un mot dans les textes"), word, "Zappy"));
        Assert.Equal("Zappy", project.PokemonNames[25]);

        Assert.Equal(["Pokémon", "Dresseurs", "Rencontres sauvages", "Textes"],
            RomDiff.Compare(original, project).Select(g => g.Name).Where(n => n is "Pokémon" or "Dresseurs" or "Rencontres sauvages" or "Textes"));
    }
}
