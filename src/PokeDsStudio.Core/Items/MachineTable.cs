using System.Buffers.Binary;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// ARM9 TM/HM table: a sequence of u16 (move numbers), one per machine.
/// Gen 4: 100 entries, TM01-92 then HM01-08.
/// Gen 5: 101 entries, TM01-92, HM01-06 then TM93-95 (added after the HMs).
/// The table is found by pattern (its first four moves) in the decompressed ARM9,
/// never by a hard-coded offset: versions and languages shift it.
/// </summary>
public sealed class MachineTable
{
    /// <summary>Number of machines in Gen 4, 100.</summary>
    public const int CountGen4 = 100;

    /// <summary>Number of machines in Gen 5, 101.</summary>
    public const int CountGen5 = 101;

    // TM01-04: Focus Punch, Dragon Claw, Water Pulse, Calm Mind (Gen 4);
    // Hone Claws, Dragon Claw, Psyshock, Calm Mind (Gen 5).
    private static readonly ushort[] s_patternGen4 = [264, 337, 352, 347];
    private static readonly ushort[] s_patternGen5 = [468, 337, 473, 347];

    /// <summary>Game generation of the table, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Position of the table in the decompressed ARM9.</summary>
    public int Arm9Offset { get; }

    /// <summary>Move taught by each machine, in table order.</summary>
    public ushort[] Moves { get; }

    /// <summary>Number of machines in the table.</summary>
    public int Count
    {
        get
        {
            return Moves.Length;
        }
    }

    private MachineTable(int generation, int offset, ushort[] moves)
    {
        Generation = generation;
        Arm9Offset = offset;
        Moves = moves;
    }

    /// <summary>Returns the number of machines of a generation.</summary>
    public static int CountFor(int generation)
    {
        return generation == 4 ? CountGen4 : CountGen5;
    }

    /// <summary>True if entry <paramref name="index"/> is an HM.</summary>
    public bool IsHm(int index)
    {
        return IsHmIndex(Generation, index);
    }

    /// <summary>Returns true if the machine index is an HM in the given generation.</summary>
    public static bool IsHmIndex(int generation, int index)
    {
        return generation == 4 ? index >= 92 : index is >= 92 and < 98;
    }

    /// <summary>Displayed number of the machine ("CT01", "CS05"…).</summary>
    public string Label(int index)
    {
        return LabelFor(Generation, index);
    }

    /// <summary>Returns the French label of a machine, such as TM or HM with a two-digit number.</summary>
    public static string LabelFor(int generation, int index)
    {
        if (index < 92)
        {
            return $"CT{index + 1:00}";
        }

        if (generation == 4)
        {
            return $"CS{index - 91:00}";
        }

        return index < 98 ? $"CS{index - 91:00}" : $"CT{index - 5:00}";
    }

    // Gen 5: 32 bytes preceding the table (identical in BW and B2W2), used when
    // the TM01-04 pattern no longer matches because the user modified them.
    private static readonly byte[] s_gen5Prefix = Convert.FromHexString(
        "58035D0358035C0358035A0358035B03" + "5803590358035E038503860387038803");

    /// <summary>
    /// Looks for the table in a decompressed ARM9. Returns -1 if not found.
    /// 1) original TM01-04 pattern; 2) if they were modified: in Gen 4, the item table
    /// that immediately follows (<see cref="Gen4ItemMap"/>), in Gen 5, the 32 bytes that
    /// precede it. Each candidate is validated: all entries must be non-zero moves
    /// below <paramref name="moveCount"/>.
    /// </summary>
    public static int Find(ReadOnlySpan<byte> arm9, int generation, int moveCount = 0)
    {
        ushort[] pattern = generation == 4 ? s_patternGen4 : s_patternGen5;
        int count = CountFor(generation);
        if (moveCount <= 0)
        {
            moveCount = generation == 4 ? 468 : 560;
        }

        for (int off = 0; off + count * 2 <= arm9.Length; off += 2)
        {
            bool isMatch = true;
            for (int k = 0; k < pattern.Length && isMatch; k++)
            {
                isMatch = BinaryPrimitives.ReadUInt16LittleEndian(arm9[(off + k * 2)..]) == pattern[k];
            }

            if (isMatch && IsValidAt(arm9, off, count, moveCount))
            {
                return off;
            }
        }

        if (generation == 4)
        {
            int map = Gen4ItemMap.Find(arm9);
            int off = map - count * 2;
            return map >= 0 && IsValidAt(arm9, off, count, moveCount) ? off : -1;
        }

        for (int pos = arm9.IndexOf(s_gen5Prefix); pos >= 0;)
        {
            int off = pos + s_gen5Prefix.Length;
            if (IsValidAt(arm9, off, count, moveCount))
            {
                return off;
            }

            int next = arm9[(pos + 1)..].IndexOf(s_gen5Prefix);
            pos = next < 0 ? -1 : pos + 1 + next;
        }

        return -1;
    }

    private static bool IsValidAt(ReadOnlySpan<byte> arm9, int off, int count, int moveCount)
    {
        if (off < 0 || off + count * 2 > arm9.Length)
        {
            return false;
        }

        for (int k = 0; k < count; k++)
        {
            int m = BinaryPrimitives.ReadUInt16LittleEndian(arm9[(off + k * 2)..]);
            if (m == 0 || m >= moveCount)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Finds the TM/HM table in the decompressed ARM9 and reads it, or returns null if not found.</summary>
    public static MachineTable? Read(ReadOnlySpan<byte> arm9, int generation, int moveCount = 0)
    {
        int off = Find(arm9, generation, moveCount);
        if (off < 0)
        {
            return null;
        }

        ushort[] moves = new ushort[CountFor(generation)];
        for (int k = 0; k < moves.Length; k++)
        {
            moves[k] = BinaryPrimitives.ReadUInt16LittleEndian(arm9[(off + k * 2)..]);
        }

        return new MachineTable(generation, off, moves);
    }

    /// <summary>Writes the table at its position in a decompressed ARM9.</summary>
    public void WriteTo(Span<byte> arm9)
    {
        for (int k = 0; k < Moves.Length; k++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(arm9[(Arm9Offset + k * 2)..], Moves[k]);
        }
    }
}
