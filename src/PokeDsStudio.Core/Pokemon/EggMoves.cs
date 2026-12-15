using System.Buffers.Binary;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>
/// Egg moves of all species.
/// <list type="bullet">
/// <item>Gen 4: a single table — for each species, the marker 20000 + species no. then its moves;
/// end of table = 0xFFFF. DP/Pt: in overlay 5 (fixed size); HGSS: file a/2/2/9 (resizable).</item>
/// <item>Gen 5: one NARC entry per species: u16 count then the moves (BW: a/1/2/3, B2W2: a/1/2/4).</item>
/// </list>
/// </summary>
public sealed class EggMoveTable
{
    /// <summary>Value that precedes each species number in the Gen 4 egg move table.</summary>
    public const int Gen4SpeciesMarker = 20000;

    private readonly Dictionary<int, List<int>> _moves;

    /// <summary>Original order of the species (Gen 4), for an identical rewrite.</summary>
    private readonly List<int> _order;

    /// <summary>Gen 5: species whose entry was empty (0 bytes) in the original game.</summary>
    private readonly HashSet<int> _emptyEntries;

    /// <summary>Game generation, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Gen 4: maximum number of bytes available (table in an overlay), otherwise null.</summary>
    public int? MaxGen4Bytes { get; set; }

    private EggMoveTable(int generation, Dictionary<int, List<int>> moves, List<int> order, HashSet<int> empty)
    {
        Generation = generation;
        _moves = moves;
        _order = order;
        _emptyEntries = empty;
    }

    /// <summary>Species that have at least one entry (even an empty one).</summary>
    public IEnumerable<int> Species
    {
        get
        {
            return _moves.Keys.OrderBy(s => s);
        }
    }

    /// <summary>Returns the egg moves of the species, or an empty list if it has none.</summary>
    public IReadOnlyList<int> Get(int species)
    {
        return _moves.TryGetValue(species, out List<int>? l) ? l : [];
    }

    /// <summary>Replaces the egg moves of the species.</summary>
    public void Set(int species, IEnumerable<int> moves)
    {
        var list = moves.ToList();
        if (!_moves.ContainsKey(species) && Generation == 4)
        {
            _order.Add(species);
        }

        _moves[species] = list;
    }

    // ------------------------------------------------------------------ Gen 4

    /// <summary>Reads a Gen 4 table starting at <paramref name="offset"/>; also returns its length (terminator
    /// included).</summary>
    public static EggMoveTable ReadGen4(ReadOnlySpan<byte> data, int offset, out int length)
    {
        var moves = new Dictionary<int, List<int>>();
        var order = new List<int>();
        List<int>? current = null;
        int i = offset;
        while (i + 2 <= data.Length)
        {
            int w = BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
            i += 2;
            if (w == 0xFFFF)
            {
                break;
            }

            if (w > Gen4SpeciesMarker)
            {
                int species = w - Gen4SpeciesMarker;
                current = [];
                moves[species] = current;
                order.Add(species);
            }
            else
            {
                current?.Add(w);
            }
        }

        length = i - offset;
        return new EggMoveTable(4, moves, order, []);
    }

    /// <summary>Serializes the table to the Gen 4 format and returns the bytes.</summary>
    public byte[] WriteGen4()
    {
        var words = new List<ushort>();
        foreach (int species in _order)
        {
            if (!_moves.TryGetValue(species, out List<int>? list) || list.Count == 0)
            {
                continue;
            }

            words.Add((ushort)(Gen4SpeciesMarker + species));
            words.AddRange(list.Select(m => (ushort)m));
        }

        words.Add(0xFFFF);
        byte[] data = new byte[words.Count * 2];
        for (int i = 0; i < words.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 2), words[i]);
        }

        if (MaxGen4Bytes is { } max && data.Length > max)
        {
            throw new InvalidOperationException(
                $"Trop de capacités Œuf : {data.Length} octets pour {max} disponibles dans ce jeu. Retirez-en quelques-unes.");
        }

        return data;
    }

    /// <summary>
    /// Locates a Gen 4 table in a binary block (overlay): it starts with 20001 (Bulbasaur) and contains
    /// only valid species markers and plausible move numbers up to 0xFFFF.
    /// </summary>
    public static int FindGen4Table(ReadOnlySpan<byte> data, int maxSpecies = 700, int maxMove = 600)
    {
        for (int start = 0; start + 4 < data.Length; start += 2)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(data[start..]) != Gen4SpeciesMarker + 1)
            {
                continue;
            }

            int i = start;
            int species = 0;
            bool isValid = true;
            while (i + 2 <= data.Length)
            {
                int w = BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
                if (w == 0xFFFF)
                {
                    break;
                }

                if (w > Gen4SpeciesMarker)
                {
                    if (w > Gen4SpeciesMarker + maxSpecies)
                    {
                        isValid = false;
                        break;
                    }

                    species++;
                }
                else if (w == 0 || w > maxMove)
                {
                    isValid = false;
                    break;
                }

                i += 2;
            }

            if (isValid && species >= 50)
            {
                return start;
            }
        }

        return -1;
    }

    // ------------------------------------------------------------------ Gen 5

    /// <summary>Reads the Gen 5 egg moves from the NARC entries, one per species.</summary>
    public static EggMoveTable ReadGen5(IReadOnlyList<byte[]> entries)
    {
        var moves = new Dictionary<int, List<int>>();
        var empty = new HashSet<int>();
        for (int s = 0; s < entries.Count; s++)
        {
            byte[] e = entries[s];
            if (e.Length < 2)
            {
                empty.Add(s);
                moves[s] = [];
                continue;
            }

            int count = BinaryPrimitives.ReadUInt16LittleEndian(e);
            var list = new List<int>(count);
            for (int k = 0; k < count && 2 + k * 2 + 2 <= e.Length; k++)
            {
                list.Add(BinaryPrimitives.ReadUInt16LittleEndian(e.AsSpan(2 + k * 2)));
            }

            moves[s] = list;
        }

        return new EggMoveTable(5, moves, [], empty);
    }

    /// <summary>Returns the bytes of the Gen 5 entry of the species.</summary>
    public byte[] WriteGen5Entry(int species)
    {
        IReadOnlyList<int> list = Get(species);
        if (list.Count == 0 && _emptyEntries.Contains(species))
        {
            return [];
        }

        byte[] data = new byte[2 + list.Count * 2];
        BinaryPrimitives.WriteUInt16LittleEndian(data, (ushort)list.Count);
        for (int k = 0; k < list.Count; k++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2 + k * 2), (ushort)list[k]);
        }

        return data;
    }
}
