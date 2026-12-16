using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>Behaviors of the trainers' AI.</summary>
public class TrainerAiFlagTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    [Theory]
    [InlineData(0u, 4, "Aucune (attaque au hasard)")]
    [InlineData(1u, 4, "Basique")]
    [InlineData(0x207u, 4, "Experte, Météo")]
    [InlineData(0x5u, 4, "Basique, Experte")]
    [InlineData(0x87u, 5, "Experte, Combat double")]
    [InlineData(0x801u, 4, "Basique, 0x800")]
    public void Describe_NamesEveryBit(uint flags, int generation, string expected)
    {
        Assert.Equal(expected, TrainerAi.Describe(flags, generation));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public void OriginalTrainers_OnlyUseListedBits(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = Core.RomProject.Open(path);
        uint known = TrainerAi.Flags(p.Game.Generation).Aggregate(0u, (all, f) => all | f.Mask);
        Assert.All(p.LoadTrainers(), t => Assert.Equal(0u, t.AiFlags & ~known));
    }
}
