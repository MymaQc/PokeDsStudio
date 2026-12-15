using PokeDsStudio.Core;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Tests;

/// <summary>Format recognition in the file explorer, on the real ROMs.</summary>
public class FileInspectorTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    [Fact]
    public void HexDump_FormatsLines()
    {
        string dump = FileInspector.HexDump("ABCDEFGHIJKLMNOPQR"u8.ToArray());
        Assert.StartsWith("000000  41 42 43 44 45 46 47 48  49 4A 4B 4C 4D 4E 4F 50  ABCDEFGHIJKLMNOP", dump);
        Assert.Contains("000010  51 52", dump);
        Assert.Contains("… (", FileInspector.HexDump(new byte[5000], 4096));
    }

    [Theory]
    [InlineData("diamond", "poketool/trgra/trfgra.narc")]
    [InlineData("black", "a/0/0/7")]
    public void Describe_RecognizesArchivesAndImages(string rom, string path)
    {
        if (Rom(rom) is not { } romPath)
        {
            return;
        }

        var p = RomProject.Open(romPath);
        byte[] data = p.Rom.GetFile(path);
        Assert.StartsWith("Archive NARC", FileInspector.Describe(data));
        var narc = Narc.Parse(data);
        var kinds = narc.Files.Select(FileInspector.Describe).ToList();
        Assert.Contains(kinds, k => k.Contains("NCGR"));
        Assert.Contains(kinds, k => k.Contains("NCLR"));
        uint[]? palette = FileInspector.FirstPalette(narc.Files);
        Assert.NotNull(palette);
        RgbaImage? image = narc.Files.Select(f => FileInspector.RenderImage(f, palette)).FirstOrDefault(i => i is not null);
        Assert.NotNull(image);
        Assert.True(image!.Width >= 8 && image.Height >= 8);
    }
}
