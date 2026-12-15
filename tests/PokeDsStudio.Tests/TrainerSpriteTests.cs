using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Tests;

/// <summary>Trainer sprites as PNG and Gen 5 animated sprites (real ROMs).</summary>
public class TrainerSpriteTests
{
    public static TheoryData<string> Roms
    {
        get
        {
            return ["diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2"];
        }
    }

    public static TheoryData<string> Gen5Roms
    {
        get
        {
            return ["black", "white", "black2", "white2"];
        }
    }

    private static RomProject? Open(string rom)
    {
        return Environment.GetEnvironmentVariable("POKEDS_ROM_DIR") is { Length: > 0 } dir && TestRoms.Accept(Path.Combine(dir, rom + ".nds")) is { } path
            ? RomProject.Open(path)
            : null;
    }

    private static List<byte[]> Files(RomProject p, bool isBack)
    {
        var narc = Narc.Parse(p.Rom.GetFile(TrainerSpriteEditor.PathsOf(p, isBack)[0]));
        return Enumerable.Range(0, narc.Count).Select(i => GraphicsFile.Unpack(narc[i])).ToList();
    }

    /// <summary>A test character: a two-color disc, placed at the bottom of the image.</summary>
    private static RgbaImage Drawing(int size)
    {
        byte[] px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int dx = x - size / 2;
                int dy = y - (size - 21);
                if (dx * dx + dy * dy > 400)
                {
                    continue;
                }

                int i = (y * size + x) * 4;
                px[i] = (byte)(dx < 0 ? 248 : 0);
                px[i + 2] = (byte)(dx < 0 ? 0 : 248);
                px[i + 3] = 255;
            }
        }

        return new RgbaImage(size, size, px);
    }

    private static int Opaque(RgbaImage image)
    {
        return Enumerable.Range(0, image.Width * image.Height).Count(i => image.Pixels[i * 4 + 3] != 0);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ExportThenImport_ChangesNothing(string rom)
    {
        if (Open(rom) is not { } p)
        {
            return;
        }

        var editor = new TrainerSpriteEditor(p);
        foreach (bool isBack in new[] { false, true })
        {
            Assert.InRange(editor.Count(isBack), isBack ? 6 : 90, 250);
            List<byte[]> before = Files(p, isBack);
            foreach (int index in new[] { 0, 1, editor.Count(isBack) - 1 })
            {
                if (editor.GetPicture(isBack, index) is null)
                {
                    continue;
                }

                editor.ImportPng(isBack, index, editor.ExportPng(isBack, index));
                if (editor.HasAnimatedSheet)
                {
                    editor.ImportPng(isBack, index, editor.ExportPng(isBack, index, isAnimatedSheet: true));
                }
            }

            List<byte[]> after = Files(p, isBack);
            for (int i = 0; i < before.Count; i++)
            {
                Assert.True(before[i].AsSpan().SequenceEqual(after[i]), $"back {isBack}, file {i} changed");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void ImportedPicture_IsReadBack(string rom)
    {
        if (Open(rom) is not { } p)
        {
            return;
        }

        var sprites = new TrainerSprites(p);
        var editor = new TrainerSpriteEditor(p, sprites);
        RgbaImage drawing = Drawing(80);
        byte[] png = PngCodec.EncodeRgba(drawing);

        RgbaImage? old = sprites.GetFront(0);
        Assert.NotNull(old);
        TrainerSpriteImport result = editor.ImportPng(false, 0, png);
        Assert.True(result.IsPaletteChanged);
        Assert.Equal(editor.HasAnimatedSheet, result.IsAnimationReplaced);
        RgbaImage? front = sprites.GetFront(0);
        Assert.NotNull(front);
        Assert.Equal(drawing.Pixels, Cleaned(front).Pixels);
        Assert.Equal(drawing.Pixels, Cleaned(editor.GetPicture(false, 0)!).Pixels);

        // The Comparison tab reports it, and only it.
        if (Open(rom) is { } original)
        {
            List<DiffGroup> groups = Core.Projects.RomDiff.Compare(original, p);
            DiffGroup group = Assert.Single(groups);
            Assert.Equal("Sprites", group.Name);
            Assert.StartsWith("Dresseur n° 0", Assert.Single(group.Entries).Title);
        }

        // The other sprites did not move, and a single pose is enough for a back sprite.
        editor.ImportPng(true, 0, png);
        Assert.Equal(Opaque(drawing), Opaque(editor.GetPicture(true, 0)!));
        Assert.Throws<InvalidDataException>(() => editor.ImportPng(false, 0, PngCodec.EncodeRgba(Drawing(64))));

        // Read back from the saved ROM.
        var reloaded = new TrainerSpriteEditor(RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom)));
        Assert.Equal(Opaque(drawing), Opaque(reloaded.GetPicture(false, 0)!));
    }

    /// <summary>Transparent pixels set to zero (their color is meaningless).</summary>
    private static RgbaImage Cleaned(RgbaImage image)
    {
        byte[] px = (byte[])image.Pixels.Clone();
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] == 0)
            {
                px[i] = px[i + 1] = px[i + 2] = 0;
            }
            else
            {
                for (int c = 0; c < 3; c++)
                {
                    px[i + c] &= 0xF8; // 5 bits per color on the DS
                }
            }
        }

        return new RgbaImage(image.Width, image.Height, px);
    }

    [Theory]
    [MemberData(nameof(Gen5Roms))]
    public void StillPicture_ReplacesTheBattleAnimation(string rom)
    {
        if (Open(rom) is not { } p)
        {
            return;
        }
        // Trainer: the new image is drawn in full, feet at the same place.
        // Some (no. 101 in B2W2) jump in from the edge of the screen: the final pose is what matters.
        var trainers = new TrainerSpriteEditor(p);
        foreach (int index in new[] { 1, 60, trainers.Count(false) > 101 ? 101 : 20 })
        {
            int oldFeet = Feet(trainers.GetAnimation(false, index)!);
            trainers.ImportPng(false, index, PngCodec.EncodeRgba(Drawing(80)));
            Check(trainers.GetAnimation(false, index)!, 80, oldFeet);
        }

        // Pokémon: same thing, front and back; 521 (Unfezant) has two sprites, male and female.
        var pokemon = new PokemonSpriteEditor(p);
        foreach ((int species, bool isBack) in new[] { (25, true), (6, false), (521, false) })
        {
            int feet = Feet(pokemon.GetAnimation(species, isBack)!);
            SpriteImportResult result = pokemon.ImportPng(species, isBack, PngCodec.EncodeRgba(Drawing(96)));
            Assert.Contains("remplace l'animation", result.Message);
            Check(pokemon.GetAnimation(species, isBack)!, 96, feet);
        }

        RgbaImage female = pokemon.GetAnimation(521, false, isFemale: true)!.Render(0, 192, 192, 96, 160);
        Assert.True(Opaque(female) > 1300); // not the disc (1,257 pixels)

        // On request, the original animation is kept.
        RgbaImage kept = pokemon.GetAnimation(9, false)!.Render(30, 192, 192, 96, 160);
        pokemon.ImportPng(9, false, pokemon.ExportPng(6, false), keepAnimation: true);
        Assert.Equal(Opaque(kept), Opaque(pokemon.GetAnimation(9, false)!.Render(30, 192, 192, 96, 160)));

        static void Check(AnimatedSprite sprite, int size, int feet)
        {
            Assert.Equal(Opaque(Drawing(size)), Opaque(sprite.RenderAtRest(256, 256, 128, 200)));
            Assert.Equal(feet, Feet(sprite));
        }

        static int Feet(AnimatedSprite sprite)
        {
            RgbaImage image = sprite.RenderAtRest(256, 256, 128, 200);
            return Enumerable.Range(0, 256 * 256).Last(i => image.Pixels[i * 4 + 3] != 0) / 256;
        }
    }

    [Theory]
    [MemberData(nameof(Gen5Roms))]
    public void EveryAnimation_IsDrawn(string rom)
    {
        if (Open(rom) is not { } p)
        {
            return;
        }

        var pokemon = new PokemonSpriteEditor(p);
        var trainers = new TrainerSpriteEditor(p);
        for (int species = 1; species <= 649; species += 9)
        {
            foreach (bool isBack in new[] { false, true })
            {
                AnimatedSprite? sprite = pokemon.GetAnimation(species, isBack);
                Assert.True(sprite is not null, $"{species} dos {isBack}");
                Assert.InRange(sprite.Duration(), 1, 600);
                Assert.InRange(Opaque(sprite.Render(20, 192, 192, 96, 160)), 100, 192 * 100);
            }
        }

        for (int i = 0; i < trainers.Count(false); i += 5)
        {
            if (trainers.GetPicture(false, i) is { } picture && Opaque(picture) > 0)
            {
                Assert.InRange(Opaque(trainers.GetAnimation(false, i)!.RenderAtRest(192, 192, 96, 160)), 100, 192 * 100);
            }
        }
    }
}
