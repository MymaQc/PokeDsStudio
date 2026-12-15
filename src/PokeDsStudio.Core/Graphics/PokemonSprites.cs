using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Graphics;

/// <summary>
/// Extracts Pokémon sprites directly from the user's ROM (no image is
/// shipped with the software). Gen 4: 6 files per species in "pokegra" —
/// [back ♀, back ♂, front ♀, front ♂, normal palette, shiny palette] — encrypted 160x80 images
/// (two 80x80 images side by side).
/// Gen 5: 20 files per species (LZ11) — [0] front 96x96 in tiles, [1] front ♀, [9] back, [10] back ♀,
/// [18] normal palette, [19] shiny palette (the rest is used for animations).
/// </summary>
public sealed class PokemonSprites
{
    private readonly RomProject _project;
    private readonly Dictionary<(int, bool, bool), RgbaImage?> _cache = [];

    /// <summary>Creates a sprite extractor for the given ROM project.</summary>
    public PokemonSprites(RomProject project)
    {
        _project = project;
    }

    /// <summary>True if the ROM has the Pokémon sprite files.</summary>
    public bool IsSupported
    {
        get
        {
            return _project.Has(GameFile.PokemonSprites);
        }
    }

    /// <summary>Returns the front sprite of a species, normal or shiny, or null if unavailable.</summary>
    public RgbaImage? GetFront(int species, bool isShiny = false)
    {
        return Get(species, isShiny, isBack: false);
    }

    /// <summary>Returns the back sprite of a species, normal or shiny, or null if unavailable.</summary>
    public RgbaImage? GetBack(int species, bool isShiny = false)
    {
        return Get(species, isShiny, isBack: true);
    }

    /// <summary>Forgets the cached images of a species (after a sprite import).</summary>
    public void Invalidate(int species)
    {
        foreach ((int, bool, bool) key in _cache.Keys.Where(k => k.Item1 == species).ToList())
        {
            _cache.Remove(key);
        }
    }

    private RgbaImage? Get(int species, bool isShiny, bool isBack)
    {
        if (!IsSupported)
        {
            return null;
        }

        if (_cache.TryGetValue((species, isShiny, isBack), out RgbaImage? cached))
        {
            return cached;
        }

        RgbaImage? image = null;
        try
        {
            Narc narc = _project.GetNarc(GameFile.PokemonSprites);
            image = _project.Game.Generation == 4
                ? LoadGen4(narc, species, isShiny, isBack)
                : LoadGen5(narc, species, isShiny, isBack);
        }
        catch (Exception)
        {
            // Unexpected data: no image rather than a UI crash.
        }

        _cache[(species, isShiny, isBack)] = image;
        return image;
    }

    private RgbaImage? LoadGen4(Narc narc, int species, bool isShiny, bool isBack)
    {
        int baseIndex = species * 6;
        if (baseIndex + 5 >= narc.Count)
        {
            return null;
        }

        int male = baseIndex + (isBack ? 1 : 3);
        int female = baseIndex + (isBack ? 0 : 2);
        byte[] gfxData = narc[male].Length > 0 ? narc[male] : narc[female];
        byte[] palData = narc[baseIndex + (isShiny ? 5 : 4)];
        if (gfxData.Length == 0 || palData.Length == 0)
        {
            return null;
        }

        gfxData = Unpack(gfxData);
        palData = Unpack(palData);

        var ncgr = Ncgr.Parse(gfxData);
        byte[] decrypted = (byte[])ncgr.Data.Clone();
        if (_project.Game.Family == GameFamily.DiamondPearl)
        {
            DecryptBackToFront(decrypted);
        }
        else
        {
            DecryptFrontToBack(decrypted);
        }

        uint[] palette = Nclr.Parse(palData).Palettes[0];
        RgbaImage full = new Ncgr
        {
            TilesWide = ncgr.TilesWide,
            TilesTall = ncgr.TilesTall,
            BitDepth = ncgr.BitDepth,
            IsScanned = true,
            Data = decrypted,
        }.Render(palette);

        // First frame of the animation (left half); cropped if the image really is 160x80.
        return full.Width >= 160 && full.Height >= 80 ? full.Crop(0, 0, 80, 80) : full;
    }

    private static RgbaImage? LoadGen5(Narc narc, int species, bool isShiny, bool isBack)
    {
        int baseIndex = species * 20;
        if (baseIndex + 19 >= narc.Count)
        {
            return null;
        }

        byte[] gfxData = narc[baseIndex + (isBack ? 9 : 0)];
        if (gfxData.Length == 0)
        {
            gfxData = narc[baseIndex + (isBack ? 10 : 1)];
        }

        byte[] palData = narc[baseIndex + (isShiny ? 19 : 18)];
        if (gfxData.Length == 0 || palData.Length == 0)
        {
            return null;
        }

        var ncgr = Ncgr.Parse(Unpack(gfxData));
        if (ncgr.TilesWide == 12 && ncgr.TilesTall == 12)
        {
            ncgr = new Ncgr
            {
                TilesWide = 12,
                TilesTall = 12,
                BitDepth = ncgr.BitDepth,
                Data = ncgr.Data,
                Blocks = s_gen5SpriteBlocks,
            };
        }

        return ncgr.Render(Nclr.Parse(Unpack(palData)).Palettes[0]);
    }

    /// <summary>96x96 image = OAM blocks 64x64, 32x64, 64x32 and 32x32 (in 8-pixel tiles).</summary>
    private static readonly (int, int, int, int)[] s_gen5SpriteBlocks = [(0, 0, 8, 8), (8, 0, 4, 8), (0, 8, 8, 4), (8, 8, 4, 4)];

    private static byte[] Unpack(byte[] data)
    {
        return GraphicsFile.Unpack(data);
    }

    // LCRNG encryption (x * 1103515245 + 24691) on 16-bit words: Platinum/HGSS from front to back…
    internal static void DecryptFrontToBack(byte[] data)
    {
        if (data.Length < 2)
        {
            return;
        }

        uint key = (uint)(data[0] | data[1] << 8);
        for (int i = 0; i + 1 < data.Length; i += 2)
        {
            ushort v = (ushort)((data[i] | data[i + 1] << 8) ^ (key & 0xFFFF));
            data[i] = (byte)v;
            data[i + 1] = (byte)(v >> 8);
            key = unchecked(key * 1103515245 + 24691);
        }
    }

    // … and Diamond/Pearl from back to front.
    internal static void DecryptBackToFront(byte[] data)
    {
        int n = data.Length & ~1;
        if (n < 2)
        {
            return;
        }

        uint key = (uint)(data[n - 2] | data[n - 1] << 8);
        for (int i = n; i > 0; i -= 2)
        {
            ushort v = (ushort)((data[i - 2] | data[i - 1] << 8) ^ (key & 0xFFFF));
            data[i - 2] = (byte)v;
            data[i - 1] = (byte)(v >> 8);
            key = unchecked(key * 1103515245 + 24691);
        }
    }
}
