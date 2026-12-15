using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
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

    public PokemonSprites(RomProject project) => _project = project;

    public bool IsSupported => _project.Has(GameFile.PokemonSprites);

    public RgbaImage? GetFront(int species, bool shiny = false) => Get(species, shiny, back: false);

    public RgbaImage? GetBack(int species, bool shiny = false) => Get(species, shiny, back: true);

    /// <summary>Forgets the cached images of a species (after a sprite import).</summary>
    public void Invalidate(int species)
    {
        foreach (var key in _cache.Keys.Where(k => k.Item1 == species).ToList())
            _cache.Remove(key);
    }

    private RgbaImage? Get(int species, bool shiny, bool back)
    {
        if (!IsSupported)
            return null;
        if (_cache.TryGetValue((species, shiny, back), out var cached))
            return cached;

        RgbaImage? image = null;
        try
        {
            var narc = _project.GetNarc(GameFile.PokemonSprites);
            image = _project.Game.Generation == 4
                ? LoadGen4(narc, species, shiny, back)
                : LoadGen5(narc, species, shiny, back);
        }
        catch (Exception)
        {
            // Unexpected data: no image rather than a UI crash.
        }
        _cache[(species, shiny, back)] = image;
        return image;
    }

    private RgbaImage? LoadGen4(Narc narc, int species, bool shiny, bool back)
    {
        int baseIndex = species * 6;
        if (baseIndex + 5 >= narc.Count)
            return null;

        int male = baseIndex + (back ? 1 : 3), female = baseIndex + (back ? 0 : 2);
        var gfxData = narc[male].Length > 0 ? narc[male] : narc[female];
        var palData = narc[baseIndex + (shiny ? 5 : 4)];
        if (gfxData.Length == 0 || palData.Length == 0)
            return null;

        gfxData = Unpack(gfxData);
        palData = Unpack(palData);

        var ncgr = Ncgr.Parse(gfxData);
        var decrypted = (byte[])ncgr.Data.Clone();
        if (_project.Game.Family == GameFamily.DiamondPearl)
            DecryptBackToFront(decrypted);
        else
            DecryptFrontToBack(decrypted);

        var palette = Nclr.Parse(palData).Palettes[0];
        var full = new Ncgr
        {
            TilesWide = ncgr.TilesWide,
            TilesTall = ncgr.TilesTall,
            BitDepth = ncgr.BitDepth,
            Scanned = true,
            Data = decrypted,
        }.Render(palette);

        // First frame of the animation (left half); cropped if the image really is 160x80.
        return full.Width >= 160 && full.Height >= 80 ? full.Crop(0, 0, 80, 80) : full;
    }

    private static RgbaImage? LoadGen5(Narc narc, int species, bool shiny, bool back)
    {
        int baseIndex = species * 20;
        if (baseIndex + 19 >= narc.Count)
            return null;

        var gfxData = narc[baseIndex + (back ? 9 : 0)];
        if (gfxData.Length == 0)
            gfxData = narc[baseIndex + (back ? 10 : 1)];
        var palData = narc[baseIndex + (shiny ? 19 : 18)];
        if (gfxData.Length == 0 || palData.Length == 0)
            return null;

        var ncgr = Ncgr.Parse(Unpack(gfxData));
        if (ncgr.TilesWide == 12 && ncgr.TilesTall == 12)
            ncgr = new Ncgr
            {
                TilesWide = 12, TilesTall = 12, BitDepth = ncgr.BitDepth, Data = ncgr.Data,
                Blocks = Gen5SpriteBlocks,
            };
        return ncgr.Render(Nclr.Parse(Unpack(palData)).Palettes[0]);
    }

    /// <summary>96x96 image = OAM blocks 64x64, 32x64, 64x32 and 32x32 (in 8-pixel tiles).</summary>
    private static readonly (int, int, int, int)[] Gen5SpriteBlocks = [(0, 0, 8, 8), (8, 0, 4, 8), (0, 8, 8, 4), (8, 8, 4, 4)];

    private static byte[] Unpack(byte[] data) => GraphicsFile.Unpack(data);

    // LCRNG encryption (x * 1103515245 + 24691) on 16-bit words: Platinum/HGSS from front to back…
    internal static void DecryptFrontToBack(byte[] data)
    {
        if (data.Length < 2)
            return;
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
            return;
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
