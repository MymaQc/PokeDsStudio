using PokeDsStudio.Core;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Core.Text;

namespace PokeDsStudio.Tests;

/// <summary>Move names and descriptions, on the real ROMs.</summary>
public class MoveTextsTests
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
    public void ReadsAndWritesNamesAndDescriptions(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var texts = MoveTexts.Load(p);
        Assert.True(texts.HasDescriptions);
        Assert.Equal("Pound", texts.Name(1));
        Assert.Contains("pounded", texts.Description(1));
        Assert.InRange(texts.MaxNameLength, 10, 16);

        texts.SetName(33, "Charge Max");
        texts.SetDescription(33, @"Une charge\nfulgurante.");
        p.Flush();
        var reloaded = RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
        var t2 = MoveTexts.Load(reloaded);
        Assert.Equal("Charge Max", t2.Name(33));
        Assert.Equal(@"Une charge\nfulgurante.", t2.Description(33));
        Assert.Equal("Pound", t2.Name(1));
        // The uppercase copy follows the name.
        Assert.Contains(Enumerable.Range(0, reloaded.GetNarc(Core.Games.GameFile.TextSystem).Count),
            b => b != reloaded.TextBanks.MoveNames && TryLine(reloaded, b, 33) == "CHARGE MAX");
    }

    private static string? TryLine(RomProject p, int bank, int line)
    {
        try
        {
            TextBank t = p.GetText(bank);
            return t.Count > line ? t.Lines[line] : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
