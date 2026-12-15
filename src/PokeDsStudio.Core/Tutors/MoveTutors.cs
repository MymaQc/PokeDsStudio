using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.Core.Tutors;

/// <summary>A move taught by a Move Tutor.</summary>
public sealed class TutorMove
{
    public int Index { get; init; }
    public int Move { get; set; }
    /// <summary>Cost (Battle Points in HGSS/Platinum, Shards in B2W2).</summary>
    public int Cost { get; set; }
    /// <summary>Group (tutor's location).</summary>
    public int Group { get; init; }
    /// <summary>Extra raw field kept as is (HGSS/Pt: location; B2W2: display order).</summary>
    public int Extra { get; init; }
}

/// <summary>
/// Move Tutors. Supported:
/// <list type="bullet">
/// <item>HGSS (verified): 52 entries of 4 bytes in overlay 1 (u16 move, u8 cost in BP, u8 location),
/// compatibility in <c>fielddata/wazaoshie/waza_oshie.bin</c> (8 bytes per record, record no. = index − 1).</item>
/// <item>Platinum (unverified, no ROM): same format expected, table found by pattern.</item>
/// <item>B2W2 (verified on Black 2): 60 entries of 12 bytes in overlay 36 (u32 move, u32 cost in Shards,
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
    public GameInfo Game { get; }
    public int Overlay { get; }
    public int Offset { get; }
    public int EntrySize { get; }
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

    public int Count => Moves.Count;
    public bool IsB2W2 => Game.Generation == 5;

    /// <summary>Group names (tutor locations; Unova cities in English, French names unverified).</summary>
    public IReadOnlyList<string> GroupNames => IsB2W2
        ? ["Humilau", "Driftveil", "Nacrene", "Lentimas"]
        : Game.Family == GameFamily.HeartGoldSoulSilver
            ? ["Zone de Combat · tuteur 1", "Zone de Combat · tuteur 2", "Zone de Combat · tuteur 3", "Coup d'Boule (Bois aux Chênes)"]
            : ["Lieu 0", "Lieu 1", "Lieu 2", "Lieu 3"];

    public string GroupName(int group) => GroupNames.ElementAtOrDefault(group) ?? $"Groupe {group}";
}

public static class MoveTutorData
{
    // HGSS / Platinum: the list starts with Dive, Mud-Slap, Fury Cutter, Icy Wind.
    private static readonly int[] Gen4Signature = [291, 189, 210, 196];
    // B2W2: Driftveil City group (Bind, Snore, Knock Off).
    private static readonly int[] B2W2Signature = [20, 173, 282];
    // B2W2: size of the groups in table order, and position of their bits in the personal record.
    private static readonly int[] B2W2GroupSizes = [13, 15, 15, 17];
    private static readonly int[] B2W2GroupPersonalOffsets = [0x44, 0x3C, 0x48, 0x40];

    // HGSS: location of each tutor (byte 3 of the 52 entries). Never modified by the editor: serves as a fingerprint
    // to find the table even after the moves have been modified.
    private static readonly byte[] HgssLocations =
    [
        0, 1, 0, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 2, 2, 0, 2, 1, 1, 1, 2, 1, 0, 0, 1, 1,
        1, 1, 1, 2, 2, 1, 0, 1, 0, 0, 2, 2, 1, 1, 2, 2, 2, 2, 2, 2, 2, 1, 1, 2, 0, 3,
    ];

    public const string Gen4CompatibilityPath = "fielddata/wazaoshie/waza_oshie.bin";

    // Weak table: the cache does not keep the project (and its ROM) alive once it is no longer used.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RomProject, System.Runtime.CompilerServices.StrongBox<(int Overlay, int Offset)?>> Cache = new();

    /// <summary>Location of the table (null if the game has no tutors or the pattern is not found).</summary>
    public static (int Overlay, int Offset)? FindTable(RomProject p)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(p, out var known))
                return known.Value;
            (int, int)? found = null;
            bool supported = p.Game.Family is GameFamily.HeartGoldSoulSilver or GameFamily.Platinum or GameFamily.Black2White2;
            if (supported)
            {
                int moveCount = p.MoveNames.Count;
                // 1) Structural fingerprint (independent of the moves, therefore valid after modification).
                foreach (var ov in p.Rom.Arm9Overlays)
                {
                    var data = p.Rom.GetOverlay((int)ov.Id);
                    int o = p.Game.Family switch
                    {
                        GameFamily.HeartGoldSoulSilver => FindHgss(data, moveCount),
                        GameFamily.Black2White2 => FindB2W2(data, moveCount),
                        _ => -1,
                    };
                    if (o >= 0)
                    {
                        found = ((int)ov.Id, o);
                        break;
                    }
                }
                // 2) Original moves (Platinum; fallback for the others).
                var (sig, stride, w32) = p.Game.Generation == 4 ? (Gen4Signature, 4, false) : (B2W2Signature, 12, true);
                foreach (var ov in p.Rom.Arm9Overlays)
                {
                    if (found is not null)
                        break;
                    var data = p.Rom.GetOverlay((int)ov.Id);
                    int o = Find(data, sig, stride, w32);
                    if (o >= 0)
                    {
                        found = ((int)ov.Id, o);
                        break;
                    }
                }
            }
            Cache.AddOrUpdate(p, new(found));
            return found;
        }
    }

    private static int FindHgss(byte[] data, int moveCount)
    {
        int n = HgssLocations.Length;
        for (int o = 0; o + n * 4 <= data.Length; o += 2)
        {
            int k = 0;
            for (; k < n; k++)
            {
                int e = o + k * 4;
                int move = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(e));
                if (data[e + 3] != HgssLocations[k] || move <= 0 || move >= moveCount)
                    break;
            }
            if (k == n)
                return o;
        }
        return -1;
    }

    /// <summary>B2W2: 4 consecutive groups of 12-byte entries whose 3rd field (display order) is a
    /// permutation.</summary>
    private static int FindB2W2(byte[] data, int moveCount)
    {
        int total = B2W2GroupSizes.Sum();
        for (int o = 0; o + total * 12 <= data.Length; o += 4)
        {
            bool ok = true;
            int index = 0;
            for (int g = 0; g < B2W2GroupSizes.Length && ok; g++)
            {
                int size = B2W2GroupSizes[g];
                var seen = new bool[size];
                for (int j = 0; j < size && ok; j++, index++)
                {
                    var e = data.AsSpan(o + index * 12, 12);
                    uint move = BinaryPrimitives.ReadUInt32LittleEndian(e);
                    uint cost = BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
                    uint order = BinaryPrimitives.ReadUInt32LittleEndian(e[8..]);
                    ok = move > 0 && move < moveCount && cost <= 255 && order < size && !seen[order];
                    if (ok)
                        seen[order] = true;
                }
            }
            if (ok)
                return o;
        }
        return -1;
    }

    private static int Find(byte[] data, int[] sig, int stride, bool w32)
    {
        for (int o = 0; o + stride * sig.Length <= data.Length; o += 2)
        {
            bool ok = true;
            for (int k = 0; k < sig.Length && ok; k++)
            {
                int v = w32
                    ? (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o + k * stride))
                    : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o + k * stride));
                ok = v == sig[k];
            }
            if (ok)
                return o;
        }
        return -1;
    }

    public static bool HasTutors(this RomProject p) => p.LoadTutors() is not null;

    /// <summary>Table of tutors and compatibilities (null if not supported).</summary>
    public static TutorTable? LoadTutors(this RomProject p)
    {
        if (FindTable(p) is not { } loc)
            return null;
        var data = p.Rom.GetOverlay(loc.Overlay);
        int moveCount = p.MoveNames.Count;
        var moves = new List<TutorMove>();

        if (p.Game.Generation == 4)
        {
            if (!p.Rom.FileExists(Gen4CompatibilityPath))
                return null;
            for (int i = 0; loc.Offset + (i + 1) * 4 <= data.Length; i++)
            {
                var e = data.AsSpan(loc.Offset + i * 4, 4);
                int move = BinaryPrimitives.ReadUInt16LittleEndian(e);
                if (move <= 0 || move >= moveCount || e[3] > 3 || i >= 64)
                    break;
                moves.Add(new TutorMove { Index = i, Move = move, Cost = e[2], Group = e[3], Extra = e[3] });
            }
            var compat = p.Rom.GetFile(Gen4CompatibilityPath);
            int entrySize = Gen4EntrySize(compat.Length, moves.Count);
            if (entrySize == 0)
                return null;
            int personalCount = p.GetNarc(GameFile.PokemonPersonal).Count;
            var table = new bool[personalCount][];
            for (int s = 0; s < personalCount; s++)
            {
                int e = s - 1;
                if (s == 0 || (e + 1) * entrySize > compat.Length)
                {
                    table[s] = [];
                    continue;
                }
                table[s] = Enumerable.Range(0, moves.Count)
                    .Select(j => (compat[e * entrySize + j / 8] >> (j % 8) & 1) != 0).ToArray();
            }
            return new TutorTable(p.Game, loc.Overlay, loc.Offset, 4, moves, table);
        }
        else
        {
            int index = 0;
            for (int g = 0; g < B2W2GroupSizes.Length; g++)
                for (int j = 0; j < B2W2GroupSizes[g]; j++, index++)
                {
                    var e = data.AsSpan(loc.Offset + index * 12, 12);
                    moves.Add(new TutorMove
                    {
                        Index = index,
                        Move = (int)BinaryPrimitives.ReadUInt32LittleEndian(e),
                        Cost = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[4..]),
                        Group = g,
                        Extra = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[8..]),
                    });
                }
            var narc = p.GetNarc(GameFile.PokemonPersonal);
            var table = new bool[narc.Count][];
            for (int s = 0; s < narc.Count; s++)
            {
                var f = narc[s];
                if (s == 0 || f.Length < 0x4C)
                {
                    table[s] = [];
                    continue;
                }
                var row = new bool[moves.Count];
                foreach (var m in moves)
                {
                    int bit = m.Index - GroupStart(m.Group);
                    uint word = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(B2W2GroupPersonalOffsets[m.Group]));
                    row[m.Index] = (word >> bit & 1) != 0;
                }
                table[s] = row;
            }
            return new TutorTable(p.Game, loc.Overlay, loc.Offset, 12, moves, table);
        }
    }

    private static int GroupStart(int group) => B2W2GroupSizes.Take(group).Sum();

    /// <summary>Size of a Gen 4 compatibility entry: smallest size ≥ number of moves / 8 that divides the
    /// file.</summary>
    internal static int Gen4EntrySize(int fileLength, int moveCount)
    {
        for (int size = (moveCount + 7) / 8; size <= 8; size++)
            if (fileLength % size == 0 && fileLength / size is >= 493 and <= 540)
                return size;
        return 0;
    }

    /// <summary>
    /// Writes the moves, costs and compatibilities. HGSS/Pt: overlay + compatibility file;
    /// B2W2: overlay + personal records (archive marked as modified).
    /// ⚠ B2W2: the bits are written directly into the records archive; any <c>PokemonPersonal</c> record
    /// loaded earlier and saved afterwards would overwrite them. Call this method after the other record
    /// saves (and reload the records kept in memory).
    /// </summary>
    public static void SaveTutors(this RomProject p, TutorTable table)
    {
        var data = p.Rom.GetOverlay(table.Overlay);
        foreach (var m in table.Moves)
        {
            var e = data.AsSpan(table.Offset + m.Index * table.EntrySize, table.EntrySize);
            if (table.EntrySize == 4)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(e, (ushort)m.Move);
                e[2] = (byte)Math.Clamp(m.Cost, 0, 255);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(e, (uint)m.Move);
                BinaryPrimitives.WriteUInt32LittleEndian(e[4..], (uint)Math.Max(0, m.Cost));
            }
        }
        p.Rom.SetOverlay(table.Overlay, data);

        if (p.Game.Generation == 4)
        {
            var compat = p.Rom.GetFile(Gen4CompatibilityPath).ToArray();
            int size = Gen4EntrySize(compat.Length, table.Count);
            for (int s = 1; s < table.Compatibility.Length; s++)
            {
                var row = table.Compatibility[s];
                int e = s - 1;
                if (row.Length == 0 || (e + 1) * size > compat.Length)
                    continue;
                for (int j = 0; j < row.Length; j++)
                {
                    int at = e * size + j / 8;
                    byte mask = (byte)(1 << (j % 8));
                    compat[at] = row[j] ? (byte)(compat[at] | mask) : (byte)(compat[at] & ~mask);
                }
            }
            p.Rom.SetFile(Gen4CompatibilityPath, compat);
        }
        else
        {
            var narc = p.GetNarc(GameFile.PokemonPersonal);
            for (int s = 1; s < table.Compatibility.Length && s < narc.Count; s++)
            {
                var row = table.Compatibility[s];
                if (row.Length == 0)
                    continue;
                var f = narc[s].ToArray();
                for (int g = 0; g < B2W2GroupSizes.Length; g++)
                {
                    uint word = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(B2W2GroupPersonalOffsets[g]));
                    for (int j = 0; j < B2W2GroupSizes[g]; j++)
                    {
                        uint mask = 1u << j;
                        word = row[GroupStart(g) + j] ? word | mask : word & ~mask;
                    }
                    BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(B2W2GroupPersonalOffsets[g]), word);
                }
                narc[s] = f;
            }
            p.MarkDirty(GameFile.PokemonPersonal);
        }
    }
}
