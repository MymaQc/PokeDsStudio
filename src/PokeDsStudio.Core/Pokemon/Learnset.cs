using System.Buffers.Binary;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>A move learned at a given level.</summary>
public readonly record struct LearnsetEntry(int Level, int Move);

/// <summary>
/// Moves learned by leveling up for a species (or form).
/// Gen 4 ("wotbl"): u16 = move (bits 0-8) | level &lt;&lt; 9, terminated by 0xFFFF then padding to 4 bytes.
/// Gen 5: pairs (u16 move, u16 level) terminated by 0xFFFF 0xFFFF.
/// </summary>
public sealed class Learnset
{
    /// <summary>Largest move number that fits in a Gen 4 entry.</summary>
    public const int MaxMoveGen4 = 0x1FF;

    /// <summary>Largest level that fits in a Gen 4 entry.</summary>
    public const int MaxLevelGen4 = 0x7F;

    /// <summary>Species or form index this learnset belongs to.</summary>
    public int Index { get; }

    /// <summary>Game generation, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Level and move pairs learned by leveling up.</summary>
    public List<LearnsetEntry> Entries { get; }

    /// <summary>Creates a learnset from its entries.</summary>
    public Learnset(int generation, int index, List<LearnsetEntry> entries)
    {
        Generation = generation;
        Index = index;
        Entries = entries;
    }

    /// <summary>Reads a learnset from raw data in the Gen 4 or Gen 5 format.</summary>
    public static Learnset Read(int generation, int index, ReadOnlySpan<byte> data)
    {
        var entries = new List<LearnsetEntry>();
        if (generation == 4)
        {
            for (int i = 0; i + 2 <= data.Length; i += 2)
            {
                ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
                if (v == 0xFFFF)
                {
                    break;
                }

                entries.Add(new LearnsetEntry(v >> 9, v & MaxMoveGen4));
            }
        }
        else
        {
            for (int i = 0; i + 4 <= data.Length; i += 4)
            {
                ushort move = BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
                ushort level = BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 2)..]);
                if (move == 0xFFFF && level == 0xFFFF)
                {
                    break;
                }

                entries.Add(new LearnsetEntry(level, move));
            }
        }

        return new Learnset(generation, index, entries);
    }

    /// <summary>Serializes the learnset to bytes in the format of its generation.</summary>
    public byte[] Write()
    {
        if (Generation == 4)
        {
            int len = (Entries.Count + 1) * 2;
            byte[] data = new byte[(len + 3) & ~3];
            for (int i = 0; i < Entries.Count; i++)
            {
                (int level, int move) = Entries[i];
                if (move is < 0 or > MaxMoveGen4 || level is < 0 or > MaxLevelGen4)
                {
                    throw new InvalidOperationException($"Entrée invalide (niveau {level}, capacité {move}) pour l'espèce {Index}.");
                }

                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 2), (ushort)(move | level << 9));
            }

            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(Entries.Count * 2), 0xFFFF);
            return data;
        }

        byte[] result = new byte[(Entries.Count + 1) * 4];
        for (int i = 0; i < Entries.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(i * 4), (ushort)Entries[i].Move);
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(i * 4 + 2), (ushort)Entries[i].Level);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(Entries.Count * 4), 0xFFFFFFFF);
        return result;
    }

    /// <summary>Sorts by level (stable order: moves of the same level keep their order).</summary>
    public void SortByLevel()
    {
        var sorted = Entries.OrderBy(e => e.Level).ToList();
        Entries.Clear();
        Entries.AddRange(sorted);
    }

    /// <summary>Moves known at the given level (the last 4 learned), as the game does for a wild Pokémon.</summary>
    public IReadOnlyList<int> MovesAtLevel(int level)
    {
        return Entries.Where(e => e.Level <= level).Select(e => e.Move).Distinct().TakeLast(4).ToList();
    }
}
