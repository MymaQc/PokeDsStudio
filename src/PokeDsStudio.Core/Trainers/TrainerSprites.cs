using System.Buffers.Binary;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Graphics;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Trainers;

/// <summary>
/// Front sprites of the trainer classes, read from the user's ROM.
/// <list type="bullet">
/// <item>DP: poketool/trgra/trfgra.narc — 2 files per sprite ([0] encrypted "scanned" 160x80 image, [1]
/// palette).</item>
/// <item>Pt (same archive) and HGSS (a/0/5/8): 5 files per sprite ([0] 80x80 image in 100 tiles, [1] palette).</item>
/// <item>BW: a/0/7/2, B2W2: a/0/7/1 — 8 files per sprite ([0] 80x80 image in 100 LZ11 tiles, [7] palette).</item>
/// </list>
/// In Gen 4, the sprite no. is the class no. In Gen 5, several classes share a sprite:
/// the class → sprite table is read from the ARM9 (located by its signature, independent of the version).
/// </summary>
public sealed class TrainerSprites
{
    private readonly RomProject _project;
    private readonly Dictionary<int, RgbaImage?> _cache = [];
    private Narc? _narc;
    private int[]? _classToSprite;
    private bool _isTableLoaded;

    /// <summary>Creates a trainer sprite reader for a project.</summary>
    public TrainerSprites(RomProject project)
    {
        _project = project;
    }

    private string Path
    {
        get
        {
            return TrainerSpriteEditor.PathsOf(_project, isBack: false)[0];
        }
    }

    /// <summary>Files per sprite, based on the archive contents.</summary>
    private int PerSprite
    {
        get
        {
            if (_perSprite < 0)
            {
                _perSprite = Archive is { } a ? TrainerSpriteEditor.PerSprite(_project, a) : 0;
            }

            return _perSprite;
        }
    }

    private int _perSprite = -1;

    /// <summary>True if the sprite archive exists in this ROM.</summary>
    public bool IsSupported
    {
        get
        {
            return _project.Rom.FileExists(Path);
        }
    }

    /// <summary>To call when a sprite has been replaced in the ROM.</summary>
    public void Invalidate()
    {
        _cache.Clear();
        _narc = null;
    }

    private Narc? Archive
    {
        get
        {
            if (_narc is null && IsSupported)
            {
                _narc = Narc.Parse(_project.Rom.GetFile(Path));
            }

            return _narc;
        }
    }

    /// <summary>Number of sprites in the archive (some may be empty).</summary>
    public int Count
    {
        get
        {
            return Archive is { } a && PerSprite > 0 ? a.Count / PerSprite : 0;
        }
    }

    /// <summary>Sprite no. used by a trainer class (or -1 if unknown).</summary>
    public int SpriteIndexOf(int classId)
    {
        if (classId < 0)
        {
            return -1;
        }

        if (_project.Game.Generation == 4)
        {
            return classId;
        }

        if (!_isTableLoaded)
        {
            _isTableLoaded = true;
            try
            {
                _classToSprite = FindGen5ClassTable();
            }
            catch (Exception)
            {
                _classToSprite = null;
            }
        }

        if (_classToSprite is null)
        {
            return classId;
        }

        return classId < _classToSprite.Length ? _classToSprite[classId] : -1;
    }

    /// <summary>Front sprite (80x80) of the class, or null if absent/unreadable.</summary>
    public RgbaImage? GetFront(int classId)
    {
        if (_cache.TryGetValue(classId, out RgbaImage? cached))
        {
            return cached;
        }

        RgbaImage? image = null;
        try
        {
            int sprite = SpriteIndexOf(classId);
            int per = PerSprite;
            if (Archive is { } narc && per > 0 && sprite >= 0 && (sprite + 1) * per <= narc.Count)
            {
                int first = sprite * per;
                image = per switch
                {
                    2 => LoadScanned(narc, first, first + 1),
                    5 => LoadBlocks(narc, first, first + 1),
                    _ => LoadBlocks(narc, first, first + 7),
                };
            }
        }
        catch (Exception)
        {
            // Unexpected data: no image.
        }

        _cache[classId] = image;
        return image;
    }

    /// <summary>DP: encrypted linear 160x80 image (two images side by side); the first one is kept.</summary>
    private static RgbaImage? LoadScanned(Narc narc, int gfxIndex, int palIndex)
    {
        byte[] gfx = Unpack(narc[gfxIndex]);
        byte[] pal = Unpack(narc[palIndex]);
        if (!Ncgr.IsNcgr(gfx) || !Nclr.IsNclr(pal))
        {
            return null;
        }

        var ncgr = Ncgr.Parse(gfx);
        byte[] data = TrainerSpriteEditor.Decrypt(ncgr.Data).Plain;
        RgbaImage image = new Ncgr
        {
            TilesWide = ncgr.TilesWide,
            TilesTall = ncgr.TilesTall,
            BitDepth = ncgr.BitDepth,
            IsScanned = true,
            Data = data,
        }.Render(Nclr.Parse(pal).Palettes[0]);
        return image.Width >= 160 && image.Height >= 80 ? image.Crop(0, 0, 80, 80) : image;
    }

    /// <summary>Unencrypted 80x80 image stored in 100 tiles (HGSS and Gen 5).</summary>
    private static RgbaImage? LoadBlocks(Narc narc, int gfxIndex, int palIndex)
    {
        byte[] gfx = Unpack(narc[gfxIndex]);
        byte[] pal = Unpack(narc[palIndex]);
        if (!Ncgr.IsNcgr(gfx) || !Nclr.IsNclr(pal))
        {
            return null;
        }

        var ncgr = Ncgr.Parse(gfx);
        int tileBytes = ncgr.BitDepth == 8 ? 64 : 32;
        if (ncgr.Data.Length < 100 * tileBytes)
        {
            return null; // empty entry (sprite removed from the game)
        }

        ncgr = new Ncgr { TilesWide = 10, TilesTall = 10, BitDepth = ncgr.BitDepth, Data = ncgr.Data, Blocks = TrainerSpriteEditor.s_poseBlocks };
        return ncgr.Render(Nclr.Parse(pal).Palettes[0]);
    }

    /// <summary>
    /// Searches the ARM9 (decompressed in memory, without modifying the ROM) for the class → sprite table.
    /// BW: one byte per class; B2W2: one byte at the start of each 4-byte entry.
    /// Signature: classes 0 to 46 → sprites 0 to 46, then class 47 → sprite 40 (common to BW and B2W2).
    /// </summary>
    private int[]? FindGen5ClassTable()
    {
        int classCount = _project.TrainerClassNames().Count;
        byte[] arm9 = DecompressedArm9();
        foreach (int stride in new[] { 1, 4 })
        {
            for (int off = 0; off + (classCount - 1) * stride < arm9.Length; off++)
            {
                bool isValid = true;
                for (int i = 0; i <= 46 && isValid; i++)
                {
                    isValid = arm9[off + i * stride] == i;
                }

                if (!isValid || arm9[off + 47 * stride] != 40)
                {
                    continue;
                }

                int[] table = new int[classCount];
                for (int i = 0; i < classCount; i++)
                {
                    table[i] = arm9[off + i * stride];
                }

                return table;
            }
        }

        return null;
    }

    private byte[] DecompressedArm9()
    {
        NdsRom rom = _project.Rom;
        byte[] arm9 = rom.Arm9;
        int mp = rom.FindModuleParamsOffset();
        if (mp < 0)
        {
            return arm9;
        }

        uint compEnd = BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(mp + 0x14));
        if (compEnd == 0)
        {
            return arm9;
        }

        int compLen = (int)(compEnd - rom.Header.Arm9RamAddress);
        if (compLen <= 0 || compLen > arm9.Length)
        {
            return arm9;
        }

        byte[] head = Blz.Decompress(arm9.AsSpan(0, compLen));
        return [.. head, .. arm9.AsSpan(compLen)];
    }

    private static byte[] Unpack(byte[] data)
    {
        return Lz.LooksCompressed(data) ? Lz.Decompress(data) : data;
    }
}
