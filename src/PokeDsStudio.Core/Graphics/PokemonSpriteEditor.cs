using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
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
public sealed record SpriteImportResult(bool IsPaletteChanged, int ColorCount, bool IsCornerCleared, string Message);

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

    /// <summary>Creates a sprite editor for a ROM project, optionally reusing an existing sprite reader.</summary>
    public PokemonSpriteEditor(RomProject project, PokemonSprites? sprites = null)
    {
        _project = project;
        _sprites = sprites;
    }

    /// <summary>True if the ROM has the Pokémon sprite files.</summary>
    public bool IsSupported
    {
        get
        {
            return _project.Has(GameFile.PokemonSprites);
        }
    }

    private bool IsGen4
    {
        get
        {
            return _project.Game.Generation == 4;
        }
    }

    /// <summary>Expected size of imported/exported images.</summary>
    public (int Width, int Height) SheetSize
    {
        get
        {
            return IsGen4 ? (160, 80) : (96, 96);
        }
    }

    // ------------------------------------------------------------------ Low-level reading

    private sealed record SpriteFiles(int GfxIndex, int PaletteIndex, int ShinyIndex);

    private SpriteFiles Locate(Narc narc, int species, bool isBack, bool isFemale)
    {
        if (IsGen4)
        {
            int b = species * 6;
            if (b + 5 >= narc.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(species), "Pas de sprite pour cette espèce.");
            }

            int male = b + (isBack ? 1 : 3);
            int fem = b + (isBack ? 0 : 2);
            int gfx = isFemale && narc[fem].Length > 0 ? fem : narc[male].Length > 0 ? male : fem;
            return new SpriteFiles(gfx, b + 4, b + 5);
        }
        else
        {
            int b = species * 20;
            if (b + 19 >= narc.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(species), "Pas de sprite pour cette espèce.");
            }

            int male = b + (isBack ? 9 : 0);
            int fem = b + (isBack ? 10 : 1);
            int gfx = isFemale && narc[fem].Length > 0 ? fem : narc[male].Length > 0 ? male : fem;
            return new SpriteFiles(gfx, b + 18, b + 19);
        }
    }

    private static byte[] Unpack(byte[] data)
    {
        return GraphicsFile.Unpack(data);
    }

    /// <summary>Recompresses with the same format as the original (LZ10/LZ11), or not at all.</summary>
    private static byte[] Repack(byte[] original, byte[] data)
    {
        return GraphicsFile.Repack(original, data);
    }

    /// <summary>Decodable NCGR (decrypted in Gen 4, split into OAM blocks in Gen 5) and its indices.</summary>
    private (Ncgr Layout, byte[] Indices) ReadGraphics(byte[] file)
    {
        var parsed = Ncgr.Parse(file);
        Ncgr layout;
        if (IsGen4)
        {
            byte[] plain = (byte[])parsed.Data.Clone();
            if (_project.Game.Family == GameFamily.DiamondPearl)
            {
                PokemonSprites.DecryptBackToFront(plain);
            }
            else
            {
                PokemonSprites.DecryptFrontToBack(plain);
            }

            layout = new Ncgr { TilesWide = parsed.TilesWide, TilesTall = parsed.TilesTall, BitDepth = parsed.BitDepth, IsScanned = true, Data = plain };
        }
        else
        {
            layout = parsed.TilesWide == 12 && parsed.TilesTall == 12
                ? new Ncgr { TilesWide = 12, TilesTall = 12, BitDepth = parsed.BitDepth, Data = parsed.Data, Blocks = s_gen5Blocks }
                : new Ncgr { TilesWide = parsed.TilesWide, TilesTall = parsed.TilesTall, BitDepth = parsed.BitDepth, Data = parsed.Data };
        }

        return (layout, layout.GetIndices());
    }

    private static readonly (int, int, int, int)[] s_gen5Blocks = [(0, 0, 8, 8), (8, 0, 4, 8), (0, 8, 8, 4), (8, 8, 4, 4)];

    // ------------------------------------------------------------------ Export

    /// <summary>Indexed PNG of the sprite (normal or shiny palette).</summary>
    public byte[] ExportPng(int species, bool isBack, bool isShiny = false, bool isFemale = false)
    {
        Narc narc = _project.GetNarc(GameFile.PokemonSprites);
        SpriteFiles files = Locate(narc, species, isBack, isFemale);
        (Ncgr layout, byte[] indices) = ReadGraphics(Unpack(narc[files.GfxIndex]));
        uint[] palette = Nclr.Parse(Unpack(narc[isShiny ? files.ShinyIndex : files.PaletteIndex])).Palettes[0];
        uint[] pngPalette = palette.Take(1 << layout.BitDepth).Select((c, i) => i == 0 ? c & 0x00FFFFFF : c | 0xFF000000).ToArray();
        return PngCodec.EncodeIndexed(layout.Width, layout.Height, indices, pngPalette);
    }

    // ------------------------------------------------------------------ Import

    /// <summary>
    /// Decodes a PNG and stores it as the front or back sprite of a species, returning the import result.
    /// </summary>
    public SpriteImportResult ImportPng(int species, bool isBack, ReadOnlySpan<byte> png,
        ShinyPaletteMode shinyMode = ShinyPaletteMode.Keep, bool isFemale = false, bool keepAnimation = false)
    {
        PngImage decoded = PngCodec.Decode(png);
        Narc narc = _project.GetNarc(GameFile.PokemonSprites);
        SpriteFiles files = Locate(narc, species, isBack, isFemale);
        byte[] gfxOriginal = narc[files.GfxIndex];
        byte[] gfxFile = Unpack(gfxOriginal);
        (Ncgr layout, byte[] oldIndices) = ReadGraphics(gfxFile);
        byte[] palOriginal = narc[files.PaletteIndex];
        byte[] palFile = Unpack(palOriginal);
        uint[] oldPalette = Nclr.Parse(palFile).Palettes[0];

        // Gen 5: the sheet of animated pieces is recognized by its size; its animation is then kept.
        bool isSheet = !IsGen4 && decoded.Image.Width == SheetAnimated.Width && decoded.Image.Height == SheetAnimated.Height;
        if (isSheet)
        {
            files = files with { GfxIndex = AnimatedIndex(narc, files.GfxIndex) };
            gfxOriginal = narc[files.GfxIndex];
            gfxFile = Unpack(gfxOriginal);
            layout = Ncgr.Parse(gfxFile);
            oldIndices = layout.GetIndices();
        }

        int w = layout.Width;
        int h = layout.Height;
        RgbaImage image = decoded.Image;
        byte[]? pngIndices = decoded.Indices;
        if (IsGen4 && image.Width == w / 2 && image.Height == h)
        {
            // A single 80x80 image: used for both the still image and the animation one.
            image = SideBySide(image);
            pngIndices = pngIndices is null ? null : SideBySide(pngIndices, image.Width / 2, image.Height);
        }

        if (image.Width != w || image.Height != h)
        {
            throw new InvalidDataException(IsGen4
                ? $"L'image doit faire {w}x{h} (planche de deux images) ou {w / 2}x{h} pixels."
                : $"L'image doit faire {w}x{h} pixels (image fixe) ou {SheetAnimated.Width}x{SheetAnimated.Height} (planche animée).");
        }

        int maxColors = 1 << layout.BitDepth;
        (byte[] indices, List<uint> newPalette) = SpriteColors.Resolve(new PngImage(image, pngIndices, decoded.Palette), oldPalette, maxColors);

        // Gen 4 encryption requires a null first (Pt/HGSS) or last (DP) word: 4 transparent pixels.
        bool isCornerCleared = false;
        if (IsGen4)
        {
            int start = _project.Game.Family == GameFamily.DiamondPearl ? indices.Length - 4 : 0;
            for (int i = start; i < start + 4; i++)
            {
                if (indices[i] != 0)
                {
                    indices[i] = 0;
                    isCornerCleared = true;
                }
            }
        }

        // Graphics.
        byte[] packed = NcgrEncoding.PackIndices(layout, indices);
        if (IsGen4)
        {
            byte[] original = Ncgr.Parse(gfxFile).Data;
            packed = _project.Game.Family == GameFamily.DiamondPearl
                ? EncryptBackToFront(packed, Seed(original, isFromEnd: true))
                : EncryptFrontToBack(packed, Seed(original, isFromEnd: false));
        }

        byte[] newGfx = (byte[])gfxFile.Clone();
        packed.CopyTo(newGfx, Ncgr.Parse(gfxFile).DataOffset);
        bool isSameDrawing = indices.AsSpan().SequenceEqual(oldIndices);
        if (!isSameDrawing)
        {
            narc[files.GfxIndex] = Repack(gfxOriginal, newGfx);
        }

        // Gen 5: battles display the animated pieces, not this image.
        bool isStill = false;
        if (!IsGen4 && !isSheet && !isSameDrawing && !keepAnimation)
        {
            ReplaceAnimation(narc, species, isBack, w);
            isStill = true;
        }

        // Palettes.
        bool isPaletteChanged = Enumerable.Range(0, Math.Min(maxColors, oldPalette.Length))
            .Any(i => i > 0 && (newPalette[i] | 0xFF000000) != (oldPalette[i] | 0xFF000000));
        if (isPaletteChanged)
        {
            narc[files.PaletteIndex] = Repack(palOriginal, NcgrEncoding.WriteNclrColors(palFile, 0, newPalette));
            if (shinyMode == ShinyPaletteMode.Recalculate)
            {
                byte[] shinyOriginal = narc[files.ShinyIndex];
                byte[] shinyFile = Unpack(shinyOriginal);
                uint[] oldShiny = Nclr.Parse(shinyFile).Palettes[0];
                List<uint> newShiny = RecalculateShiny(oldPalette, oldShiny, newPalette);
                narc[files.ShinyIndex] = Repack(shinyOriginal, NcgrEncoding.WriteNclrColors(shinyFile, 0, newShiny));
            }
        }

        _project.MarkDirty(GameFile.PokemonSprites);
        _sprites?.Invalidate(species);

        int used = indices.Where(i => i != 0).Distinct().Count();
        string msg = isPaletteChanged
            ? $"Sprite importé ({used} couleurs). La palette a changé : elle est commune à la face et au dos."
            : $"Sprite importé ({used} couleurs, palette inchangée).";
        if (isSheet)
        {
            msg = "Planche animée : " + msg;
        }

        if (isStill)
        {
            msg += " En combat, cette image fixe remplace l'animation d'origine.";
        }

        if (isCornerCleared)
        {
            msg += " Les 4 pixels du coin ont été rendus transparents (contrainte du format Gen 4).";
        }

        return new SpriteImportResult(isPaletteChanged, used, isCornerCleared, msg);
    }

    // ------------------------------------------------------------------ Animation (Gen 5)

    /// <summary>Size of the sheet of animated pieces (Gen 5).</summary>
    public static (int Width, int Height) SheetAnimated
    {
        get
        {
            return (256, 128);
        }
    }

    /// <summary>True if the game is Gen 5, whose sprites have an animated sheet.</summary>
    public bool HasAnimatedSheet
    {
        get
        {
            return !IsGen4;
        }
    }

    /// <summary>Animated sheet matching a still image: two files further.</summary>
    private static int AnimatedIndex(Narc narc, int stillIndex)
    {
        return stillIndex + 2 < narc.Count && narc[stillIndex + 2].Length > 0 ? stillIndex + 2 : throw new InvalidDataException("Ce sprite n'a pas de planche animée.");
    }

    /// <summary>Animated sprite, or null if there is none.</summary>
    public AnimatedSprite? GetAnimation(int species, bool isBack, bool isShiny = false, bool isFemale = false)
    {
        if (IsGen4)
        {
            return null;
        }

        try
        {
            Narc narc = _project.GetNarc(GameFile.PokemonSprites);
            SpriteFiles files = Locate(narc, species, isBack, isFemale);
            int cells = species * 20 + (isBack ? 13 : 4);
            uint[] palette = Nclr.Parse(Unpack(narc[isShiny ? files.ShinyIndex : files.PaletteIndex])).Palettes[0];
            return new AnimatedSprite(Unpack(narc[AnimatedIndex(narc, files.GfxIndex)]), Unpack(narc[cells]), Unpack(narc[cells + 1]),
                Unpack(narc[cells + 2]), Unpack(narc[cells + 3]), palette);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Indexed PNG of the sheet of animated pieces (Gen 5).</summary>
    public byte[] ExportAnimatedSheet(int species, bool isBack, bool isShiny = false, bool isFemale = false)
    {
        Narc narc = _project.GetNarc(GameFile.PokemonSprites);
        SpriteFiles files = Locate(narc, species, isBack, isFemale);
        var sheet = Ncgr.Parse(Unpack(narc[AnimatedIndex(narc, files.GfxIndex)]));
        uint[] palette = Nclr.Parse(Unpack(narc[isShiny ? files.ShinyIndex : files.PaletteIndex])).Palettes[0];
        return PngCodec.EncodeIndexed(sheet.Width, sheet.Height, sheet.GetIndices(),
            palette.Take(1 << sheet.BitDepth).Select((c, i) => i == 0 ? c & 0x00FFFFFF : c | 0xFF000000).ToArray());
    }

    /// <summary>
    /// Replaces the animation with the image. Since the cells are shared between male and female, the other sex's sheet
    /// gets its own still image, at the same place.
    /// </summary>
    private static void ReplaceAnimation(Narc narc, int species, bool isBack, int size)
    {
        int b = species * 20 + (isBack ? 9 : 0);
        int cells = b + 4;
        for (int sex = 1; sex >= 0; sex--)
        {
            if (narc[b + sex].Length == 0 || narc[b + 2 + sex].Length == 0)
            {
                continue;
            }

            var still = Ncgr.Parse(Unpack(narc[b + sex]));
            byte[] own = new Ncgr { TilesWide = still.TilesWide, TilesTall = still.TilesTall, BitDepth = still.BitDepth, Data = still.Data, Blocks = s_gen5Blocks }.GetIndices();
            if (sex == 1)
            {
                // Sheet only: its cells will be those of the main image, written afterwards.
                byte[] original = narc[b + 3];
                byte[] file = (byte[])Unpack(original).Clone();
                var sheet = Ncgr.Parse(file);
                byte[] plane = new byte[sheet.Width * sheet.Height];
                for (int y = 0; y < size; y++)
                {
                    own.AsSpan(y * size, size).CopyTo(plane.AsSpan(y * sheet.Width));
                }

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
        byte[] indices = new byte[n];
        var lookup = new Dictionary<uint, int>();
        for (int i = 1; i < Math.Min(maxColors, oldPalette.Length); i++)
        {
            lookup.TryAdd(oldPalette[i] | 0xFF000000, i);
        }

        bool areAllKnown = true;
        for (int i = 0; i < n && areAllKnown; i++)
        {
            uint c = BitConverter.ToUInt32(image.Pixels, i * 4);
            if (c >> 24 < 128)
            {
                continue;
            }

            if (lookup.TryGetValue(NcgrEncoding.ToDsColor(c), out int idx))
            {
                indices[i] = (byte)idx;
            }
            else
            {
                areAllKnown = false;
            }
        }

        if (areAllKnown)
        {
            return (indices, oldPalette.Take(maxColors).ToList());
        }

        (List<uint> palette, int[] mapped) = NcgrEncoding.Quantize(image, maxColors - 1);
        var newPalette = new List<uint> { oldPalette[0] };
        newPalette.AddRange(palette);
        while (newPalette.Count < maxColors)
        {
            newPalette.Add(oldPalette.Length > newPalette.Count ? oldPalette[newPalette.Count] : 0xFF000000);
        }

        for (int i = 0; i < n; i++)
        {
            indices[i] = (byte)(mapped[i] < 0 ? 0 : mapped[i] + 1);
        }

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
            int Shift(int ch)
            {
                return Math.Clamp((int)((c >> ch) & 0xFF) + (int)((oldShiny[j] >> ch) & 0xFF) - (int)((oldNormal[j] >> ch) & 0xFF), 0, 255);
            }

            result.Add(NcgrEncoding.ToDsColor((uint)Shift(0) | (uint)Shift(8) << 8 | (uint)Shift(16) << 16 | 0xFF000000));
        }

        return result;
    }

    private static RgbaImage SideBySide(RgbaImage frame)
    {
        int w = frame.Width;
        int h = frame.Height;
        byte[] px = new byte[w * 2 * h * 4];
        for (int y = 0; y < h; y++)
        {
            frame.Pixels.AsSpan(y * w * 4, w * 4).CopyTo(px.AsSpan(y * w * 8));
            frame.Pixels.AsSpan(y * w * 4, w * 4).CopyTo(px.AsSpan(y * w * 8 + w * 4));
        }

        return new RgbaImage(w * 2, h, px);
    }

    private static byte[] SideBySide(byte[] indices, int w, int h)
    {
        byte[] result = new byte[w * 2 * h];
        for (int y = 0; y < h; y++)
        {
            indices.AsSpan(y * w, w).CopyTo(result.AsSpan(y * w * 2));
            indices.AsSpan(y * w, w).CopyTo(result.AsSpan(y * w * 2 + w));
        }

        return result;
    }

    // ------------------------------------------------------------------ Gen 4 encryption

    /// <summary>Encryption seed: first (Pt/HGSS) or last (DP) word of the original encrypted data.</summary>
    internal static uint Seed(byte[] encrypted, bool isFromEnd)
    {
        int n = encrypted.Length & ~1;
        return isFromEnd ? (uint)(encrypted[n - 2] | encrypted[n - 1] << 8) : (uint)(encrypted[0] | encrypted[1] << 8);
    }

    internal static byte[] EncryptFrontToBack(byte[] plain, uint seed)
    {
        byte[] data = (byte[])plain.Clone();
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
        byte[] data = (byte[])plain.Clone();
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
