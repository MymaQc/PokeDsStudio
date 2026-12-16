using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Reports;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Tests;

/// <summary>PNG codec, NCGR encoding, quantization and sprite encryption (no ROM).</summary>
public class GraphicsTests
{
    private static RgbaImage Gradient(int w, int h)
    {
        byte[] px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(x * 7);
                px[i + 1] = (byte)(y * 11);
                px[i + 2] = (byte)(x ^ y);
                px[i + 3] = (byte)((x + y) % 3 == 0 ? 0 : 255);
            }
        }

        return new RgbaImage(w, h, px);
    }

    [Fact]
    public void PngRgbaRoundTrip()
    {
        RgbaImage image = Gradient(37, 23);
        PngImage decoded = PngCodec.Decode(PngCodec.EncodeRgba(image));
        Assert.Equal(image.Width, decoded.Image.Width);
        Assert.Equal(image.Height, decoded.Image.Height);
        Assert.Equal(image.Pixels, decoded.Image.Pixels);
        Assert.Null(decoded.Indices);
    }

    [Fact]
    public void PngIndexedRoundTripKeepsIndicesAndPalette()
    {
        uint[] palette = Enumerable.Range(0, 16).Select(i => i == 0 ? 0x00FF00FFu : 0xFF000000u | (uint)(i * 0x0F0B07)).ToArray();
        byte[] indices = Enumerable.Range(0, 96 * 96).Select(i => (byte)((i * 31 / 7) % 16)).ToArray();
        PngImage decoded = PngCodec.Decode(PngCodec.EncodeIndexed(96, 96, indices, palette));
        Assert.Equal(indices, decoded.Indices);
        Assert.Equal(palette, decoded.Palette);
        // Index 0 is transparent (tRNS).
        int first0 = Array.IndexOf(indices, (byte)0);
        Assert.Equal(0, decoded.Image.Pixels[first0 * 4 + 3]);
    }

    [Fact]
    public void PngRejectsGarbage()
    {
        Assert.ThrowsAny<Exception>(() => PngCodec.Decode(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
    }

    [Theory]
    [InlineData(false, false)] // tiles
    [InlineData(true, false)]  // linear (Gen 4)
    [InlineData(false, true)]  // OAM blocks (Gen 5)
    public void PackIndicesIsInverseOfGetIndices(bool isScanned, bool isBlockOrdered)
    {
        var rng = new Random(42);
        byte[] data = new byte[12 * 12 * 32];
        rng.NextBytes(data);
        var ncgr = new Ncgr
        {
            TilesWide = 12,
            TilesTall = 12,
            BitDepth = 4,
            IsScanned = isScanned,
            Data = data,
            Blocks = isBlockOrdered ? [(0, 0, 8, 8), (8, 0, 4, 8), (0, 8, 8, 4), (8, 8, 4, 4)] : null,
        };
        byte[] indices = ncgr.GetIndices();
        Assert.Equal(data, NcgrEncoding.PackIndices(ncgr, indices));

        // And the other way round: modified indices read back identically.
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = (byte)((indices[i] + i) & 15);
        }

        var repacked = new Ncgr
        {
            TilesWide = 12,
            TilesTall = 12,
            BitDepth = 4,
            IsScanned = isScanned,
            Blocks = ncgr.Blocks,
            Data = NcgrEncoding.PackIndices(ncgr, indices),
        };
        Assert.Equal(indices, repacked.GetIndices());
    }

    [Fact]
    public void QuantizeIsDeterministicAndBounded()
    {
        RgbaImage image = Gradient(64, 64);
        (List<uint> palette, int[] indices) = NcgrEncoding.Quantize(image, 15);
        (List<uint> palette2, int[] indices2) = NcgrEncoding.Quantize(image, 15);
        Assert.InRange(palette.Count, 1, 15);
        Assert.Equal(palette, palette2);
        Assert.Equal(indices, indices2);
        for (int i = 0; i < indices.Length; i++)
        {
            bool isTransparent = image.Pixels[i * 4 + 3] < 128;
            Assert.Equal(isTransparent, indices[i] < 0);
            if (!isTransparent)
            {
                Assert.InRange(indices[i], 0, palette.Count - 1);
            }
        }
    }

    [Fact]
    public void Bgr555ConversionIsExact()
    {
        for (int c = 0; c < 0x8000; c += 7)
        {
            Assert.Equal((ushort)c, NcgrEncoding.RgbaToBgr555(Nclr.Bgr555ToRgba((ushort)c)));
        }
    }

    [Fact]
    public void Gen4SpriteEncryptionIsSymmetric()
    {
        byte[] plain = new byte[6400];
        new Random(7).NextBytes(plain);
        plain[0] = plain[1] = 0;
        plain[^1] = plain[^2] = 0;

        byte[] a = PokemonSpriteEditor.EncryptFrontToBack(plain, 0x1234);
        PokemonSprites.DecryptFrontToBack(a);
        Assert.Equal(plain, a);

        byte[] b = PokemonSpriteEditor.EncryptBackToFront(plain, 0xBEEF);
        PokemonSprites.DecryptBackToFront(b);
        Assert.Equal(plain, b);
    }
}

/// <summary>Icons, PNG sprites and HTML report on the real ROMs (POKEDS_ROM_DIR).</summary>
public class RealRomGraphicsTests
{
    private static string? RomPath(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return null;
        }

        string path = Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    public static TheoryData<string> Roms
    {
        get
        {
            return ["diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2"];
        }
    }

    private static int Opaque(RgbaImage image)
    {
        return Enumerable.Range(0, image.Width * image.Height).Count(i => image.Pixels[i * 4 + 3] != 0);
    }

    private static int Colors(RgbaImage image)
    {
        return Enumerable.Range(0, image.Width * image.Height).Where(i => image.Pixels[i * 4 + 3] != 0)
            .Select(i => BitConverter.ToUInt32(image.Pixels, i * 4)).Distinct().Count();
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void PokemonIconsDecode(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var icons = new PokemonIcons(project);
        Assert.True(icons.IsSupported);
        int count = GameFiles.SpeciesCount(project.Game);

        foreach (int species in new[] { 1, 4, 7, 25, 150, count })
        {
            RgbaImage? icon = icons.GetIcon(species);
            Assert.NotNull(icon);
            Assert.Equal((32, 32), (icon.Width, icon.Height));
            Assert.InRange(Opaque(icon), 60, 32 * 32 - 100);
            Assert.InRange(Colors(icon), 3, 15);
            Assert.Equal(0, icon.Pixels[3]); // transparent corner
        }
        // The icon palette table was found (otherwise everything would use palette 0).
        Assert.True(icons.PaletteTableOffset > 0);
        Assert.Equal(1, icons.PaletteOf(1));  // Bulbasaur: green palette
        Assert.Equal(0, icons.PaletteOf(4));  // Charmander: palette 0
        Assert.Equal(2, icons.PaletteOf(9));  // Blastoise: blue palette
        // All species have an icon.
        Assert.All(Enumerable.Range(1, count), s => Assert.NotNull(icons.GetIcon(s)));
        // Cache: same instance.
        Assert.Same(icons.GetIcon(25), icons.GetIcon(25));
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ItemIconsDecode(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        foreach (int item in new[] { 1, 4, 17, 328 }) // Master Ball, Poké Ball, Potion, TM01
        {
            RgbaImage? icon = project.GetItemIcon(item);
            Assert.NotNull(icon);
            Assert.Equal((32, 32), (icon.Width, icon.Height));
            Assert.InRange(Opaque(icon), 40, 32 * 32 - 100);
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void SpritePngExportImportIsExact(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Narc narc = project.GetNarc(GameFile.PokemonSprites);
        byte[][] before = Enumerable.Range(0, narc.Count).Select(i => GraphicsFile.Unpack(narc[i])).ToArray();

        var editor = new PokemonSpriteEditor(project);
        foreach (int species in new[] { 1, 25, 201, GameFiles.SpeciesCount(project.Game) })
        {
            foreach (bool isBack in new[] { false, true })
            {
                byte[] png = editor.ExportPng(species, isBack);
                PngImage decoded = PngCodec.Decode(png);
                Assert.Equal(editor.SheetSize, (decoded.Image.Width, decoded.Image.Height));
                Assert.NotNull(decoded.Indices);
                SpriteImportResult result = editor.ImportPng(species, isBack, png);
                Assert.False(result.IsPaletteChanged);
                Assert.False(result.IsCornerCleared);
            }
        }

        Narc after = project.GetNarc(GameFile.PokemonSprites);
        Assert.Equal(before.Length, after.Count);
        for (int i = 0; i < before.Length; i++)
        {
            Assert.Equal(before[i], GraphicsFile.Unpack(after[i]));
        }
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("black2")]
    [InlineData("white2")]
    [InlineData("diamond")]
    [InlineData("platinum")]
    public void ForeignPngImportChangesSpriteAndSurvivesSave(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var editor = new PokemonSpriteEditor(project);

        // Pikachu with swapped colors, imported (RGBA, no palette) in place of Bulbasaur.
        RgbaImage pika = new PokemonSprites(project).GetFront(25)!;
        byte[] px = (byte[])pika.Pixels.Clone();
        for (int i = 0; i < px.Length; i += 4)
        {
            (px[i], px[i + 2]) = (px[i + 2], px[i]);
        }

        SpriteImportResult result = editor.ImportPng(1, isBack: false, PngCodec.EncodeRgba(new RgbaImage(pika.Width, pika.Height, px)),
            ShinyPaletteMode.Recalculate);
        Assert.True(result.IsPaletteChanged);
        Assert.InRange(result.ColorCount, 2, 15);

        string output = Path.Combine(Path.GetTempPath(), $"pokeds_gfx_{rom}.nds");
        try
        {
            project.Save(output);
            RgbaImage front = new PokemonSprites(RomProject.Open(output)).GetFront(1)!;
            // Same silhouette as Pikachu, colors close to the swapped colors.
            int same = 0;
            int opaque = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                bool isOpaqueA = px[i + 3] != 0;
                bool isOpaqueB = front.Pixels[i + 3] != 0;
                if (isOpaqueA)
                {
                    opaque++;
                }

                if (isOpaqueA && isOpaqueB && Math.Abs(px[i] - front.Pixels[i]) <= 40 && Math.Abs(px[i + 2] - front.Pixels[i + 2]) <= 40)
                {
                    same++;
                }
            }

            Assert.True(same > opaque * 9 / 10, $"{same}/{opaque} pixels conformes");
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void HtmlReportContainsImages(string rom)
    {
        if (RomPath(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        string html = RomReport.Generate(project, new RomReportOptions { Summary = "Graine : 42", Appendix = "journal <test>" });
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.DoesNotContain("Section illisible", html);
        Assert.Contains("journal &lt;test&gt;", html);
        int images = html.Split("data:image/png;base64,").Length - 1;
        Assert.True(images > GameFiles.SpeciesCount(project.Game), $"{images} images");
        Assert.Contains(project.PokemonNames[25], html);
        foreach (string id in new[] { "pokemon", "dresseurs", "rencontres", "ct" })
        {
            Assert.Contains($"id=\"{id}\"", html);
        }

        if (project.Game.Generation == 4)
        {
            Assert.Contains("id=\"starters\"", html);
        }
    }
}
