using PokeDsStudio.Nds.Compression;

namespace PokeDsStudio.Nds.Graphics;

/// <summary>Helpers for Nitro graphics files (NCGR, NCLR, NCER…), possibly LZ-compressed.</summary>
public static class GraphicsFile
{
    /// <summary>
    /// Decompresses a graphics file if it is compressed. Nitro files always start with
    /// a letter ("RGCN", "RLCN"…): a first byte of 0x10 or 0x11 therefore necessarily means LZ10/LZ11,
    /// even when the compression ratio exceeds what the general heuristic accepts
    /// (nearly empty sprites compressed by more than 16 times).
    /// </summary>
    public static byte[] Unpack(byte[] data)
    {
        if (data.Length < 8 || data[0] is not (Lz.TypeLz10 or Lz.TypeLz11))
        {
            return data;
        }

        try
        {
            byte[] result = Lz.Decompress(data);
            return result.Length >= 4 && result[0] == (byte)'R' ? result : data;
        }
        catch (Exception)
        {
            return data;
        }
    }

    /// <summary>Recompresses in the original's format (LZ10 or LZ11), or returns the data as is if it was not
    /// compressed.</summary>
    public static byte[] Repack(byte[] original, byte[] data)
    {
        return ReferenceEquals(Unpack(original), original) ? data : original[0] == Lz.TypeLz11 ? Lz.CompressLz11(data) : Lz.CompressLz10(data);
    }
}
