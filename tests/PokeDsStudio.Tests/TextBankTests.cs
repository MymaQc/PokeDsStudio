using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Text bank detection independent of the language and of the numbering.</summary>
public class TextBankTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void KnownVersions_UseDefaultBanksWithoutWarning(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.Empty(p.TextBankIssues);
        Assert.Equal(GameFiles.TextBanks(p.Game), p.TextBanks);
    }

    /// <summary>
    /// Simulates a version whose numbering differs (like a Japanese version): the banks of
    /// Pokémon names, moves and types are moved, and must be found again.
    /// </summary>
    [Theory]
    [InlineData("diamond", "PIKACHU", "Tackle")]
    [InlineData("heartgold", "PIKACHU", "Tackle")]
    [InlineData("black", "Pikachu", "Tackle")]
    public void ShiftedBanks_AreFoundAgain(string name, string pikachu, string tackle)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        TextBankIndices b = p.TextBanks;
        Narc narc = p.GetNarc(GameFile.TextSystem);
        // Rotation: Pokémon names → bank 3, moves → bank 4, and whatever was there takes their place.
        void Swap(int x, int y)
        {
            (narc[x], narc[y]) = (narc[y], narc[x]);
        }

        Swap(b.PokemonNames, 3);
        Swap(b.MoveNames, 4);
        p.MarkDirty(GameFile.TextSystem);
        string output = Path.Combine(Path.GetTempPath(), $"pokeds_banks_{name}.nds");
        try
        {
            p.Save(output);
            var shifted = RomProject.Open(output);
            Assert.Equal(3, shifted.TextBanks.PokemonNames);
            Assert.Equal(4, shifted.TextBanks.MoveNames);
            Assert.Equal(pikachu, shifted.PokemonNames[25]);
            Assert.Equal(tackle, shifted.MoveNames[33]);
            Assert.NotEmpty(shifted.TextBankIssues);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
