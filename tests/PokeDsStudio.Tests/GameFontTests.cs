using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Tests;

/// <summary>Dialogue font read from the ROM: loading, line measurement and preview.</summary>
public class GameFontTests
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
            return new()
            {
                "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2",
            };
        }
    }

    // ------------------------------------------------------------------ Without ROM

    [Fact]
    public void SplitPages_CutsOnLineAndBoxBreaks()
    {
        List<List<string>> pages = GameFont.SplitPages(@"Ligne 1\nLigne 2\rLigne 3\fLigne 4\nLigne 5");
        Assert.Equal(3, pages.Count);
        Assert.Equal(["Ligne 1", "Ligne 2"], pages[0]);
        Assert.Equal(["Ligne 3"], pages[1]);
        Assert.Equal(["Ligne 4", "Ligne 5"], pages[2]);
    }

    [Fact]
    public void SplitPages_Gen5BreakFollowedByNewLineIsOneBreak()
    {
        List<List<string>> pages = GameFont.SplitPages(@"A\nB\r\nC\f\nD\r");
        Assert.Equal(3, pages.Count);
        Assert.Equal(["C"], pages[1]);
        Assert.Equal(["D"], pages[2]);   // trailing \r: no empty box
    }

    [Fact]
    public void SplitLines_KeepsEscapesAndCommandsIntact()
    {
        List<string> lines = GameFont.SplitLines(@"a\\nb{0100:0000}\nc\{d");
        Assert.Equal([@"a\\nb{0100:0000}", @"c\{d"], lines);
    }

    // ------------------------------------------------------------------ Real ROMs

    [Theory]
    [MemberData(nameof(Roms))]
    public void Font_LoadsAndMeasures(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var font = GameFont.Load(p);
        Assert.NotNull(font);
        Assert.Equal(p.Game.Generation, font.Generation);
        Assert.Equal(16, font.Height);
        Assert.Equal(p.Game.Generation == 4 ? 216 : 240, font.MaxLineWidth);

        int hello = font.MeasureWidth("Hello");
        Assert.InRange(hello, 18, 40);
        Assert.True(font.MeasureWidth("i") < font.MeasureWidth("M"));
        Assert.Equal(font.MeasureWidth("Hello") * 2, font.MeasureWidth("HelloHello"));
        // Color commands take no space, variables do.
        Assert.Equal(hello, font.MeasureWidth("{FF00:0001}Hello{FF00:0000}"));
        Assert.Equal(hello + font.PlaceholderWidth, font.MeasureWidth("Hello{0101:0000}"));
        // Widest line of a multi-line text.
        Assert.Equal(font.MeasureWidth("Hello world"), font.MeasureWidth(@"Hi\nHello world\rOK"));
        Assert.True(font.HasGlyph('é'));
    }

    /// <summary>
    /// No original dialogue line overflows the box, and some almost reach it:
    /// the maximum width is neither too small nor too large. Dialogues: in Gen 4, the entries containing
    /// \r or \f (text spanning several boxes, hence in a message box); in Gen 5, the whole dialogue
    /// archive and the system entries containing \r or \f.
    /// </summary>
    [Theory]
    [MemberData(nameof(Roms))]
    public void OriginalDialogues_NeverOverflow(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        GameFont font = GameFont.Load(p)!;
        var overflows = new List<string>();
        int widest = 0;
        int checkedLines = 0;
        foreach (GameFile file in TextTools.TextFiles(p))
        {
            int banks = p.GetNarc(file).Count;
            for (int b = 0; b < banks; b++)
            {
                TextBank bank;
                try
                {
                    bank = p.GetText(b, file);
                }
                catch (InvalidDataException)
                {
                    continue;
                }

                for (int i = 0; i < bank.Count; i++)
                {
                    bool isDialogue = file == GameFile.TextStory || bank[i].Contains(@"\r") || bank[i].Contains(@"\f");
                    if (!isDialogue)
                    {
                        continue;
                    }

                    foreach (string line in GameFont.SplitLines(bank[i]))
                    {
                        checkedLines++;
                        if (!line.Contains('{'))
                        {
                            widest = Math.Max(widest, font.MeasureWidth(line.TrimEnd(' ', '　')));
                        }
                    }
                }

                var single = new TextBank(bank.Lines.Where(l =>
                    file == GameFile.TextStory || l.Contains(@"\r") || l.Contains(@"\f")).ToList());
                overflows.AddRange(font.FindOverflows(single).Select(o => $"{file} {b}: {o.Width} px « {o.Text} »"));
            }
        }

        Assert.True(checkedLines > 10000, $"only {checkedLines} dialogue lines");
        Assert.Empty(overflows);
        Assert.InRange(widest, font.MaxLineWidth - 4, font.MaxLineWidth);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void FindOverflows_FlagsTooLongLine(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        GameFont font = GameFont.Load(RomProject.Open(path))!;
        var bank = new TextBank([
            "Court.",
            @"Bonjour !\nCette ligne est beaucoup trop longue pour la boîte de dialogue du jeu.",
            "Fin    ",
        ]);
        TextOverflow overflow = Assert.Single(font.FindOverflows(bank));
        Assert.Equal(1, overflow.Line);
        Assert.Equal(1, overflow.VisualLine);
        Assert.True(overflow.Width > font.MaxLineWidth);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void Render_DrawsTextInBoxes(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        GameFont font = GameFont.Load(RomProject.Open(path))!;
        RgbaImage img = font.Render(@"Bonjour ! Je suis le Prof. Sorbier.\nBienvenue !\fDeuxième boîte.");
        Assert.Equal(font.MaxLineWidth + 16, img.Width);
        Assert.Equal(2 * (2 * font.Height + 16) + 4, img.Height);
        Assert.Equal(img.Width * img.Height * 4, img.Pixels.Length);
        // A reasonable amount of text pixels (dark gray) in each of the two boxes.
        int Dark(int y0, int y1)
        {
            return Enumerable.Range(y0, y1 - y0)
                .SelectMany(y => Enumerable.Range(0, img.Width).Select(x => (y * img.Width + x) * 4))
                .Count(i => img.Pixels[i] == 0x50 && img.Pixels[i + 1] == 0x50 && img.Pixels[i + 2] == 0x58);
        }

        int half = img.Height / 2;
        Assert.InRange(Dark(0, half), 150, 3000);
        Assert.InRange(Dark(half, img.Height), 50, 1500);
    }
}
