using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Graphics;

/// <summary>
/// Pokémon icons (32x32, the ones in the party menu), read from the ROM.
/// <para>Gen 4 (poke_icon.narc / a/0/2/0): [0] palettes (NCLR), [1-6] cells and animations, then a
/// 32x64 image (2 images of 32x32, 8x8 tiles) per species starting at entry 7.</para>
/// <para>Gen 5 (a/0/0/7): same principle, two entries per species (normal, female) starting at 7
/// (BW) or 8 (B2W2, which adds a 2nd palette at 1).</para>
/// The palette (0 to 2) of each species comes from a one-byte-per-species table in the ARM9, located by
/// its beginning (Bulbasaur, Ivysaur, Venusaur = 1; Charmander… = 0; Wartortle = 2…). In Gen 5, each
/// byte holds two palettes: bits 0-3 = normal icon, bits 4-7 = female icon.
/// Alternate forms are not handled yet: the icon of the base form is returned.
/// </summary>
public sealed class PokemonIcons
{
    // Start of the palette table (species 0 to 15) in the original games.
    private static readonly byte[] s_gen4Signature = [0, 1, 1, 1, 0, 0, 0, 0, 2, 2, 1, 1, 0, 1, 2, 2];
    private static readonly byte[] s_gen5Signature = [0, 0x11, 0x11, 0x11, 0, 0, 0, 0, 0x22, 0x22, 0x11, 0x11, 0, 0x11, 0x22, 0x22];

    private readonly RomProject _project;
    private readonly Dictionary<(int, bool), RgbaImage?> _cache = [];
    private byte[]? _paletteTable;
    private List<uint[]>? _palettes;
    private bool _isInitialized;

    /// <summary>Creates a reader of the party menu icons of the given ROM project.</summary>
    public PokemonIcons(RomProject project)
    {
        _project = project;
    }

    /// <summary>True if the ROM has the Pokémon icon file.</summary>
    public bool IsSupported
    {
        get
        {
            return _project.Has(GameFile.PokemonIcons);
        }
    }

    /// <summary>Position of the palette table in the decompressed ARM9 (-1 if not found: palette 0
    /// everywhere).</summary>
    public int PaletteTableOffset { get; private set; } = -1;

    /// <summary>Index of the first species icon in the NARC.</summary>
    public int FirstIconIndex { get; private set; } = 7;

    /// <summary>32x32 icon (first frame of the animation), or null if unavailable.</summary>
    public RgbaImage? GetIcon(int species, int form = 0, bool isFemale = false)
    {
        _ = form; // alternate forms: base form icon for now
        if (!IsSupported || species < 0)
        {
            return null;
        }

        lock (_cache)
        {
            if (_cache.TryGetValue((species, isFemale), out RgbaImage? cached))
            {
                return cached;
            }

            RgbaImage? image = null;
            try
            {
                image = Load(species, isFemale);
            }
            catch (Exception)
            {
                // Unexpected data: no icon rather than a crash.
            }

            _cache[(species, isFemale)] = image;
            return image;
        }
    }

    /// <summary>Palette number (0 to 2) used by a species' icon.</summary>
    public int PaletteOf(int species, bool isFemale = false)
    {
        Initialize();
        if (_paletteTable is null || species < 0 || PaletteTableOffset + species >= _paletteTable.Length)
        {
            return 0;
        }

        byte v = _paletteTable[PaletteTableOffset + species];
        return _project.Game.Generation == 4 ? v : isFemale ? v >> 4 : v & 0xF;
    }

    private void Initialize()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        Narc narc = _project.GetNarc(GameFile.PokemonIcons);
        _palettes = Nclr.Parse(Unpack(narc[0])).Palettes;
        // B2W2: a second NCLR palette at entry 1 shifts the icons by one.
        FirstIconIndex = _project.Game.Generation == 5 && narc.Count > 1 && Nclr.IsNclr(Unpack(narc[1])) ? 8 : 7;

        byte[] arm9 = _project.GetArm9View();
        byte[] signature = _project.Game.Generation == 4 ? s_gen4Signature : s_gen5Signature;
        int found = arm9.AsSpan().IndexOf(signature);
        if (found >= 0)
        {
            _paletteTable = arm9;
            PaletteTableOffset = found;
        }
    }

    private RgbaImage? Load(int species, bool isFemale)
    {
        Initialize();
        Narc narc = _project.GetNarc(GameFile.PokemonIcons);
        int index = _project.Game.Generation == 4
            ? FirstIconIndex + species
            : FirstIconIndex + species * 2 + (isFemale ? 1 : 0);
        if (index >= narc.Count)
        {
            return null;
        }

        byte[] raw = narc[index];
        if (raw.Length == 0 && isFemale)
        {
            return Load(species, isFemale: false);
        }

        if (raw.Length == 0)
        {
            return null;
        }

        raw = Unpack(raw);
        if (!Ncgr.IsNcgr(raw))
        {
            return null;
        }

        // The header gives bogus dimensions: the image is 4x8 tiles (32x64), two stacked images.
        var parsed = Ncgr.Parse(raw);
        var ncgr = new Ncgr { TilesWide = 4, TilesTall = parsed.Data.Length / (4 * 32), BitDepth = 4, Data = parsed.Data };
        List<uint[]> palettes = _palettes!;
        int pal = Math.Min(PaletteOf(species, isFemale), palettes.Count - 1);
        RgbaImage full = ncgr.Render(palettes[pal]);
        return full.Height >= 32 ? full.Crop(0, 0, 32, 32) : full;
    }

    private static byte[] Unpack(byte[] data)
    {
        return GraphicsFile.Unpack(data);
    }
}
