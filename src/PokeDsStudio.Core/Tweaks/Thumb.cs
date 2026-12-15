using System.Buffers.Binary;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>Small helpers to read / write Thumb code (ARM9 or decompressed overlays).</summary>
internal static class Thumb
{
    public static int U16(byte[] a, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(o));
    }

    public static void W16(byte[] a, int o, int v)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(o), (ushort)v);
    }

    /// <summary>Target (offset in the same binary) of a <c>bl</c> at <paramref name="o"/>, or null if it is not
    /// one.</summary>
    public static int? BlTarget(byte[] a, int o)
    {
        if (o < 0 || o + 4 > a.Length)
        {
            return null;
        }

        int h1 = U16(a, o);
        int h2 = U16(a, o + 2);
        if ((h1 & 0xF800) != 0xF000 || (h2 & 0xF800) != 0xF800)
        {
            return null;
        }

        int off = (h1 & 0x7FF) << 12 | (h2 & 0x7FF) << 1;
        if ((off & 0x400000) != 0)
        {
            off -= 0x800000;
        }

        return o + 4 + off;
    }

    /// <summary>Encodes <c>bl target</c> placed at <paramref name="o"/> (range ±4 MB).</summary>
    public static void WriteBl(byte[] a, int o, int target)
    {
        (int h1, int h2) = EncodeBl(o, target);
        W16(a, o, h1);
        W16(a, o + 2, h2);
    }

    /// <summary>The two halfwords of a <c>bl</c> placed at <paramref name="from"/> to
    /// <paramref name="target"/>.</summary>
    public static (int H1, int H2) EncodeBl(int from, int target)
    {
        int off = target - (from + 4);
        if (off is < -0x400000 or >= 0x400000 || (off & 1) != 0)
        {
            throw new InvalidOperationException("Appel hors de portée.");
        }

        return (0xF000 | (off >> 12) & 0x7FF, 0xF800 | (off >> 1) & 0x7FF);
    }

    /// <summary>
    /// Compares <paramref name="data"/> to a hexadecimal pattern ("10 B5 ?? 48 …", "??" = any byte) at the given
    /// offset. </summary>
    public static bool Matches(byte[] data, int o, string pattern)
    {
        int[] p = Parse(pattern);
        if (o < 0 || o + p.Length > data.Length)
        {
            return false;
        }

        for (int i = 0; i < p.Length; i++)
        {
            if (p[i] >= 0 && data[o + i] != p[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>All positions (aligned to <paramref name="align"/>) where the pattern appears.</summary>
    public static List<int> FindAll(byte[] data, string pattern, int align = 2)
    {
        int[] p = Parse(pattern);
        var result = new List<int>();
        int first = Array.FindIndex(p, b => b >= 0);
        for (int o = 0; o + p.Length <= data.Length; o += align)
        {
            if (first >= 0 && data[o + first] != p[first])
            {
                continue;
            }

            bool isValid = true;
            for (int i = 0; i < p.Length && isValid; i++)
            {
                isValid = p[i] < 0 || data[o + i] == p[i];
            }

            if (isValid)
            {
                result.Add(o);
            }
        }

        return result;
    }

    private static readonly Dictionary<string, int[]> s_patterns = [];

    private static int[] Parse(string pattern)
    {
        lock (s_patterns)
        {
            if (!s_patterns.TryGetValue(pattern, out int[]? p))
            {
                p = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t == "??" ? -1 : Convert.ToInt32(t, 16)).ToArray();
                s_patterns[pattern] = p;
            }

            return p;
        }
    }
}
