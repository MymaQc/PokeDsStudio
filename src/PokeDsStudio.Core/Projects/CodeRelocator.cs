namespace PokeDsStudio.Core.Projects;

/// <summary>
/// Finds in one build of a program (or of a script) the place that corresponds to a place of another build: another
/// language or the twin version, where the same code sits a few bytes further. The bytes around the place are searched
/// in the other build; a place is only returned when it is unambiguous.
/// </summary>
internal sealed class CodeRelocator(byte[] from, byte[] to)
{
    private const int MinPattern = 12;
    private const int AnchorLength = 24;
    private const int AnchorReach = 4096;

    private static readonly (int Before, int After)[] s_contexts =
        [(64, 64), (32, 32), (48, 0), (0, 48), (16, 16), (24, 0), (0, 24), (8, 8), (4, 4), (0, 0)];

    private readonly bool _isIdentical = from.AsSpan().SequenceEqual(to);

    /// <summary>True if both builds are the same bytes: every place corresponds to itself.</summary>
    public bool IsIdentical
    {
        get
        {
            return _isIdentical;
        }
    }

    /// <summary>
    /// Position in the target of the range [<paramref name="start"/>, +<paramref name="length"/>) of the source, or -1
    /// if it is absent, ambiguous, or if the target holds other values there.
    /// </summary>
    public int Find(int start, int length)
    {
        if (_isIdentical)
        {
            return start;
        }

        foreach ((int before, int after) in s_contexts)
        {
            int a = Math.Max(0, start - before);
            int b = Math.Min(from.Length, start + length + after);
            if (b - a < MinPattern)
            {
                continue;
            }

            (int position, int count) = Search(from.AsSpan(a, b - a));
            if (count == 1)
            {
                return position + (start - a);
            }

            if (count > 1)
            {
                break; // less context can only be more ambiguous
            }
        }

        // The surroundings differ (addresses, calls): unchanged blocks on both sides that moved by the same distance.
        if (Shift(start, -1) is { } shift && Shift(start + length, 1) == shift
            && start + shift >= 0 && start + shift + length <= to.Length
            && from.AsSpan(start, length).SequenceEqual(to.AsSpan(start + shift, length)))
        {
            return start + shift;
        }

        return -1;
    }

    /// <summary>Distance between both builds around a place, read on the closest block found only once.</summary>
    private int? Shift(int at, int direction)
    {
        for (int d = 0; d <= AnchorReach; d += 8)
        {
            int a = direction < 0 ? at - AnchorLength - d : at + d;
            if (a < 0 || a + AnchorLength > from.Length)
            {
                return null;
            }

            (int position, int count) = Search(from.AsSpan(a, AnchorLength));
            if (count == 1)
            {
                return position - a;
            }
        }

        return null;
    }

    /// <summary>First position of the pattern in the target, and number of matches (2 = several).</summary>
    private (int Position, int Count) Search(ReadOnlySpan<byte> pattern)
    {
        int first = to.AsSpan().IndexOf(pattern);
        if (first < 0)
        {
            return (-1, 0);
        }

        return (first, to.AsSpan(first + 1).IndexOf(pattern) < 0 ? 1 : 2);
    }

    /// <summary>Ranges that differ between two contents of the same length, aligned on 2 bytes.</summary>
    public static List<(int Start, int Length)> Changes(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        const int MaxGap = 4;
        var ranges = new List<(int Start, int Length)>();
        int length = Math.Min(before.Length, after.Length);
        int i = 0;
        while (i < length)
        {
            int same = before[i..length].CommonPrefixLength(after[i..length]);
            i += same;
            if (i >= length)
            {
                break;
            }

            int start = i & ~1;
            int end = Math.Min(length, start + 2);
            for (int j = end; j < length && j < end + MaxGap; j++)
            {
                if (before[j] != after[j])
                {
                    end = Math.Min(length, (j & ~1) + 2);
                }
            }

            ranges.Add((start, end - start));
            i = end;
        }

        return ranges;
    }

    /// <summary>
    /// True if the changed bytes contain a new address or a new call of the program: such a value only makes sense in the
    /// build it was made for.
    /// </summary>
    public static bool HasNewAddress(ReadOnlySpan<byte> before, ReadOnlySpan<byte> data, int start, int length)
    {
        int from = start & ~3;
        int end = Math.Min(data.Length, start + length);
        for (int i = from; i + 4 <= data.Length && i < end; i += 4)
        {
            uint value = BitConverter.ToUInt32(data[i..]);
            if (!data.Slice(i, 4).SequenceEqual(before.Slice(i, 4)) && value is >= 0x02000800 and < 0x02400000 && (value & 0xFFFF) >= 0x800)
            {
                return true;
            }
        }

        for (int i = Math.Max(0, (start & ~1) - 2); i + 4 <= data.Length && i < end; i += 2)
        {
            if (!data.Slice(i, 4).SequenceEqual(before.Slice(i, 4)) && (data[i + 1] & 0xF8) == 0xF0 && (data[i + 3] & 0xF8) is 0xF8 or 0xE8)
            {
                return true;
            }
        }

        return false;
    }
}
