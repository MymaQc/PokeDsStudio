using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Graphics;

/// <summary>What to do with the shiny palette when the import changes the colors?</summary>
public enum ShinyPaletteMode
{
    /// <summary>The game's shiny palette is kept as is.</summary>
    Keep,
    /// <summary>
    /// Recalculated: each new color gets the same shift as the closest original color
    /// between its normal and shiny versions.
    /// </summary>
    Recalculate,
}

/// <summary>Result of an import: what changed, to show to the user.</summary>
public sealed record SpriteImportResult(bool PaletteChanged, int ColorCount, bool CornerCleared, string Message);

/// <summary>
/// PNG export and import of battle sprites (front/back, normal), Gen 4 and Gen 5.
/// <para>The export produces an indexed PNG: reimported as is, it gives back exactly the same bytes.
/// Gen 4: 160x80 sheet (two 80x80 images: the still image and the animation one);
/// Gen 5: 96x96 image.</para>
/// <para>On import, an indexed PNG with at most 16 colors is taken as is (index 0 = transparent).
/// Otherwise the colors are mapped to those of the current palette if they are all in it, or reduced
/// to 15 colors + transparent. Note: front and back share the same palette.</para>
/// </summary>
public sealed class PokemonSpriteEditor
{
    private readonly RomProject _project;
    private readonly PokemonSprites? _sprites;

    public PokemonSpriteEditor(RomProject project, PokemonSprites? sprites = null)
    {
        _project = project;
        _sprites = sprites;
    }

    public bool IsSupported => _project.Has(GameFile.PokemonSprites);

    private bool Gen4 => _project.Game.Generation == 4;

    /// <summary>Expected size of imported/exported images.</summary>
    public (int Width, int Height) SheetSize => Gen4 ? (160, 80) : (96, 96);

    // ------------------------------------------------------------------ Low-level reading

    private sealed record SpriteFiles(int GfxIndex, int PaletteIndex, int ShinyIndex);

    private SpriteFiles Locate(Narc narc, int species, bool back, bool female)
    {
        if (Gen4)
        {
            int b = species * 6;
            if (b + 5 >= narc.Count)
                throw new ArgumentOutOfRangeException(nameof(species), "Pas de sprite pour cette espèce.");
            int male = b + (back ? 1 : 3), fem = b + (back ? 0 : 2);
            int gfx = female && narc[fem].Length > 0 ? fem : narc[male].Length > 0 ? male : fem;
            return new SpriteFiles(gfx, b + 4, b + 5);
        }
        else
        {
            int b = species * 20;
            if (b + 19 >= narc.Count)
                throw new ArgumentOutOfRangeException(nameof(species), "Pas de sprite pour cette espèce.");
            int male = b + (back ? 9 : 0), fem = b + (back ? 10 : 1);
            int gfx = female && narc[fem].Length > 0 ? fem : narc[male].Length > 0 ? male : fem;
            return new SpriteFiles(gfx, b + 18, b + 19);
        }
    }

    private static byte[] Unpack(byte[] data) => GraphicsFile.Unpack(data);

    /// <summary>Recompresses with the same format as the original (LZ10/LZ11), or not at all.</summary>
    private static byte[] Repack(byte[] original, byte[] data) => GraphicsFile.Repack(original, data);

    /// <summary>Decodable NCGR (decrypted in Gen 4, split into OAM blocks in Gen 5) and its indices.</summary>
    private (Ncgr Layout, byte[] Indices) ReadGraphics(byte[] file)
    {
        var parsed = Ncgr.Parse(file);
        Ncgr layout;
        if (Gen4)
        {
            var plain = (byte[])parsed.Data.Clone();
            if (_project.Game.Family == GameFamily.DiamondPearl)
                PokemonSprites.DecryptBackToFront(plain);
            else
                PokemonSprites.DecryptFrontToBack(plain);
            layout = new Ncgr { TilesWide = parsed.TilesWide, TilesTall = parsed.TilesTall, BitDepth = parsed.BitDepth, Scanned = true, Data = plain };
        }
        else
        {
            layout = parsed.TilesWide == 12 && parsed.TilesTall == 12
                ? new Ncgr { TilesWide = 12, TilesTall = 12, BitDepth = parsed.BitDepth, Data = parsed.Data, Blocks = Gen5Blocks }
                : new Ncgr { TilesWide = parsed.TilesWide, TilesTall = parsed.TilesTall, BitDepth = parsed.BitDepth, Data = parsed.Data };
        }
        return (layout, layout.GetIndices());
    }

    private static readonly (int, int, int, int)[] Gen5Blocks = [(0, 0, 8, 8), (8, 0, 4, 8), (0, 8, 8, 4), (8, 8, 4, 4)];

    // ------------------------------------------------------------------ Export

    /// <summary>Indexed PNG of the sprite (normal or shiny palette).</summary>
    public byte[] ExportPng(int species, bool back, bool shiny = false, bool female = false)
    {
        var narc = _project.GetNarc(GameFile.PokemonSprites);
        var files = Locate(narc, species, back, female);
        var (layout, indices) = ReadGraphics(Unpack(narc[files.GfxIndex]));
        var palette = Nclr.Parse(Unpack(narc[shiny ? files.ShinyIndex : files.PaletteIndex])).Palettes[0];
        var pngPalette = palette.Take(1 << layout.BitDepth).Select((c, i) => i == 0 ? c & 0x00FFFFFF : c | 0xFF000000).ToArray();
        return PngCodec.EncodeIndexed(layout.Width, layout.Height, indices, pngPalette);
    }

    // ------------------------------------------------------------------ Import

    public SpriteImportResult ImportPng(int species, bool back, ReadOnlySpan<byte> png,
        ShinyPaletteMode shinyMode = ShinyPaletteMode.Keep, bool female = false, bool keepAnimation = false)
    {
        var decoded = PngCodec.Decode(png);
        var narc = _project.GetNarc(GameFile.PokemonSprites);
        var files = Locate(narc, species, back, female);
        var gfxOriginal = narc[files.GfxIndex];
        var gfxFile = Unpack(gfxOriginal);
        var (layout, oldIndices) = ReadGraphics(gfxFile);
        var palOriginal = narc[files.PaletteIndex];
        var palFile = Unpack(palOriginal);
        var oldPalette = Nclr.Parse(palFile).Palettes[0];

        // Gen 5: the sheet of animated pieces is recognized by its size; its animation is then kept.
        bool sheet = !Gen4 && decoded.Image.Width == SheetAnimated.Width && decoded.Image.Height == SheetAnimated.Height;
        if (sheet)
        {
            files = files with { GfxIndex = AnimatedIndex(narc, files.GfxIndex) };
            gfxOriginal = narc[files.GfxIndex];
            gfxFile = Unpack(gfxOriginal);
            layout = Ncgr.Parse(gfxFile);
            oldIndices = layout.GetIndices();
        }

        int w = layout.Width, h = layout.Height;
        var image = decoded.Image;
        byte[]? pngIndices = decoded.Indices;
        if (Gen4 && image.Width == w / 2 && image.Height == h)
        {
            // A single 80x80 image: used for both the still image and the animation one.
            image = SideBySide(image);
            pngIndices = pngIndices is null ? null : SideBySide(pngIndices, image.Width / 2, image.Height);
        }
        if (image.Width != w || image.Height != h)
            throw new InvalidDataException(Gen4
                ? $"L'image doit faire {w}x{h} (planche de deux images) ou {w / 2}x{h} pixels."
                : $"L'image doit faire {w}x{h} pixels (image fixe) ou {SheetAnimated.Width}x{SheetAnimated.Height} (planche animée).");

        int maxColors = 1 << layout.BitDepth;
        var (indices, newPalette) = SpriteColors.Resolve(new PngImage(image, pngIndices, decoded.Palette), oldPalette, maxColors);

        // Gen 4 encryption requires a null first (Pt/HGSS) or last (DP) word: 4 transparent pixels.
        bool cornerCleared = false;
        if (Gen4)
        {
            int start = _project.Game.Family == GameFamily.DiamondPearl ? indices.Length - 4 : 0;
            for (int i = start; i < start + 4; i++)
                if (indices[i] != 0)
                {
                    indices[i] = 0;
                    cornerCleared = true;
                }
        }

        // Graphics.
        var packed = NcgrEncoding.PackIndices(layout, indices);
        if (Gen4)
        {
            var original = Ncgr.Parse(gfxFile).Data;
            packed = _project.Game.Family == GameFamily.DiamondPearl
                ? EncryptBackToFront(packed, Seed(original, fromEnd: true))
                : EncryptFrontToBack(packed, Seed(original, fromEnd: false));
        }
        var newGfx = (byte[])gfxFile.Clone();
        packed.CopyTo(newGfx, Ncgr.Parse(gfxFile).DataOffset);
        bool sameDrawing = indices.AsSpan().SequenceEqual(oldIndices);
        if (!sameDrawing)
            narc[files.GfxIndex] = Repack(gfxOriginal, newGfx);

        // Gen 5: battles display the animated pieces, not this image.
        bool still = false;
        if (!Gen4 && !sheet && !sameDrawing && !keepAnimation)
        {
            ReplaceAnimation(narc, species, back, w);
            still = true;
        }

        // Palettes.
        bool paletteChanged = Enumerable.Range(0, Math.Min(maxColors, oldPalette.Length))
            .Any(i => i > 0 && (newPalette[i] | 0xFF000000) != (oldPalette[i] | 0xFF000000));
        if (paletteChanged)
        {
            narc[files.PaletteIndex] = Repack(palOriginal, NcgrEncoding.WriteNclrColors(palFile, 0, newPalette));
            if (shinyMode == ShinyPaletteMode.Recalculate)
            {
                var shinyOriginal = narc[files.ShinyIndex];
                var shinyFile = Unpack(shinyOriginal);
                var oldShiny = Nclr.Parse(shinyFile).Palettes[0];
                var newShiny = RecalculateShiny(oldPalette, oldShiny, newPalette);
                narc[files.ShinyIndex] = Repack(shinyOriginal, NcgrEncoding.WriteNclrColors(shinyFile, 0, newShiny));
            }
        }

        _project.MarkDirty(GameFile.PokemonSprites);
        _sprites?.Invalidate(species);

        int used = indices.Where(i => i != 0).Distinct().Count();
        string msg = paletteChanged
            ? $"Sprite importé ({used} couleurs). La palette a changé : elle est commune à la face et au dos."
            : $"Sprite importé ({used} couleurs, palette inchangée).";
        if (sheet)
            msg = "Planche animée : " + msg;
        if (still)
            msg += " En combat, cette image fixe remplace l'animation d'origine.";
        if (cornerCleared)
            msg += " Les 4 pixels du coin ont été rendus transparents (contrainte du format Gen 4).";
        return new SpriteImportResult(paletteChanged, used, cornerCleared, msg);
    }

    // ------------------------------------------------------------------ Animation (Gen 5)

    /// <summary>Size of the sheet of animated pieces (Gen 5).</summary>
    public static (int Width, int Height) SheetAnimated => (256, 128);

    public bool HasAnimatedSheet => !Gen4;

    /// <summary>Animated sheet matching a still image: two files further.</summary>
    private static int AnimatedIndex(Narc narc, int stillIndex) =>
        stillIndex + 2 < narc.Count && narc[stillIndex + 2].Length > 0 ? stillIndex + 2 : throw new InvalidDataException("Ce sprite n'a pas de planche animée.");

    /// <summary>Animated sprite, or null if there is none.</summary>
    public AnimatedSprite? GetAnimation(int species, bool back, bool shiny = false, bool female = false)
    {
        if (Gen4)
            return null;
        try
        {
            var narc = _project.GetNarc(GameFile.PokemonSprites);
            var files = Locate(narc, species, back, female);
            int cells = species * 20 + (back ? 13 : 4);
            var palette = Nclr.Parse(Unpack(narc[shiny ? files.ShinyIndex : files.PaletteIndex])).Palettes[0];
            return new AnimatedSprite(Unpack(narc[AnimatedIndex(narc, files.GfxIndex)]), Unpack(narc[cells]), Unpack(narc[cells + 1]),
                Unpack(narc[cells + 2]), Unpack(narc[cells + 3]), palette);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Indexed PNG of the sheet of animated pieces (Gen 5).</summary>
    public byte[] ExportAnimatedSheet(int species, bool back, bool shiny = false, bool female = false)
    {
        var narc = _project.GetNarc(GameFile.PokemonSprites);
        var files = Locate(narc, species, back, female);
        var sheet = Ncgr.Parse(Unpack(narc[AnimatedIndex(narc, files.GfxIndex)]));
        var palette = Nclr.Parse(Unpack(narc[shiny ? files.ShinyIndex : files.PaletteIndex])).Palettes[0];
        return PngCodec.EncodeIndexed(sheet.Width, sheet.Height, sheet.GetIndices(),
            palette.Take(1 << sheet.BitDepth).Select((c, i) => i == 0 ? c & 0x00FFFFFF : c | 0xFF000000).ToArray());
    }

    /// <summary>
    /// Replaces the animation with the image. Since the cells are shared between male and female, the other sex's sheet
    /// gets its own still image, at the same place.
    /// </summary>
    private static void ReplaceAnimation(Narc narc, int species, bool back, int size)
    {
        int b = species * 20 + (back ? 9 : 0);
        int cells = b + 4;
        for (int sex = 1; sex >= 0; sex--)
        {
            if (narc[b + sex].Length == 0 || narc[b + 2 + sex].Length == 0)
                continue;
            var still = Ncgr.Parse(Unpack(narc[b + sex]));
            var own = new Ncgr { TilesWide = still.TilesWide, TilesTall = still.TilesTall, BitDepth = still.BitDepth, Data = still.Data, Blocks = Gen5Blocks }.GetIndices();
            if (sex == 1)
            {
                // Sheet only: its cells will be those of the main image, written afterwards.
                var original = narc[b + 3];
                var file = (byte[])Unpack(original).Clone();
                var sheet = Ncgr.Parse(file);
                var plane = new byte[sheet.Width * sheet.Height];
                for (int y = 0; y < size; y++)
                    own.AsSpan(y * size, size).CopyTo(plane.AsSpan(y * sheet.Width));
                NcgrEncoding.PackIndices(sheet, plane).CopyTo(file, sheet.DataOffset);
                narc[b + 3] = Repack(original, file);
            }
            else
            {
                Trainers.TrainerSpriteEditor.ReplaceAnimation(narc, b + 2, cells, own, size);
            }
        }
    }

    /// <summary>
    /// Indices for an RGBA image: colors taken from the current palette if they are all in it,
    /// otherwise reduction to (maxColors - 1) colors, index 0 remaining transparency.
    /// </summary>
    internal static (byte[] Indices, List<uint> Palette) MapColors(RgbaImage image, uint[] oldPalette, int maxColors)
    {
        int n = image.Width * image.Height;
        var indices = new byte[n];
        var lookup = new Dictionary<uint, int>();
        for (int i = 1; i < Math.Min(maxColors, oldPalette.Length); i++)
            lookup.TryAdd(oldPalette[i] | 0xFF000000, i);

        bool allKnown = true;
        for (int i = 0; i < n && allKnown; i++)
        {
            uint c = BitConverter.ToUInt32(image.Pixels, i * 4);
            if (c >> 24 < 128)
                continue;
            if (lookup.TryGetValue(NcgrEncoding.ToDsColor(c), out int idx))
                indices[i] = (byte)idx;
            else
                allKnown = false;
        }
        if (allKnown)
            return (indices, oldPalette.Take(maxColors).ToList());

        var (palette, mapped) = NcgrEncoding.Quantize(image, maxColors - 1);
        var newPalette = new List<uint> { oldPalette[0] };
        newPalette.AddRange(palette);
        while (newPalette.Count < maxColors)
            newPalette.Add(oldPalette.Length > newPalette.Count ? oldPalette[newPalette.Count] : 0xFF000000);
        for (int i = 0; i < n; i++)
            indices[i] = (byte)(mapped[i] < 0 ? 0 : mapped[i] + 1);
        return (indices, newPalette);
    }

    private static List<uint> RecalculateShiny(uint[] oldNormal, uint[] oldShiny, List<uint> newNormal)
    {
        var result = new List<uint>(newNormal.Count) { oldShiny[0] };
        var reference = oldNormal.Skip(1).ToList();
        for (int i = 1; i < newNormal.Count; i++)
        {
            int j = NcgrEncoding.Nearest(reference, newNormal[i]) + 1;
            uint c = newNormal[i];
            int Shift(int ch) => Math.Clamp((int)((c >> ch) & 0xFF) + (int)((oldShiny[j] >> ch) & 0xFF) - (int)((oldNormal[j] >> ch) & 0xFF), 0, 255);
            result.Add(NcgrEncoding.ToDsColor((uint)Shift(0) | (uint)Shift(8) << 8 | (uint)Shift(16) << 16 | 0xFF000000));
        }
        return result;
    }

    private static RgbaImage SideBySide(RgbaImage frame)
    {
        int w = frame.Width, h = frame.Height;
        var px = new byte[w * 2 * h * 4];
        for (int y = 0; y < h; y++)
        {
            frame.Pixels.AsSpan(y * w * 4, w * 4).CopyTo(px.AsSpan(y * w * 8));
            frame.Pixels.AsSpan(y * w * 4, w * 4).CopyTo(px.AsSpan(y * w * 8 + w * 4));
        }
        return new RgbaImage(w * 2, h, px);
    }

    private static byte[] SideBySide(byte[] indices, int w, int h)
    {
        var result = new byte[w * 2 * h];
        for (int y = 0; y < h; y++)
        {
            indices.AsSpan(y * w, w).CopyTo(result.AsSpan(y * w * 2));
            indices.AsSpan(y * w, w).CopyTo(result.AsSpan(y * w * 2 + w));
        }
        return result;
    }

    // ------------------------------------------------------------------ Gen 4 encryption

    /// <summary>Encryption seed: first (Pt/HGSS) or last (DP) word of the original encrypted data.</summary>
    internal static uint Seed(byte[] encrypted, bool fromEnd)
    {
        int n = encrypted.Length & ~1;
        return fromEnd ? (uint)(encrypted[n - 2] | encrypted[n - 1] << 8) : (uint)(encrypted[0] | encrypted[1] << 8);
    }

    internal static byte[] EncryptFrontToBack(byte[] plain, uint seed)
    {
        var data = (byte[])plain.Clone();
        uint key = seed;
        for (int i = 0; i + 1 < data.Length; i += 2)
        {
            ushort v = (ushort)((data[i] | data[i + 1] << 8) ^ (key & 0xFFFF));
            data[i] = (byte)v;
            data[i + 1] = (byte)(v >> 8);
            key = unchecked(key * 1103515245 + 24691);
        }
        return data;
    }

    internal static byte[] EncryptBackToFront(byte[] plain, uint seed)
    {
        var data = (byte[])plain.Clone();
        int n = data.Length & ~1;
        uint key = seed;
        for (int i = n; i > 0; i -= 2)
        {
            ushort v = (ushort)((data[i - 2] | data[i - 1] << 8) ^ (key & 0xFFFF));
            data[i - 2] = (byte)v;
            data[i - 1] = (byte)(v >> 8);
            key = unchecked(key * 1103515245 + 24691);
        }
        return data;
    }
}
