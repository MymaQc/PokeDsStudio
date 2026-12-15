using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Battle;

/// <summary>Effectiveness of an attacking type against a defending type.</summary>
public enum Effectiveness
{
    /// <summary>No effect (×0).</summary>
    Immune,
    /// <summary>Not very effective (×0.5).</summary>
    NotVery,
    /// <summary>Normal effectiveness (×1).</summary>
    Normal,
    /// <summary>Super effective (×2).</summary>
    Super,
}

/// <summary>One location of the type chart in the ROM.</summary>
/// <param name="Overlay">ARM9 overlay containing the chart, or -1 for the (decompressed) ARM9 itself.</param>
/// <param name="Offset">Position of the chart in the overlay or in the decompressed ARM9.</param>
/// <param name="Length">Size of the space reserved for the chart, in bytes.</param>
/// <param name="Description">Description in French (format, role).</param>
public sealed record TypeChartLocation(int Overlay, int Offset, int Length, string Description)
{
    /// <summary>True if the chart is stored in the ARM9 itself rather than in an overlay.</summary>
    public bool IsArm9
    {
        get
        {
            return Overlay < 0;
        }
    }
}

/// <summary>
/// Type chart (effectiveness of each attacking type against each defending type), read from the game code.
/// <para>
/// <b>Gen 4</b> (battle overlay: 11 in Diamond/Pearl, 12 in HeartGold/SoulSilver; Platinum not verified,
/// but the search does not depend on the overlay number): list of triplets
/// <c>(attacking type, defending type, multiplier)</c> with 0 (×0), 5 (×0.5), 10 (×1) or 20 (×2); only
/// combinations other than ×1 are listed. The separator <c>FE FE 00</c> precedes the entries ignored under
/// the effect of Foresight / Odor Sleuth and the Ability Scrappy (Normal and Fighting against Ghost), and
/// <c>FF FF 00</c> ends the list. The space is fixed: the original number of entries cannot be exceeded
/// (<see cref="Capacity"/>). Diamond/Pearl also contain in the ARM9 a second copy (110 triplets,
/// multipliers 0 = ×0, 1 = ×0.5, 2 = ×2, with no separator or terminator) used by a small lookup function
/// outside the damage calculation; it is kept up to date on save.
/// </para>
/// <para>
/// <b>Gen 5</b> (battle overlay: 93 in Black/White, 167 in Black 2/White 2): 17 × 17 byte matrix
/// (row = attacking type, column = defending type) holding 0 (×0), 2 (×0.5), 4 (×1) or 8 (×2).
/// Black 2/White 2 have an identical second copy in overlay 55; all copies are rewritten.
/// </para>
/// <para>
/// The charts are located through the code pointers that reference them (and, for the Gen 4 ARM9 copy,
/// through the function that walks it), never through their contents: a chart that was already modified is still found.
/// </para>
/// </summary>
public sealed class TypeChart
{
    /// <summary>The Gen 4 "???" type (not shown in the display).</summary>
    public const int Gen4MysteryType = 9;

    /// <summary>Type index of Normal in the Gen 4 type numbering.</summary>
    public const int Gen4Normal = 0;

    /// <summary>Type index of Fighting in the Gen 4 type numbering.</summary>
    public const int Gen4Fighting = 1;

    /// <summary>Type index of Ghost in the Gen 4 type numbering.</summary>
    public const int Gen4Ghost = 7;

    private const byte Gen4Immune = 0;
    private const byte Gen4NotVery = 5;
    private const byte Gen4Neutral = 10;
    private const byte Gen4Super = 20;
    private const byte Gen4Foresight = 0xFE;
    private const byte Gen4End = 0xFF;
    private const int Gen5Size = 17;

    /// <summary>Minimum number of entries to recognize a Gen 4 list (110 originally).</summary>
    private const int Gen4MinEntries = 50;

    private readonly Effectiveness[,] _cells;
    private readonly int _size;

    // Gen 4: original list (order kept on save).
    private readonly List<Gen4Entry> _gen4Original = [];
    private int _gen4Slots; // number of reserved triplets, including separator and terminator
    private Gen4Lookup? _gen4Lookup;

    // Gen 5: copies of the matrix.
    private readonly List<TypeChartLocation> _locations = [];

    private readonly record struct Gen4Entry(byte Atk, byte Def, byte Mul, bool IsForesight);
    private sealed record Gen4Lookup(int Offset, int Count);

    private TypeChart(int generation, int size)
    {
        Generation = generation;
        _size = size;
        _cells = new Effectiveness[size, size];
        for (int a = 0; a < size; a++)
        {
            for (int d = 0; d < size; d++)
            {
                _cells[a, d] = Effectiveness.Normal;
            }
        }

        Types = generation == 4
            ? Enumerable.Range(0, size).Where(t => t != Gen4MysteryType).ToArray()
            : Enumerable.Range(0, size).ToArray();
    }

    /// <summary>Game generation of the chart, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Type IDs in display order (without "???" in Gen 4).</summary>
    public IReadOnlyList<int> Types { get; }

    /// <summary>Locations of the chart in the ROM (the first one is the one used by the damage calculation).</summary>
    public IReadOnlyList<TypeChartLocation> Locations
    {
        get
        {
            return _locations;
        }
    }

    /// <summary>
    /// Maximum number of combinations other than ×1. Gen 4: size of the original list (and of the ARM9 copy
    /// in Diamond/Pearl); Gen 5: all the cells of the matrix.
    /// </summary>
    public int Capacity
    {
        get
        {
            return Generation == 4
                ? Math.Min(_gen4Slots - 2, _gen4Lookup?.Count ?? int.MaxValue)
                : Types.Count * Types.Count;
        }
    }

    /// <summary>Current number of combinations other than ×1 (entries to write in Gen 4).</summary>
    public int UsedEntries
    {
        get
        {
            int n = 0;
            foreach (Effectiveness e in _cells)
            {
                if (e != Effectiveness.Normal)
                {
                    n++;
                }
            }

            return n;
        }
    }

    /// <summary>Corresponding damage multiplier.</summary>
    public static double Multiplier(Effectiveness e)
    {
        return e switch
        {
            Effectiveness.Immune => 0,
            Effectiveness.NotVery => 0.5,
            Effectiveness.Super => 2,
            _ => 1,
        };
    }

    /// <summary>
    /// Returns the effectiveness of an attacking type against a defending type; throws if a type index is out of range.
    /// </summary>
    public Effectiveness Get(int atk, int def)
    {
        Check(atk, nameof(atk));
        Check(def, nameof(def));
        return _cells[atk, def];
    }

    /// <summary>
    /// Sets the effectiveness of an attacking type against a defending type; throws if a type index or the value is
    /// invalid.
    /// </summary>
    public void Set(int atk, int def, Effectiveness e)
    {
        Check(atk, nameof(atk));
        Check(def, nameof(def));
        if (!Enum.IsDefined(e))
        {
            throw new ArgumentOutOfRangeException(nameof(e));
        }

        _cells[atk, def] = e;
    }

    private void Check(int type, string name)
    {
        if (!Types.Contains(type))
        {
            throw new ArgumentOutOfRangeException(name, $"Type {type} absent de la table des types.");
        }
    }

    // ------------------------------------------------------------------ Reading

    /// <summary>Reads the type chart from the ROM, or null if it cannot be found.</summary>
    public static TypeChart? Load(RomProject p)
    {
        return p.Game.Generation == 4 ? LoadGen4(p) : LoadGen5(p);
    }

    /// <summary>Decompressed contents of the ARM9 (-1) and of the ARM9 overlays, with their RAM address.</summary>
    private static IEnumerable<(int Id, byte[] Data, uint Ram)> Modules(RomProject p)
    {
        yield return (-1, EncounterLocations.DecompressedArm9Copy(p.Rom), p.Rom.Header.Arm9RamAddress);
        foreach (OverlayEntry entry in p.Rom.Arm9Overlays)
        {
            byte[] data;
            try
            {
                data = p.Rom.GetOverlay((int)entry.Id);
            }
            catch (Exception)
            {
                continue;
            }

            yield return ((int)entry.Id, data, entry.RamAddress);
        }
    }

    /// <summary>Positions referenced by a pointer (aligned u32) from the module to itself, with their reference
    /// count.</summary>
    private static Dictionary<int, int> SelfPointers(byte[] data, uint ram, int minLength)
    {
        var result = new Dictionary<int, int>();
        for (int i = 0; i + 4 <= data.Length; i += 4)
        {
            long off = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i)) - ram;
            if (off >= 0 && off + minLength <= data.Length)
            {
                result[(int)off] = result.GetValueOrDefault((int)off) + 1;
            }
        }

        return result;
    }

    private static Effectiveness? DecodeGen4(byte mul)
    {
        return mul switch
        {
            Gen4Immune => Effectiveness.Immune,
            Gen4NotVery => Effectiveness.NotVery,
            Gen4Neutral => Effectiveness.Normal,
            Gen4Super => Effectiveness.Super,
            _ => null,
        };
    }

    private static byte EncodeGen4(Effectiveness e)
    {
        return e switch
        {
            Effectiveness.Immune => Gen4Immune,
            Effectiveness.NotVery => Gen4NotVery,
            Effectiveness.Super => Gen4Super,
            _ => Gen4Neutral,
        };
    }

    /// <summary>
    /// Parses a Gen 4 list at <paramref name="o"/>: returns its entries and the number of reserved triplets
    /// (including the terminator and any <c>FF FF 00</c> padding triplets that follow it), or null.
    /// </summary>
    private static (List<Gen4Entry> Entries, int Slots)? ParseGen4(byte[] d, int o, int size)
    {
        var entries = new List<Gen4Entry>();
        bool isForesight = false;
        int i = o;
        while (true)
        {
            if (i + 3 > d.Length || entries.Count > 1000)
            {
                return null;
            }

            byte a = d[i];
            byte b = d[i + 1];
            byte m = d[i + 2];
            if (a == Gen4End && b == Gen4End)
            {
                break;
            }

            if (a == Gen4Foresight && b == Gen4Foresight)
            {
                if (isForesight)
                {
                    return null;
                }

                isForesight = true;
            }
            else if (a < size && b < size && DecodeGen4(m) is not null)
            {
                entries.Add(new Gen4Entry(a, b, m, isForesight));
            }
            else
            {
                return null;
            }

            i += 3;
        }

        if (entries.Count(e => !e.IsForesight) < Gen4MinEntries)
        {
            return null;
        }
        // Including separator and terminator (the rewritten list always has both).
        int slots = (i - o) / 3 + 1;
        // Padding left by a previous save (shortened list): it is part of the available space.
        for (i += 3; i + 3 <= d.Length && d[i] == Gen4End && d[i + 1] == Gen4End && d[i + 2] == 0; i += 3)
        {
            slots++;
        }

        return (entries, slots);
    }

    private static TypeChart? LoadGen4(RomProject p)
    {
        const int Size = 18;
        foreach ((int id, byte[] data, uint ram) in Modules(p))
        {
            foreach (int off in SelfPointers(data, ram, Gen4MinEntries * 3).Keys.Order())
            {
                if (data[off] >= Size || data[off + 1] >= Size || DecodeGen4(data[off + 2]) is null)
                {
                    continue;
                }

                if (ParseGen4(data, off, Size) is not { } parsed)
                {
                    continue;
                }

                var chart = new TypeChart(4, Size) { _gen4Slots = parsed.Slots };
                foreach (Gen4Entry e in parsed.Entries)
                {
                    chart._gen4Original.Add(e);
                    // In case of a duplicate, the first entry wins.
                    if (!chart._gen4Original.Take(chart._gen4Original.Count - 1).Any(x => x.Atk == e.Atk && x.Def == e.Def))
                    {
                        chart._cells[e.Atk, e.Def] = DecodeGen4(e.Mul)!.Value;
                    }
                }

                chart._locations.Add(new TypeChartLocation(id, off, parsed.Slots * 3,
                    $"Liste de triplets (type offensif, type défensif, ×0/×0,5/×2), {parsed.Slots - 2} entrées au plus"));

                chart._gen4Lookup = FindGen4Lookup(p);
                if (chart._gen4Lookup is { } lookup)
                {
                    chart._locations.Add(new TypeChartLocation(-1, lookup.Offset, lookup.Count * 3,
                        $"Copie de l'ARM9 ({lookup.Count} triplets, multiplicateurs 0/1/2) consultée hors calcul des dégâts"));
                }

                return chart;
            }
        }

        return null;
    }

    /// <summary>
    /// ARM9 copy in Diamond/Pearl, found through the function that walks it:
    /// <code>
    /// ldr r4, =table ; movs r3, #0
    /// loop : ldrb r2, [r4] ; cmp r0, r2 ; bne next ; ldrb r2, [r4, #1] ; cmp r1, r2 ; bne next
    ///        lsls r0, r3, #1 ; adds r1, r3, r0 ; ldr r0, =table+2 ; ldrb r0, [r0, r1] ; … returns the multiplier
    /// next : adds r3, #1 ; adds r4, #3 ; cmp r3, #N ; bcc loop ; movs r0, #3 (×1)
    /// </code>
    /// </summary>
    private static Gen4Lookup? FindGen4Lookup(RomProject p)
    {
        ReadOnlySpan<byte> body = [0x00, 0x23, 0x22, 0x78, 0x90, 0x42, 0x08, 0xD1, 0x62, 0x78, 0x91, 0x42, 0x05, 0xD1, 0x58, 0x00, 0x19, 0x18];
        ReadOnlySpan<byte> loop = [0x5B, 0x1C, 0xE4, 0x1C];
        byte[] arm9 = EncounterLocations.DecompressedArm9Copy(p.Rom);
        uint ram = p.Rom.Header.Arm9RamAddress;
        for (int i = arm9.AsSpan().IndexOf(body); i >= 2; i = NextIndex(arm9, body, i))
        {
            int ldr = BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(i - 2));
            if ((ldr & 0xFF00) != 0x4C00)
            {
                continue;
            }

            int literal = ((i - 2 + 4) & ~3) + (ldr & 0xFF) * 4;
            if (literal + 4 > arm9.Length)
            {
                continue;
            }

            long table = (long)BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(literal)) - ram;
            int window = Math.Min(48, arm9.Length - i);
            int l = arm9.AsSpan(i, window).IndexOf(loop);
            if (l < 0 || i + l + 6 > arm9.Length || arm9[i + l + 5] != 0x2B)
            {
                continue;
            }

            int count = arm9[i + l + 4];
            if (table < 0 || table + count * 3 > arm9.Length || count < Gen4MinEntries)
            {
                continue;
            }

            bool isValid = true;
            for (int k = 0; k < count && isValid; k++)
            {
                int o = (int)table + k * 3;
                isValid = (arm9[o] < 18 && arm9[o + 1] < 18 || arm9[o] == 0xFF && arm9[o + 1] == 0xFF) && arm9[o + 2] <= 3;
            }

            if (isValid)
            {
                return new Gen4Lookup((int)table, count);
            }
        }

        return null;
    }

    private static int NextIndex(byte[] data, ReadOnlySpan<byte> pattern, int from)
    {
        int k = data.AsSpan(from + 1).IndexOf(pattern);
        return k < 0 ? -1 : from + 1 + k;
    }

    private static bool IsGen5Matrix(byte[] d, int o)
    {
        int fours = 0;
        for (int i = 0; i < Gen5Size * Gen5Size; i++)
        {
            byte v = d[o + i];
            if (v is not (0 or 2 or 4 or 8))
            {
                return false;
            }

            if (v == 4)
            {
                fours++;
            }
        }

        return fours >= 150;
    }

    private static Effectiveness DecodeGen5(byte v)
    {
        return v switch
        {
            0 => Effectiveness.Immune,
            2 => Effectiveness.NotVery,
            8 => Effectiveness.Super,
            _ => Effectiveness.Normal,
        };
    }

    private static byte EncodeGen5(Effectiveness e)
    {
        return e switch
        {
            Effectiveness.Immune => 0,
            Effectiveness.NotVery => 2,
            Effectiveness.Super => 8,
            _ => 4,
        };
    }

    private static TypeChart? LoadGen5(RomProject p)
    {
        const int Len = Gen5Size * Gen5Size;
        var found = new List<(int Id, int Offset, int ModuleSize, byte[] Data)>();
        foreach ((int id, byte[] data, uint ram) in Modules(p))
        {
            // Matrices referenced by a pointer in the module; if two candidates overlap,
            // the most referenced one (then the first) wins.
            var candidates = SelfPointers(data, ram, Len)
                .Where(kv => IsGen5Matrix(data, kv.Key))
                .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
                .Select(kv => kv.Key)
                .ToList();
            var kept = new List<int>();
            foreach (int off in candidates)
            {
                if (kept.All(k => Math.Abs(k - off) >= Len))
                {
                    kept.Add(off);
                }
            }

            foreach (int off in kept.Order())
            {
                found.Add((id, off, data.Length, data));
            }
        }

        if (found.Count == 0)
        {
            return null;
        }

        // The main chart is the one in the largest module (the battle overlay).
        found = [.. found.OrderByDescending(f => f.ModuleSize).ThenBy(f => f.Id)];
        var chart = new TypeChart(5, Gen5Size);
        (int Id, int Offset, int ModuleSize, byte[] Data) main = found[0];
        for (int a = 0; a < Gen5Size; a++)
        {
            for (int d = 0; d < Gen5Size; d++)
            {
                chart._cells[a, d] = DecodeGen5(main.Data[main.Offset + a * Gen5Size + d]);
            }
        }

        for (int k = 0; k < found.Count; k++)
        {
            chart._locations.Add(new TypeChartLocation(found[k].Id, found[k].Offset, Len, k == 0
                ? "Matrice 17 × 17 (0/2/4/8) du calcul des dégâts"
                : "Copie de la matrice 17 × 17, tenue à jour"));
        }

        return chart;
    }

    // ------------------------------------------------------------------ Writing

    /// <summary>
    /// Writes the chart to the ROM (all copies). An unchanged chart modifies no byte.
    /// </summary>
    /// <exception cref="InvalidOperationException">Too many combinations for the available space (Gen 4).</exception>
    public void Save(RomProject p)
    {
        if (Generation == 4)
        {
            SaveGen4(p);
        }
        else
        {
            SaveGen5(p);
        }
    }

    private void SaveGen5(RomProject p)
    {
        byte[] matrix = new byte[Gen5Size * Gen5Size];
        for (int a = 0; a < Gen5Size; a++)
        {
            for (int d = 0; d < Gen5Size; d++)
            {
                matrix[a * Gen5Size + d] = EncodeGen5(_cells[a, d]);
            }
        }

        foreach (TypeChartLocation loc in _locations)
        {
            WriteIfChanged(p, loc.Overlay, loc.Offset, matrix);
        }
    }

    /// <summary>"Ignored by Foresight" entries for a new combination: Normal/Fighting immunities against
    /// Ghost.</summary>
    private static bool ForesightRule(int atk, int def)
    {
        return def == Gen4Ghost && atk is Gen4Normal or Gen4Fighting;
    }

    /// <summary>
    /// Rebuilds the Gen 4 list from the matrix: original entries stay in place (bytes unchanged if their
    /// value is), removed entries disappear and new ones are appended at the end of their section. An immunity
    /// stays in the "Foresight" section if it was there or if it is Normal/Fighting against Ghost; any other
    /// value goes into the main section.
    /// </summary>
    internal (List<(byte Atk, byte Def, byte Mul)> Main, List<(byte Atk, byte Def, byte Mul)> Foresight) BuildGen4Lists()
    {
        var main = new List<(byte, byte, byte)>();
        var fore = new List<(byte, byte, byte)>();
        var done = new HashSet<(int, int)>();
        var movedMain = new List<(byte, byte, byte)>();
        var movedFore = new List<(byte, byte, byte)>();

        foreach (Gen4Entry e in _gen4Original)
        {
            if (!done.Add((e.Atk, e.Def)))
            {
                continue;
            }

            Effectiveness value = _cells[e.Atk, e.Def];
            if (DecodeGen4(e.Mul) == value)
            {
                (e.IsForesight ? fore : main).Add((e.Atk, e.Def, e.Mul));
                continue;
            }

            if (value == Effectiveness.Normal)
            {
                continue;
            }

            bool isMovedToForesight = value == Effectiveness.Immune && (e.IsForesight || ForesightRule(e.Atk, e.Def));
            if (isMovedToForesight == e.IsForesight)
            {
                (isMovedToForesight ? fore : main).Add((e.Atk, e.Def, EncodeGen4(value)));
            }
            else
            {
                (isMovedToForesight ? movedFore : movedMain).Add((e.Atk, e.Def, EncodeGen4(value)));
            }
        }

        main.AddRange(movedMain);
        fore.AddRange(movedFore);

        for (int a = 0; a < _size; a++)
        {
            for (int d = 0; d < _size; d++)
            {
                Effectiveness value = _cells[a, d];
                if (value == Effectiveness.Normal || done.Contains((a, d)))
                {
                    continue;
                }

                bool isMovedToForesight = value == Effectiveness.Immune && ForesightRule(a, d);
                (isMovedToForesight ? fore : main).Add(((byte)a, (byte)d, EncodeGen4(value)));
            }
        }

        return (main, fore);
    }

    private void SaveGen4(RomProject p)
    {
        (List<(byte Atk, byte Def, byte Mul)> main, List<(byte Atk, byte Def, byte Mul)> fore) = BuildGen4Lists();
        int count = main.Count + fore.Count;
        if (count > Capacity)
        {
            throw new InvalidOperationException(
                $"La table des types compte {count} combinaisons différentes de ×1, mais la place disponible dans le jeu " +
                $"n'en permet que {Capacity}. Remettez à « Normal » au moins {count - Capacity} combinaison(s).");
        }

        byte[] list = new byte[_gen4Slots * 3];
        int o = 0;
        foreach ((byte a, byte d, byte m) in main)
        {
            list[o++] = a;
            list[o++] = d;
            list[o++] = m;
        }

        list[o++] = Gen4Foresight;
        list[o++] = Gen4Foresight;
        list[o++] = 0;
        foreach ((byte a, byte d, byte m) in fore)
        {
            list[o++] = a;
            list[o++] = d;
            list[o++] = m;
        }

        while (o < list.Length)
        {
            list[o++] = Gen4End;
            list[o++] = Gen4End;
            list[o++] = 0;
        }

        TypeChartLocation battle = _locations[0];
        WriteIfChanged(p, battle.Overlay, battle.Offset, list);

        if (_gen4Lookup is { } lookup)
        {
            // ARM9 copy: same entries (main section then "Foresight"), multipliers 0/1/2;
            // free slots get a 0xFF type that matches no type (the function then returns ×1).
            byte[] copy = new byte[lookup.Count * 3];
            int c = 0;
            foreach ((byte a, byte d, byte m) in main.Concat(fore))
            {
                copy[c++] = a;
                copy[c++] = d;
                copy[c++] = m switch { Gen4Immune => 0, Gen4NotVery => 1, Gen4Super => 2, _ => 3 };
            }

            while (c < copy.Length)
            {
                copy[c++] = 0xFF;
                copy[c++] = 0xFF;
                copy[c++] = 3;
            }

            WriteIfChanged(p, -1, lookup.Offset, copy);
        }
    }

    /// <summary>Writes <paramref name="bytes"/> to the ARM9 (-1, decompressed if needed) or to an overlay, only if they
    /// differ.</summary>
    private static void WriteIfChanged(RomProject p, int overlay, int offset, byte[] bytes)
    {
        if (overlay < 0)
        {
            if (EncounterLocations.DecompressedArm9Copy(p.Rom).AsSpan(offset, bytes.Length).SequenceEqual(bytes))
            {
                return;
            }

            p.Rom.DecompressArm9();
            bytes.CopyTo(p.Rom.Arm9, offset);
            return;
        }

        byte[] data = p.Rom.GetOverlay(overlay);
        if (data.AsSpan(offset, bytes.Length).SequenceEqual(bytes))
        {
            return;
        }

        data = (byte[])data.Clone();
        bytes.CopyTo(data, offset);
        p.Rom.SetOverlay(overlay, data);
    }
}
