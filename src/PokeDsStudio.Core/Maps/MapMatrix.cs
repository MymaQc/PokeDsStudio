using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Core.Maps;

/// <summary>
/// Map matrix: grid of blocks of 32×32 tiles. Each cell of the grid designates a terrain block
/// (-1 = empty) and, for large matrices (outdoor world), the map header that applies to it.
/// <list type="bullet">
/// <item>Gen 4: u8 width, u8 height, u8 "has headers", u8 "has heights", u8 name length,
/// ASCII name, then w×h u16 headers (if present), w×h u8 heights (if present), w×h u16 blocks (0xFFFF = empty).</item>
/// <item>Gen 5: u32 "has headers", u16 width, u16 height, w×h u32 blocks (0xFFFFFFFF = empty),
/// then w×h u32 headers (if present).</item>
/// </list>
/// </summary>
public sealed class MapMatrix
{
    /// <summary>Width of the matrix in blocks.</summary>
    public int Width { get; private init; }

    /// <summary>Height of the matrix in blocks.</summary>
    public int Height { get; private init; }

    /// <summary>Internal name of the matrix.</summary>
    public string Name { get; private init; } = "";

    /// <summary>Terrain block of each cell (row by row), -1 if empty.</summary>
    public int[] Maps { get; private init; } = [];

    /// <summary>Map header of each cell, or null if the matrix has none.</summary>
    public int[]? Headers { get; private init; }

    /// <summary>True if the matrix has a header number for each block.</summary>
    public bool HasHeaders
    {
        get
        {
            return Headers is not null;
        }
    }

    /// <summary>Returns the terrain block number at a grid position, or -1 if empty or out of range.</summary>
    public int MapAt(int x, int y)
    {
        return x >= 0 && y >= 0 && x < Width && y < Height ? Maps[y * Width + x] : -1;
    }

    /// <summary>Returns the map header number at a grid position, or -1 if there is none or out of range.</summary>
    public int HeaderAt(int x, int y)
    {
        return Headers is not null && x >= 0 && y >= 0 && x < Width && y < Height ? Headers[y * Width + x] : -1;
    }

    /// <summary>Parses a map matrix file of the given generation.</summary>
    public static MapMatrix Parse(byte[] d, int generation)
    {
        return generation == 5 ? ParseGen5(d) : ParseGen4(d);
    }

    private static MapMatrix ParseGen4(byte[] d)
    {
        if (d.Length < 5)
        {
            throw new InvalidDataException("Matrice trop courte.");
        }

        int w = d[0];
        int h = d[1];
        bool hasHeaders = d[2] != 0;
        bool hasHeights = d[3] != 0;
        int o = 5 + d[4];
        string name = Encoding.ASCII.GetString(d, 5, Math.Min(d[4], d.Length - 5)).TrimEnd('\0');
        int n = w * h;
        int[]? headers = null;
        if (hasHeaders)
        {
            headers = new int[n];
            for (int i = 0; i < n; i++)
            {
                headers[i] = U16(d, o + i * 2);
            }

            o += n * 2;
        }

        if (hasHeights)
        {
            o += n;
        }

        if (o + n * 2 > d.Length)
        {
            throw new InvalidDataException("Matrice incomplète.");
        }

        int[] maps = new int[n];
        for (int i = 0; i < n; i++)
        {
            int m = U16(d, o + i * 2);
            maps[i] = m == 0xFFFF ? -1 : m;
        }

        return new MapMatrix { Width = w, Height = h, Name = name, Maps = maps, Headers = headers };
    }

    private static MapMatrix ParseGen5(byte[] d)
    {
        if (d.Length < 8)
        {
            throw new InvalidDataException("Matrice trop courte.");
        }

        bool hasHeaders = BinaryPrimitives.ReadUInt32LittleEndian(d) != 0;
        int w = U16(d, 4);
        int h = U16(d, 6);
        int n = w * h;
        if (8 + n * 4 * (hasHeaders ? 2 : 1) > d.Length)
        {
            throw new InvalidDataException("Matrice incomplète.");
        }

        int[] maps = new int[n];
        for (int i = 0; i < n; i++)
        {
            uint m = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(8 + i * 4));
            maps[i] = m == 0xFFFFFFFF ? -1 : (int)m;
        }

        int[]? headers = null;
        if (hasHeaders)
        {
            headers = new int[n];
            for (int i = 0; i < n; i++)
            {
                uint hd = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(8 + n * 4 + i * 4));
                headers[i] = hd == 0xFFFFFFFF ? -1 : (int)hd;
            }
        }

        return new MapMatrix { Width = w, Height = h, Maps = maps, Headers = headers };
    }

    private static int U16(byte[] d, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
    }
}
