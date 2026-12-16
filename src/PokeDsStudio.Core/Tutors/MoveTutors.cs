using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Tutors;

/// <summary>A move taught by a Move Tutor.</summary>
public sealed class TutorMove
{
    /// <summary>Position of the tutor in the table.</summary>
    public int Index { get; init; }

    /// <summary>Move number taught by the tutor.</summary>
    public int Move { get; set; }

    /// <summary>
    /// Costs, in the order of <see cref="TutorTable.CostNames"/>: one value (Battle Points in HGSS, Shards in B2W2) or
    /// four in Platinum (red, blue, yellow and green Shards).
    /// </summary>
    public int[] Costs { get; init; } = [0];

    /// <summary>First cost: the only one, except in Platinum.</summary>
    public int Cost
    {
        get
        {
            return Costs[0];
        }
        set
        {
            Costs[0] = value;
        }
    }

    /// <summary>Group (tutor's location).</summary>
    public int Group { get; init; }
}

/// <summary>
/// Move Tutors. Supported:
/// <list type="bullet">
/// <item>HGSS (verified): 52 entries of 4 bytes in overlay 1 (u16 move, u8 cost in BP, u8 location),
/// compatibility in <c>fielddata/wazaoshie/waza_oshie.bin</c> (8 bytes per entry).</item>
/// <item>Platinum (verified): 38 entries of 12 bytes in overlay 5 (u16 move, 4 × u8 cost in red, blue, yellow and green
/// Shards, u16 unused, u32 location), directly followed by the compatibility (5 bytes per entry).</item>
/// <item>In both, the 505 compatibility entries are the species 1 to 493, then the alternate forms: the two Egg records
/// have no entry.</item>
/// <item>B2W2 (verified): 60 entries of 12 bytes in overlay 36 (u32 move, u32 cost in Shards,
/// u32 display order), 4 groups in the order Humilau City (13), Driftveil City (15), Nacrene City (15), Lacunosa Town
/// (17); compatibility in the personal record: one u32 per group, at 0x44, 0x3C, 0x48 and 0x40 respectively
/// (bit n = n-th move of the group in table order). The u32 at 0x38 (ultimate moves, Draco Meteor)
/// is not handled.</item>
/// </list>
/// DP and BW have no "classic" Move Tutors (the starters' ultimate moves and Draco Meteor
/// are handled separately by the game and are not supported here).
/// </summary>
public sealed class TutorTable
{
    /// <summary>Game the table belongs to.</summary>
    public GameInfo Game { get; }

    /// <summary>Overlay number holding the table.</summary>
    public int Overlay { get; }

    /// <summary>Byte offset of the table in the overlay.</summary>
    public int Offset { get; }

    /// <summary>Size in bytes of one table entry.</summary>
    public int EntrySize { get; }

    /// <summary>Moves of the tutor entries.</summary>
    public List<TutorMove> Moves { get; }

    /// <summary>
    /// Compatibility by personal record index (0 unused): <c>Compatibility[record][move]</c>.
    /// Records without compatibility data have an empty array.
    /// </summary>
    public bool[][] Compatibility { get; }

    internal TutorTable(GameInfo game, int overlay, int offset, int entrySize, List<TutorMove> moves, bool[][] compatibility)
    {
        Game = game;
        Overlay = overlay;
        Offset = offset;
        EntrySize = entrySize;
        Moves = moves;
        Compatibility = compatibility;
    }

    /// <summary>Number of tutor entries.</summary>
    public int Count
    {
        get
        {
            return Moves.Count;
        }
    }

    /// <summary>True if the game is Black 2 or White 2.</summary>
    public bool IsB2W2
    {
        get
        {
            return Game.Generation == 5;
        }
    }

    /// <summary>Group names (tutor locations; Unova cities in English, French names unverified).</summary>
    public IReadOnlyList<string> GroupNames
    {
        get
        {
            return Game.Family switch
            {
                GameFamily.Black2White2 => ["Humilau", "Driftveil", "Nacrene", "Lentimas"],
                GameFamily.Platinum => ["Route 212", "Aire de Survie", "Frimapic"],
                _ => ["Zone de Combat · tuteur 1", "Zone de Combat · tuteur 2", "Zone de Combat · tuteur 3", "Coup d'Boule (Bois aux Chênes)"],
            };
        }
    }

    /// <summary>Name of each cost of a move (see <see cref="TutorMove.Costs"/>).</summary>
    public IReadOnlyList<string> CostNames
    {
        get
        {
            return Game.Family switch
            {
                GameFamily.Black2White2 => ["Tessons"],
                GameFamily.Platinum => ["Rouges", "Bleus", "Jaunes", "Verts"],
                _ => ["PCo"],
            };
        }
    }

    /// <summary>Returns the name of a compatibility group, or a generic label if the group has no name.</summary>
    public string GroupName(int group)
    {
        return GroupNames.ElementAtOrDefault(group) ?? $"Groupe {group}";
    }
}

/// <summary>Extension methods to detect and access move tutor data of a project.</summary>
public static class MoveTutorData
{
    // HGSS: the list starts with Dive, Mud-Slap, Fury Cutter, Icy Wind.
    private static readonly int[] s_gen4Signature = [291, 189, 210, 196];
    // B2W2: Driftveil City group (Bind, Snore, Knock Off).
    private static readonly int[] s_b2W2Signature = [20, 173, 282];
    // B2W2: size of the groups in table order, and position of their bits in the personal record.
    private static readonly int[] s_b2W2GroupSizes = [13, 15, 15, 17];
    private static readonly int[] s_b2W2GroupPersonalOffsets = [0x44, 0x3C, 0x48, 0x40];

    // HGSS: location of each tutor (byte 3 of the 52 entries). Never modified by the editor: serves as a fingerprint
    // to find the table even after the moves have been modified.
    private static readonly byte[] s_hgssLocations =
    [
        0, 1, 0, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 2, 2, 0, 2, 1, 1, 1, 2, 1, 0, 0, 1, 1,
        1, 1, 1, 2, 2, 1, 0, 1, 0, 0, 2, 2, 1, 1, 2, 2, 2, 2, 2, 2, 2, 1, 1, 2, 0, 3,
    ];

    // Platinum: location of each tutor (u32 at +8 of the 38 entries), same use.
    private static readonly byte[] s_platinumLocations =
    [
        0, 1, 0, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 2, 2, 0, 2, 1, 1,
        1, 2, 1, 0, 0, 1, 1, 1, 1, 1, 2, 2, 1, 0, 1, 0, 0, 2, 2,
    ];

    private const int PlatinumEntrySize = 12;
    private const int PlatinumCompatibilitySize = 5;
    private const int Gen4CompatibilityCount = 505;

    /// <summary>Path in the ROM of the HGSS move tutor compatibility file.</summary>
    public const string Gen4CompatibilityPath = "fielddata/wazaoshie/waza_oshie.bin";

    // Weak table: the cache does not keep the project (and its ROM) alive once it is no longer used.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RomProject, System.Runtime.CompilerServices.StrongBox<(int Overlay, int Offset)?>> s_cache = new();

    /// <summary>Location of the table (null if the game has no tutors or the pattern is not found).</summary>
    public static (int Overlay, int Offset)? FindTable(RomProject p)
    {
        lock (s_cache)
        {
            if (s_cache.TryGetValue(p, out StrongBox<(int Overlay, int Offset)?>? known))
            {
                return known.Value;
            }

            (int, int)? found = null;
            bool isSupported = p.Game.Family is GameFamily.HeartGoldSoulSilver or GameFamily.Platinum or GameFamily.Black2White2;
            if (isSupported)
            {
                int moveCount = p.MoveNames.Count;
                // 1) Structural fingerprint (independent of the moves, therefore valid after modification).
                foreach (OverlayEntry ov in p.Rom.Arm9Overlays)
                {
                    byte[] data = p.Rom.GetOverlay((int)ov.Id);
                    int o = p.Game.Family switch
                    {
                        GameFamily.HeartGoldSoulSilver => FindHgss(data, moveCount),
                        GameFamily.Black2White2 => FindB2W2(data, moveCount),
                        GameFamily.Platinum => FindPlatinum(data, moveCount),
                        _ => -1,
                    };
                    if (o >= 0)
                    {
                        found = ((int)ov.Id, o);
                        break;
                    }
                }
                // 2) Original moves (fallback for HGSS and B2W2).
                (int[] sig, int stride, bool isWide32) = p.Game.Generation == 4 ? (s_gen4Signature, 4, false) : (s_b2W2Signature, 12, true);
                foreach (OverlayEntry ov in p.Rom.Arm9Overlays)
                {
                    if (found is not null || p.Game.Family == GameFamily.Platinum)
                    {
                        break;
                    }

                    byte[] data = p.Rom.GetOverlay((int)ov.Id);
                    int o = Find(data, sig, stride, isWide32);
                    if (o >= 0)
                    {
                        found = ((int)ov.Id, o);
                        break;
                    }
                }
            }

            s_cache.AddOrUpdate(p, new(found));
            return found;
        }
    }

    private static int FindHgss(byte[] data, int moveCount)
    {
        int n = s_hgssLocations.Length;
        for (int o = 0; o + n * 4 <= data.Length; o += 2)
        {
            int k = 0;
            for (; k < n; k++)
            {
                int e = o + k * 4;
                int move = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(e));
                if (data[e + 3] != s_hgssLocations[k] || move <= 0 || move >= moveCount)
                {
                    break;
                }
            }

            if (k == n)
            {
                return o;
            }
        }

        return -1;
    }

    private static int FindPlatinum(byte[] data, int moveCount)
    {
        int n = s_platinumLocations.Length;
        int size = n * PlatinumEntrySize + Gen4CompatibilityCount * PlatinumCompatibilitySize;
        for (int o = 0; o + size <= data.Length; o += 4)
        {
            int k = 0;
            for (; k < n; k++)
            {
                Span<byte> e = data.AsSpan(o + k * PlatinumEntrySize, PlatinumEntrySize);
                int move = BinaryPrimitives.ReadUInt16LittleEndian(e);
                if (BinaryPrimitives.ReadUInt32LittleEndian(e[8..]) != s_platinumLocations[k] || move <= 0 || move >= moveCount)
                {
                    break;
                }
            }

            if (k == n)
            {
                return o;
            }
        }

        return -1;
    }

    /// <summary>B2W2: 4 consecutive groups of 12-byte entries whose 3rd field (display order) is a
    /// permutation.</summary>
    private static int FindB2W2(byte[] data, int moveCount)
    {
        int total = s_b2W2GroupSizes.Sum();
        for (int o = 0; o + total * 12 <= data.Length; o += 4)
        {
            bool isValid = true;
            int index = 0;
            for (int g = 0; g < s_b2W2GroupSizes.Length && isValid; g++)
            {
                int size = s_b2W2GroupSizes[g];
                bool[] seen = new bool[size];
                for (int j = 0; j < size && isValid; j++, index++)
                {
                    Span<byte> e = data.AsSpan(o + index * 12, 12);
                    uint move = BinaryPrimitives.ReadUInt32LittleEndian(e);
                    uint cost = BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
                    uint order = BinaryPrimitives.ReadUInt32LittleEndian(e[8..]);
                    isValid = move > 0 && move < moveCount && cost <= 255 && order < size && !seen[order];
                    if (isValid)
                    {
                        seen[order] = true;
                    }
                }
            }

            if (isValid)
            {
                return o;
            }
        }

        return -1;
    }

    private static int Find(byte[] data, int[] sig, int stride, bool isWide32)
    {
        for (int o = 0; o + stride * sig.Length <= data.Length; o += 2)
        {
            bool isValid = true;
            for (int k = 0; k < sig.Length && isValid; k++)
            {
                int v = isWide32
                    ? (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o + k * stride))
                    : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o + k * stride));
                isValid = v == sig[k];
            }

            if (isValid)
            {
                return o;
            }
        }

        return -1;
    }

    /// <summary>True if the game has a supported move tutor table.</summary>
    public static bool HasTutors(this RomProject p)
    {
        return p.LoadTutors() is not null;
    }

    /// <summary>Table of tutors and compatibilities (null if not supported).</summary>
    public static TutorTable? LoadTutors(this RomProject p)
    {
        if (FindTable(p) is not { } loc)
        {
            return null;
        }

        byte[] data = p.Rom.GetOverlay(loc.Overlay);
        int moveCount = p.MoveNames.Count;
        var moves = new List<TutorMove>();

        if (p.Game.Family == GameFamily.Platinum)
        {
            for (int i = 0; i < s_platinumLocations.Length; i++)
            {
                Span<byte> e = data.AsSpan(loc.Offset + i * PlatinumEntrySize, PlatinumEntrySize);
                moves.Add(new TutorMove
                {
                    Index = i,
                    Move = BinaryPrimitives.ReadUInt16LittleEndian(e),
                    Costs = [e[2], e[3], e[4], e[5]],
                    Group = e[8],
                });
            }

            ReadOnlySpan<byte> compat = data.AsSpan(loc.Offset + moves.Count * PlatinumEntrySize, Gen4CompatibilityCount * PlatinumCompatibilitySize);
            return new TutorTable(p.Game, loc.Overlay, loc.Offset, PlatinumEntrySize, moves, ReadGen4Compatibility(p, compat, PlatinumCompatibilitySize, moves.Count));
        }
        else if (p.Game.Generation == 4)
        {
            if (!p.Rom.FileExists(Gen4CompatibilityPath))
            {
                return null;
            }

            for (int i = 0; loc.Offset + (i + 1) * 4 <= data.Length; i++)
            {
                Span<byte> e = data.AsSpan(loc.Offset + i * 4, 4);
                int move = BinaryPrimitives.ReadUInt16LittleEndian(e);
                if (move <= 0 || move >= moveCount || e[3] > 3 || i >= 64)
                {
                    break;
                }

                moves.Add(new TutorMove { Index = i, Move = move, Cost = e[2], Group = e[3] });
            }

            byte[] compat = p.Rom.GetFile(Gen4CompatibilityPath);
            int entrySize = Gen4EntrySize(compat.Length, moves.Count);
            if (entrySize == 0)
            {
                return null;
            }

            return new TutorTable(p.Game, loc.Overlay, loc.Offset, 4, moves, ReadGen4Compatibility(p, compat, entrySize, moves.Count));
        }
        else
        {
            int index = 0;
            for (int g = 0; g < s_b2W2GroupSizes.Length; g++)
            {
                for (int j = 0; j < s_b2W2GroupSizes[g]; j++, index++)
                {
                    Span<byte> e = data.AsSpan(loc.Offset + index * 12, 12);
                    moves.Add(new TutorMove
                    {
                        Index = index,
                        Move = (int)BinaryPrimitives.ReadUInt32LittleEndian(e),
                        Cost = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[4..]),
                        Group = g,
                    });
                }
            }

            Narc narc = p.GetNarc(GameFile.PokemonPersonal);
            bool[][] table = new bool[narc.Count][];
            for (int s = 0; s < narc.Count; s++)
            {
                byte[] f = narc[s];
                if (s == 0 || f.Length < 0x4C)
                {
                    table[s] = [];
                    continue;
                }

                bool[] row = new bool[moves.Count];
                foreach (TutorMove m in moves)
                {
                    int bit = m.Index - GroupStart(m.Group);
                    uint word = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(s_b2W2GroupPersonalOffsets[m.Group]));
                    row[m.Index] = (word >> bit & 1) != 0;
                }

                table[s] = row;
            }

            return new TutorTable(p.Game, loc.Overlay, loc.Offset, 12, moves, table);
        }
    }

    /// <summary>
    /// Compatibility entry of a personal record, or -1 if it has none. The two Egg records (494 and 495) are skipped: the
    /// forms that follow them have the entries 493 and above.
    /// </summary>
    internal static int Gen4CompatibilityEntry(int record)
    {
        return record switch
        {
            0 or 494 or 495 => -1,
            < 494 => record - 1,
            _ => record - 3,
        };
    }

    private static bool[][] ReadGen4Compatibility(RomProject p, ReadOnlySpan<byte> compat, int size, int moveCount)
    {
        bool[][] table = new bool[p.GetNarc(GameFile.PokemonPersonal).Count][];
        for (int s = 0; s < table.Length; s++)
        {
            int e = Gen4CompatibilityEntry(s);
            if (e < 0 || (e + 1) * size > compat.Length)
            {
                table[s] = [];
                continue;
            }

            bool[] row = new bool[moveCount];
            for (int j = 0; j < moveCount; j++)
            {
                row[j] = (compat[e * size + j / 8] >> (j % 8) & 1) != 0;
            }

            table[s] = row;
        }

        return table;
    }

    private static void WriteGen4Compatibility(TutorTable table, Span<byte> compat, int size)
    {
        for (int s = 1; s < table.Compatibility.Length; s++)
        {
            bool[] row = table.Compatibility[s];
            int e = Gen4CompatibilityEntry(s);
            if (row.Length == 0 || e < 0 || (e + 1) * size > compat.Length)
            {
                continue;
            }

            for (int j = 0; j < row.Length; j++)
            {
                int at = e * size + j / 8;
                byte mask = (byte)(1 << (j % 8));
                compat[at] = row[j] ? (byte)(compat[at] | mask) : (byte)(compat[at] & ~mask);
            }
        }
    }

    private static int GroupStart(int group)
    {
        return s_b2W2GroupSizes.Take(group).Sum();
    }

    /// <summary>Size of a Gen 4 compatibility entry: smallest size ≥ number of moves / 8 that divides the
    /// file.</summary>
    internal static int Gen4EntrySize(int fileLength, int moveCount)
    {
        for (int size = (moveCount + 7) / 8; size <= 8; size++)
        {
            if (fileLength % size == 0 && fileLength / size is >= 493 and <= 540)
            {
                return size;
            }
        }

        return 0;
    }

    /// <summary>
    /// Writes the moves, costs and compatibilities. HGSS: overlay + compatibility file; Platinum: overlay only;
    /// B2W2: overlay + personal records (archive marked as modified).
    /// ⚠ B2W2: the bits are written directly into the records archive; any <c>PokemonPersonal</c> record
    /// loaded earlier and saved afterwards would overwrite them. Call this method after the other record
    /// saves (and reload the records kept in memory).
    /// </summary>
    public static void SaveTutors(this RomProject p, TutorTable table)
    {
        byte[] data = p.Rom.GetOverlay(table.Overlay);
        foreach (TutorMove m in table.Moves)
        {
            Span<byte> e = data.AsSpan(table.Offset + m.Index * table.EntrySize, table.EntrySize);
            if (table.EntrySize == 4)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(e, (ushort)m.Move);
                e[2] = (byte)Math.Clamp(m.Cost, 0, 255);
            }
            else if (p.Game.Family == GameFamily.Platinum)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(e, (ushort)m.Move);
                for (int i = 0; i < m.Costs.Length; i++)
                {
                    e[2 + i] = (byte)Math.Clamp(m.Costs[i], 0, 255);
                }
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(e, (uint)m.Move);
                BinaryPrimitives.WriteUInt32LittleEndian(e[4..], (uint)Math.Max(0, m.Cost));
            }
        }

        if (p.Game.Family == GameFamily.Platinum)
        {
            WriteGen4Compatibility(table, data.AsSpan(table.Offset + table.Count * PlatinumEntrySize, Gen4CompatibilityCount * PlatinumCompatibilitySize), PlatinumCompatibilitySize);
        }

        p.Rom.SetOverlay(table.Overlay, data);

        if (p.Game.Family == GameFamily.Platinum)
        {
            return;
        }

        if (p.Game.Generation == 4)
        {
            byte[] compat = p.Rom.GetFile(Gen4CompatibilityPath).ToArray();
            WriteGen4Compatibility(table, compat, Gen4EntrySize(compat.Length, table.Count));
            p.Rom.SetFile(Gen4CompatibilityPath, compat);
        }
        else
        {
            Narc narc = p.GetNarc(GameFile.PokemonPersonal);
            for (int s = 1; s < table.Compatibility.Length && s < narc.Count; s++)
            {
                bool[] row = table.Compatibility[s];
                if (row.Length == 0)
                {
                    continue;
                }

                byte[] f = narc[s].ToArray();
                for (int g = 0; g < s_b2W2GroupSizes.Length; g++)
                {
                    uint word = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(s_b2W2GroupPersonalOffsets[g]));
                    for (int j = 0; j < s_b2W2GroupSizes[g]; j++)
                    {
                        uint mask = 1u << j;
                        word = row[GroupStart(g) + j] ? word | mask : word & ~mask;
                    }

                    BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(s_b2W2GroupPersonalOffsets[g]), word);
                }

                narc[s] = f;
            }

            p.MarkDirty(GameFile.PokemonPersonal);
        }
    }
}
