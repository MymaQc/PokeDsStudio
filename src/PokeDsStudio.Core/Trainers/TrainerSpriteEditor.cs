using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Trainers;

/// <summary>Result of a trainer sprite import.</summary>
public sealed record TrainerSpriteImport(bool IsPaletteChanged, bool IsAnimationReplaced, string Message);

/// <summary>
/// PNG export and import of trainer sprites: fronts (opposing trainers) and backs (hero and partners).
/// Three layouts, recognized from the contents of the archives:
/// <list type="bullet">
/// <item>2 files per sprite (DP): encrypted 160x80 image (two poses side by side), palette;</item>
/// <item>5 files (Pt, HGSS): 80x80 poses in tiles, palette, cells, animation, encrypted 160x80 image of the first two
/// poses;</item>
/// <item>8 files (Gen 5): 80x80 still image, 256x128 animated sheet, four animation files, rectangles, palette.</item>
/// </list>
/// </summary>
public sealed class TrainerSpriteEditor
{
    private const int Pose = 80;

    private readonly RomProject _project;
    private readonly TrainerSprites? _sprites;

    /// <summary>Creates a sprite editor for a project, optionally reusing already loaded trainer sprites.</summary>
    public TrainerSpriteEditor(RomProject project, TrainerSprites? sprites = null)
    {
        _project = project;
        _sprites = sprites;
    }

    internal static readonly (int, int, int, int)[] s_poseBlocks = [(0, 0, 8, 8), (8, 0, 2, 8), (0, 8, 4, 2), (4, 8, 4, 2), (8, 8, 2, 2)];

    /// <summary>Archives containing the sprites; in Gen 5, the backs archive exists in two identical copies.</summary>
    internal static string[] PathsOf(RomProject project, bool isBack)
    {
        return project.Game.Family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => [isBack ? "poketool/trgra/trbgra.narc" : "poketool/trgra/trfgra.narc"],
            GameFamily.HeartGoldSoulSilver => [isBack ? "a/0/0/6" : "a/0/5/8"],
            GameFamily.BlackWhite => isBack ? ["a/0/7/3", "a/0/6/4"] : ["a/0/7/2"],
            _ => isBack ? ["a/0/7/2", "a/0/6/3"] : ["a/0/7/1"],
        };
    }

    private string[] Paths(bool isBack)
    {
        return PathsOf(_project, isBack);
    }

    /// <summary>Number of files per sprite, or 0 if the archive is not recognized.</summary>
    internal static int PerSprite(RomProject project, Narc narc)
    {
        if (narc.Count < 2 || !Ncgr.IsNcgr(Unpack(narc[0])))
        {
            return 0;
        }

        if (project.Game.Generation == 5)
        {
            return narc.Count >= 8 && Ncer.IsNcer(Unpack(narc[2])) && Nclr.IsNclr(Unpack(narc[7])) ? 8 : 0;
        }

        if (!Nclr.IsNclr(Unpack(narc[1])))
        {
            return 0;
        }

        return narc.Count >= 5 && Ncer.IsNcer(Unpack(narc[2])) && Ncgr.IsNcgr(Unpack(narc[4])) ? 5 : 2;
    }

    private (Narc Narc, int Per) Open(bool isBack)
    {
        string path = Paths(isBack)[0];
        if (!_project.Rom.FileExists(path))
        {
            throw new InvalidDataException("Cette ROM ne contient pas ces sprites.");
        }

        var narc = Narc.Parse(_project.Rom.GetFile(path));
        int per = PerSprite(_project, narc);
        if (per == 0)
        {
            throw new InvalidDataException("Le rangement des sprites de dresseurs n'est pas reconnu.");
        }

        return (narc, per);
    }

    /// <summary>Returns the number of sprites of the back or front archive, or 0 if it cannot be read.</summary>
    public int Count(bool isBack)
    {
        try
        {
            (Narc narc, int per) = Open(isBack);
            return narc.Count / per;
        }
        catch (InvalidDataException)
        {
            return 0;
        }
    }

    /// <summary>True if the sprite has a separate animated sheet (Gen 5).</summary>
    public bool HasAnimatedSheet
    {
        get
        {
            return _project.Game.Generation == 5;
        }
    }

    private static byte[] Unpack(byte[] data)
    {
        return GraphicsFile.Unpack(data);
    }

    private static (Narc, int) At((Narc Narc, int Per) archive, int index)
    {
        if (index < 0 || (index + 1) * archive.Per > archive.Narc.Count)
        {
            throw new InvalidDataException("Ce sprite n'existe pas dans la ROM.");
        }

        return (archive.Narc, index * archive.Per);
    }

    // ------------------------------------------------------------------ Reading

    /// <summary>
    /// Decrypts a Gen 4 image. The direction of the encryption depends on the game and the archive: the right one is
    /// the one that gives the most transparent pixels, since a wrong decryption yields noise.
    /// </summary>
    internal static (byte[] Plain, bool IsFromEnd) Decrypt(byte[] data)
    {
        byte[] a = (byte[])data.Clone();
        byte[] b = (byte[])data.Clone();
        PokemonSprites.DecryptBackToFront(a);
        PokemonSprites.DecryptFrontToBack(b);
        return a.Count(v => v == 0) >= b.Count(v => v == 0) ? (a, true) : (b, false);
    }

    private static Ncgr Scan(Ncgr source, byte[] plain)
    {
        return new()
        {
            TilesWide = source.TilesWide,
            TilesTall = source.TilesTall,
            BitDepth = source.BitDepth,
            IsScanned = true,
            Data = plain,
        };
    }

    /// <summary>80x80 poses stored in tiles one after another → a single-row sheet.</summary>
    private static byte[] ReadPoses(Ncgr source, out int count)
    {
        int size = Pose * Pose * source.BitDepth / 8;
        count = source.Data.Length / size;
        byte[] sheet = new byte[count * Pose * Pose];
        for (int i = 0; i < count; i++)
        {
            PutPose(sheet, count, i, PoseLayout(source, i * size, size).GetIndices());
        }

        return sheet;
    }

    private static Ncgr PoseLayout(Ncgr source, int at, int size)
    {
        return new()
        {
            TilesWide = Pose / 8,
            TilesTall = Pose / 8,
            BitDepth = source.BitDepth,
            Data = source.Data.AsSpan(at, size).ToArray(),
            Blocks = s_poseBlocks,
        };
    }

    private static void PutPose(byte[] sheet, int count, int index, ReadOnlySpan<byte> pose)
    {
        for (int y = 0; y < Pose; y++)
        {
            pose.Slice(y * Pose, Pose).CopyTo(sheet.AsSpan(y * count * Pose + index * Pose));
        }
    }

    private static byte[] TakePose(ReadOnlySpan<byte> sheet, int count, int index)
    {
        byte[] pose = new byte[Pose * Pose];
        for (int y = 0; y < Pose; y++)
        {
            sheet.Slice(y * count * Pose + index * Pose, Pose).CopyTo(pose.AsSpan(y * Pose));
        }

        return pose;
    }

    private sealed record Picture(int Width, int Height, byte[] Indices, int BitDepth, uint[] Palette)
    {
        public bool IsEmpty
        {
            get
            {
                return Array.TrueForAll(Indices, i => i == 0);
            }
        }
    }

    private static Picture Read(Narc narc, int first, int per, bool isAnimatedSheet)
    {
        uint[] palette = Nclr.Parse(Unpack(narc[first + (per == 8 ? 7 : 1)])).Palettes[0];
        var graphics = Ncgr.Parse(Unpack(narc[first + (per == 8 && isAnimatedSheet ? 1 : 0)]));
        switch (per)
        {
            case 2:
            {
                return new Picture(graphics.Width, graphics.Height, Scan(graphics, Decrypt(graphics.Data).Plain).GetIndices(), graphics.BitDepth, palette);
            }
            case 8 when isAnimatedSheet:
            {
                return new Picture(graphics.Width, graphics.Height, graphics.GetIndices(), graphics.BitDepth, palette);
            }
            default:
            {
                byte[] sheet = ReadPoses(graphics, out int count);
                if (count == 0)
                {
                    throw new InvalidDataException("Ce sprite est vide dans la ROM.");
                }

                return new Picture(count * Pose, Pose, sheet, graphics.BitDepth, palette);
            }
        }
    }

    /// <summary>First pose of the sprite, or null if it is empty. Gen 5 backs have no still image: their animation is
    /// drawn.</summary>
    public RgbaImage? GetPicture(bool isBack, int index)
    {
        try
        {
            (Narc narc, int per) = Open(isBack);
            (Narc _, int first) = At((narc, per), index);
            Picture picture = Read(narc, first, per, isAnimatedSheet: false);
            if (per == 8 && picture.IsEmpty)
            {
                return GetAnimation(isBack, index)?.Render(0, 128, 128, 64, 124);
            }

            RgbaImage image = new Ncgr { TilesWide = picture.Width / 8, TilesTall = picture.Height / 8, BitDepth = 8, IsScanned = true, Data = picture.Indices }
                .Render(picture.Palette);
            return image.Crop(0, 0, Pose, Pose);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Animated sprite (Gen 5), or null.</summary>
    public AnimatedSprite? GetAnimation(bool isBack, int index)
    {
        if (!HasAnimatedSheet)
        {
            return null;
        }

        try
        {
            (Narc narc, int first) = At(Open(isBack), index);
            byte[][] f = Enumerable.Range(1, 5).Select(i => Unpack(narc[first + i])).ToArray();
            return new AnimatedSprite(f[0], f[1], f[2], f[3], f[4], Nclr.Parse(Unpack(narc[first + 7])).Palettes[0]);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Export

    /// <summary>Indexed PNG of the sprite; <paramref name="isAnimatedSheet"/>: sheet of the animated pieces (Gen
    /// 5).</summary>
    public byte[] ExportPng(bool isBack, int index, bool isAnimatedSheet = false)
    {
        (Narc narc, int per) = Open(isBack);
        (Narc _, int first) = At((narc, per), index);
        Picture p = Read(narc, first, per, isAnimatedSheet);
        uint[] palette = p.Palette.Take(1 << p.BitDepth).Select((c, i) => i == 0 ? c & 0x00FFFFFF : c | 0xFF000000).ToArray();
        return PngCodec.EncodeIndexed(p.Width, p.Height, p.Indices, palette);
    }

    // ------------------------------------------------------------------ Import

    /// <summary>
    /// Replaces a sprite. Accepted sizes: the export size, a single 80x80 pose (copied onto all poses),
    /// and in Gen 5 the 256x128 animated sheet. In Gen 5, a still image also replaces the battle animation,
    /// unless <paramref name="keepAnimation"/> is true.
    /// </summary>
    public TrainerSpriteImport ImportPng(bool isBack, int index, ReadOnlySpan<byte> png, bool keepAnimation = false)
    {
        PngImage decoded = PngCodec.Decode(png);
        (Narc narc, int per) = Open(isBack);
        (Narc _, int first) = At((narc, per), index);
        TrainerSpriteImport result = per == 8
            ? ImportGen5(narc, first, decoded, keepAnimation)
            : ImportGen4(narc, first, per, decoded);
        byte[] bytes = narc.ToBytes();
        foreach (string path in Paths(isBack).Where(_project.Rom.FileExists))
        {
            _project.Rom.SetFile(path, bytes);
        }

        _sprites?.Invalidate();
        return result;
    }

    private static TrainerSpriteImport ImportGen4(Narc narc, int first, int per, PngImage png)
    {
        Picture old = Read(narc, first, per, false);
        int poses = old.Width / Pose;
        if (png.Image.Height != Pose || (png.Image.Width != Pose && png.Image.Width != old.Width))
        {
            throw new InvalidDataException(poses == 1
                ? "L'image doit faire 80x80 pixels."
                : $"L'image doit faire {old.Width}x80 pixels ({poses} poses côte à côte) ou 80x80 (une seule pose).");
        }

        (byte[] indices, List<uint> palette) = SpriteColors.Resolve(png, old.Palette, 1 << old.BitDepth);
        if (png.Image.Width != old.Width)
        {
            byte[] one = indices;
            indices = new byte[old.Width * Pose];
            for (int i = 0; i < poses; i++)
            {
                PutPose(indices, poses, i, one);
            }
        }

        if (per == 2)
        {
            WriteScan(narc, first, indices);
        }
        else
        {
            // Poses in tiles, shown in battle.
            byte[] original = narc[first];
            byte[] file = (byte[])Unpack(original).Clone();
            var graphics = Ncgr.Parse(file);
            int size = Pose * Pose * graphics.BitDepth / 8;
            for (int i = 0; i < poses; i++)
            {
                NcgrEncoding.PackIndices(PoseLayout(graphics, i * size, size), TakePose(indices, poses, i))
                    .CopyTo(file, graphics.DataOffset + i * size);
            }

            narc[first] = GraphicsFile.Repack(original, file);

            // Encrypted image: the first two poses (the second half stays empty if there is only one).
            var scan = Ncgr.Parse(Unpack(narc[first + 4]));
            byte[] pair = Scan(scan, Decrypt(scan.Data).Plain).GetIndices();
            if (scan.Width == 2 * Pose && scan.Height == Pose)
            {
                PutPose(pair, 2, 0, TakePose(indices, poses, 0));
                if (poses > 1)
                {
                    PutPose(pair, 2, 1, TakePose(indices, poses, 1));
                }

                WriteScan(narc, first + 4, pair);
            }
        }

        bool hasChanged = WritePalette(narc, first + 1, old.Palette, palette);
        return new TrainerSpriteImport(hasChanged, false, Describe(indices, hasChanged));
    }

    /// <summary>Writes an encrypted 160x80 image, with the original seed and direction.</summary>
    private static void WriteScan(Narc narc, int at, byte[] indices)
    {
        byte[] original = narc[at];
        byte[] file = (byte[])Unpack(original).Clone();
        var graphics = Ncgr.Parse(file);
        (byte[] plain, bool isFromEnd) = Decrypt(graphics.Data);
        // The encryption requires a zero word (4 transparent pixels) where the seed is located.
        indices = (byte[])indices.Clone();
        Array.Clear(indices, isFromEnd ? indices.Length - 4 : 0, 4);
        byte[] packed = NcgrEncoding.PackIndices(Scan(graphics, plain), indices);
        uint seed = PokemonSpriteEditor.Seed(graphics.Data, isFromEnd);
        packed = isFromEnd ? PokemonSpriteEditor.EncryptBackToFront(packed, seed) : PokemonSpriteEditor.EncryptFrontToBack(packed, seed);
        packed.CopyTo(file, graphics.DataOffset);
        narc[at] = GraphicsFile.Repack(original, file);
    }

    private static TrainerSpriteImport ImportGen5(Narc narc, int first, PngImage png, bool keepAnimation)
    {
        Picture sheet = Read(narc, first, 8, true);
        RgbaImage image = png.Image;
        if (image.Width == sheet.Width && image.Height == sheet.Height)
        {
            // Pieces sheet: the original animation is kept.
            (byte[] parts, List<uint> colors) = SpriteColors.Resolve(png, sheet.Palette, 1 << sheet.BitDepth);
            byte[] original = narc[first + 1];
            byte[] file = (byte[])Unpack(original).Clone();
            var graphics = Ncgr.Parse(file);
            NcgrEncoding.PackIndices(graphics, parts).CopyTo(file, graphics.DataOffset);
            narc[first + 1] = GraphicsFile.Repack(original, file);
            bool isRecolored = WritePalette(narc, first + 7, sheet.Palette, colors);
            return new TrainerSpriteImport(isRecolored, false, "Planche animée : " + Describe(parts, isRecolored));
        }

        if (image.Width != Pose || image.Height != Pose)
        {
            throw new InvalidDataException($"L'image doit faire 80x80 pixels (image fixe) ou {sheet.Width}x{sheet.Height} (planche animée).");
        }

        Picture old = Read(narc, first, 8, false);
        (byte[] indices, List<uint> palette) = SpriteColors.Resolve(png, old.Palette, 1 << old.BitDepth);
        bool isSameDrawing = indices.AsSpan().SequenceEqual(old.Indices);
        if (!isSameDrawing && !old.IsEmpty)
        {
            byte[] original = narc[first];
            byte[] file = (byte[])Unpack(original).Clone();
            var graphics = Ncgr.Parse(file);
            NcgrEncoding.PackIndices(PoseLayout(graphics, 0, graphics.Data.Length), indices).CopyTo(file, graphics.DataOffset);
            narc[first] = GraphicsFile.Repack(original, file);
        }

        bool isStill = !isSameDrawing && !keepAnimation;
        if (isStill)
        {
            ReplaceAnimation(narc, first + 1, first + 2, indices, Pose);
        }

        bool hasChanged = WritePalette(narc, first + 7, old.Palette, palette);
        return new TrainerSpriteImport(hasChanged, isStill, Describe(indices, hasChanged)
            + (isStill ? " En combat, cette image fixe remplace l'animation d'origine." : ""));
    }

    /// <summary>
    /// Replaces the battle animation with the image. The files that follow <paramref name="cells"/> are
    /// cells, animations, multicells, general animation (kept) and rectangles.
    /// </summary>
    internal static void ReplaceAnimation(Narc narc, int sheet, int cells, ReadOnlySpan<byte> indices, int size)
    {
        var current = new AnimatedSpriteFiles(Unpack(narc[sheet]), Unpack(narc[cells]), Unpack(narc[cells + 1]), Unpack(narc[cells + 2]), Unpack(narc[cells + 4]));
        AnimatedSpriteFiles files = StillAnimation.Build(current, Unpack(narc[cells + 3]), indices, size, size);
        narc[sheet] = GraphicsFile.Repack(narc[sheet], files.Sheet);
        narc[cells] = GraphicsFile.Repack(narc[cells], files.Cells);
        narc[cells + 1] = GraphicsFile.Repack(narc[cells + 1], files.CellAnimations);
        narc[cells + 2] = GraphicsFile.Repack(narc[cells + 2], files.MultiCells);
        narc[cells + 4] = GraphicsFile.Repack(narc[cells + 4], files.Quads);
    }

    private static bool WritePalette(Narc narc, int at, uint[] old, List<uint> colors)
    {
        bool hasChanged = Enumerable.Range(1, Math.Min(colors.Count, old.Length) - 1).Any(i => (colors[i] | 0xFF000000) != (old[i] | 0xFF000000));
        if (hasChanged)
        {
            narc[at] = GraphicsFile.Repack(narc[at], NcgrEncoding.WriteNclrColors(Unpack(narc[at]), 0, colors));
        }

        return hasChanged;
    }

    private static string Describe(byte[] indices, bool isPaletteChanged)
    {
        int used = indices.Where(i => i != 0).Distinct().Count();
        return $"Sprite importé ({used} couleurs{(isPaletteChanged ? "" : ", palette inchangée")}).";
    }
}
