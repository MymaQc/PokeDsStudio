using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>
/// Tests on real ROMs, active only if the environment variable POKEDS_ROM_DIR points to
/// a folder containing .nds files (no ROM is ever included in the repository).
/// Expected names: diamond, pearl, platinum, heartgold, soulsilver, black, white, black2, white2 (.nds).
/// </summary>
public class RealRomTests
{
    private static string? RomPath(string name)
    {
        var dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        if (string.IsNullOrEmpty(dir))
            return null;
        var path = Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    public static TheoryData<string, string, string, string> Games => new()
    {
        // ROM, name no. 1, name no. 25, type no. 0
        { "diamond", "BULBASAUR", "PIKACHU", "NORMAL" },
        { "pearl", "BULBASAUR", "PIKACHU", "NORMAL" },
        { "platinum", "BULBASAUR", "PIKACHU", "NORMAL" },
        { "heartgold", "BULBASAUR", "PIKACHU", "NORMAL" },
        { "soulsilver", "BULBASAUR", "PIKACHU", "NORMAL" },
        { "black", "Bulbasaur", "Pikachu", "Normal" },
        { "white", "Bulbasaur", "Pikachu", "Normal" },
        { "black2", "Bulbasaur", "Pikachu", "NORMAL" },
        { "white2", "Bulbasaur", "Pikachu", "NORMAL" },
    };

    [Theory]
    [MemberData(nameof(Games))]
    public void DetectsGameAndReadsNames(string rom, string first, string pikachu, string normal)
    {
        if (RomPath(rom) is not { } path)
            return;
        var project = RomProject.Open(path);
        Assert.Empty(project.MissingFiles());
        Assert.Equal(first, project.PokemonNames[1]);
        Assert.Equal(pikachu, project.PokemonNames[25]);
        Assert.Equal(normal, project.TypeNames[0]);
        Assert.Equal("Master Ball", project.ItemNames[1]);
        Assert.Equal("Pound", project.MoveNames[1]);
        Assert.Equal("Stench", project.AbilityNames[1]);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void SpritesDecode(string rom, string _, string __, string ___)
    {
        if (RomPath(rom) is not { } path)
            return;
        var sprites = new PokemonSprites(RomProject.Open(path));
        var pikachu = sprites.GetFront(25);
        Assert.NotNull(pikachu);
        // A properly decoded sprite: enough opaque pixels, transparent top-left corner.
        int opaque = Enumerable.Range(0, pikachu.Width * pikachu.Height).Count(i => pikachu.Pixels[i * 4 + 3] != 0);
        Assert.InRange(opaque, 500, pikachu.Width * pikachu.Height / 2);
        Assert.Equal(0, pikachu.Pixels[3]);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void ModifiedRomReloadsWithChanges(string rom, string _, string __, string ___)
    {
        if (RomPath(rom) is not { } path)
            return;
        var project = RomProject.Open(path);
        var personal = project.LoadPersonal();
        personal[25].BaseStats[0] = 123;
        project.SavePersonal([personal[25]]);
        project.GetText(project.TextBanks.PokemonNames)[25] = project.Game.Generation == 4 ? "PIKATEST" : "Pikatest";
        project.MarkTextDirty(project.TextBanks.PokemonNames);

        var output = Path.Combine(Path.GetTempPath(), $"pokeds_test_{rom}.nds");
        try
        {
            project.Save(output);
            var reloaded = RomProject.Open(output);
            Assert.Equal(123, reloaded.LoadPersonal()[25].BaseStats[0]);
            Assert.Equal(project.Game.Generation == 4 ? "PIKATEST" : "Pikatest", reloaded.PokemonNames[25]);
            Assert.True(NdsRom.Load(output).Header.IsCrcValid);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
