using System.Buffers.Binary;

namespace PokeDsStudio.Core.Maps;

/// <summary>Category of a tile for display (derived from the movement permissions).</summary>
public enum TileKind : byte
{
    /// <summary>No data (empty block).</summary>
    None,
    /// <summary>Walkable ground.</summary>
    Floor,
    /// <summary>Tile that blocks movement.</summary>
    Obstacle,
    /// <summary>Tall grass (wild encounters).</summary>
    Grass,
    /// <summary>Water tile.</summary>
    Water,
    /// <summary>Ledge to jump down (one way).</summary>
    Ledge,
    /// <summary>Door, stairs, exit mat.</summary>
    Door,
    /// <summary>Other special ground: sand, snow, ice, cave, encounter ground…</summary>
    Special,
}

/// <summary>
/// Movement permissions of a terrain block (32×32 tiles), read from the terrain data:
/// <list type="bullet">
/// <item>Gen 4 (DP/Pt): header of 4 u32 (permissions size = 0x800, buildings, model, BDHC), then
/// 32×32 u16: low byte = tile behavior, bit 0x80 of the high byte = blocking tile.
/// HGSS: same, with, after the header, u16 0x1234 and u16 size of an extra section to skip.</item>
/// <item>Gen 5: container (u16 "WB"/"GC"/"RD"/"NG", u16 number of sections, u32 positions); the 2nd section
/// starts with u16 width, u16 height, then 8 bytes per tile: u16 @4 = tile type, u16 @6 = attributes
/// (bit 0x01 blocking, 0x20 grass, 0x10 water, 0x04 encounters). "NG" blocks have no permissions.</item>
/// </list>
/// Display categories: grass (0x02/0x03), water (0x10…0x15, 0x19), ledges (0x38…0x3F), doors and stairs
/// (0x5E…0x6F, and 0x3C…0x3F in HGSS where all these tiles carry a warp) according to community documentation, verified
/// on Diamond (Twinleaf Town, Route 201) and Black (Nuvema Town, Route 1). Only the tiles of the created passages are
/// modified. </summary>
public sealed class MapTerrain
{
    /// <summary>Width of the block in tiles, 32.</summary>
    public int Width { get; private init; }

    /// <summary>Height of the block in tiles, 32.</summary>
    public int Height { get; private init; }

    /// <summary>Category of each tile, row by row.</summary>
    public TileKind[] Kinds { get; private init; } = [];

    /// <summary>Raw value of each tile (Gen 4: u16; Gen 5: u16 type | u16 attributes &lt;&lt; 16).</summary>
    public uint[] Raw { get; private init; } = [];

    /// <summary>Returns the category of the tile at a position, or <c>TileKind.None</c> if out of range.</summary>
    public TileKind KindAt(int x, int y)
    {
        return x >= 0 && y >= 0 && x < Width && y < Height ? Kinds[y * Width + x] : TileKind.None;
    }

    /// <summary>Permissions of a terrain file, or null if the format is not recognized.</summary>
    public static MapTerrain? Parse(byte[] d, int generation)
    {
        try
        {
            return generation == 5 ? ParseGen5(d) : ParseGen4(d);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static MapTerrain? ParseGen4(byte[] d)
    {
        if (d.Length < 0x14 || U32(d, 0) != 0x800)
        {
            return null;
        }

        int o = Gen4Tiles(d);
        bool isHgss = U16(d, 0x10) == 0x1234;
        if (o + 0x800 > d.Length)
        {
            return null;
        }

        var kinds = new TileKind[1024];
        uint[] raw = new uint[1024];
        for (int i = 0; i < 1024; i++)
        {
            int v = U16(d, o + i * 2);
            raw[i] = (uint)v;
            kinds[i] = isHgss && (v & 0xFF) is >= 0x3C and <= 0x3F ? TileKind.Door : ClassifyGen4(v & 0xFF, (v & 0x8000) != 0);
        }

        return new MapTerrain { Width = 32, Height = 32, Kinds = kinds, Raw = raw };
    }

    /// <summary>Position of the 32×32 tiles in a Gen 4 terrain.</summary>
    private static int Gen4Tiles(byte[] d)
    {
        return U16(d, 0x10) == 0x1234 ? 0x14 + U16(d, 0x12) : 0x10;
    }

    /// <summary>Gen 4: changes the behavior of a tile and makes it walkable (the other bits are kept).</summary>
    internal static void SetBehavior(byte[] d, int x, int y, int behavior)
    {
        int o = Gen4Tiles(d) + (y * 32 + x) * 2;
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o), (ushort)(U16(d, o) & 0x7F00 | behavior));
    }

    internal static TileKind ClassifyGen4(int behavior, bool isBlocked)
    {
        return behavior switch
        {
            0x02 or 0x03 => TileKind.Grass,
            >= 0x10 and <= 0x15 or 0x19 => TileKind.Water,
            >= 0x38 and <= 0x3F => TileKind.Ledge,
            >= 0x5E and <= 0x6F => TileKind.Door,
            _ when isBlocked => TileKind.Obstacle,
            0 => TileKind.Floor,
            _ => TileKind.Special,
        };
    }

    private static MapTerrain? ParseGen5(byte[] d)
    {
        if (d.Length < 12)
        {
            return null;
        }

        int sections = U16(d, 2);
        if (sections < 2 || 4 + (sections + 1) * 4 > d.Length || d[0] == (byte)'N' && d[1] == (byte)'G')
        {
            return null;
        }

        int p = (int)U32(d, 8);
        if (p + 4 > d.Length)
        {
            return null;
        }

        int w = U16(d, p);
        int h = U16(d, p + 2);
        if (w == 0 || h == 0 || w > 256 || h > 256 || p + 4 + w * h * 8 > d.Length)
        {
            return null;
        }

        var kinds = new TileKind[w * h];
        uint[] raw = new uint[w * h];
        for (int i = 0; i < w * h; i++)
        {
            int type = U16(d, p + 4 + i * 8 + 4);
            int flags = U16(d, p + 4 + i * 8 + 6);
            raw[i] = (uint)(type | flags << 16);
            kinds[i] = ClassifyGen5(flags);
        }

        return new MapTerrain { Width = w, Height = h, Kinds = kinds, Raw = raw };
    }

    internal static TileKind ClassifyGen5(int flags)
    {
        return (flags & 0x20) != 0 ? TileKind.Grass
            : (flags & 0x10) != 0 ? TileKind.Water
            : (flags & 0x01) != 0 ? TileKind.Obstacle
            : (flags & 0x04) != 0 ? TileKind.Special
            : TileKind.Floor;
    }

    private static int U16(byte[] d, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
    }

    private static uint U32(byte[] d, int o)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
    }
}
