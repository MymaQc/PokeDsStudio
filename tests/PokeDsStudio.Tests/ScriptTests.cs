using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Event scripts: command tables and decoding.</summary>
public class ScriptTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    /// <summary>
    /// Every script of the game is decoded without meeting an unknown command. The few errors left are commands specific
    /// to a place (0x3E8 and above, mostly in B2W2), whose meaning depends on the area.
    /// </summary>
    [Theory]
    [InlineData("diamond", 0)]
    [InlineData("pearl", 0)]
    [InlineData("platinum", 0)]
    [InlineData("heartgold", 0)]
    [InlineData("soulsilver", 0)]
    [InlineData("black", 1)]
    [InlineData("white", 1)]
    [InlineData("black2", 220)]
    [InlineData("white2", 220)]
    public void EveryScript_IsDecoded(string name, int knownErrors)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var table = ScriptCommandTable.For(p.Game.Family);
        Narc scripts = p.GetNarc(GameFile.Scripts);
        int commands = 0;
        int errors = 0;
        for (int i = 0; i < scripts.Count; i++)
        {
            var script = ScriptFile.Parse(scripts[i], table);
            commands += script.Commands.Count;
            errors += script.Errors;
        }

        Assert.InRange(commands, 40_000, 100_000);
        Assert.Equal(knownErrors, errors);
    }
}
