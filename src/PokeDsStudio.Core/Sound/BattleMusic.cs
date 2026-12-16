using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Sound;

/// <summary>Battle type of a music track.</summary>
public enum BattleMusicKind
{
    /// <summary>Wild Pokémon.</summary>
    Wild,
    /// <summary>Trainers.</summary>
    Trainer,
}

/// <summary>Music of a battle type ("Gym Leader Roark", "Wild Pokémon").</summary>
public sealed class BattleMusicEntry
{
    internal BattleMusicEntry(BattleMusicKind kind, string label, int offset, int music)
    {
        Kind = kind;
        Label = label;
        Offset = offset;
        Music = Original = music;
    }

    /// <summary>Battle type this music entry belongs to, such as Gym Leader or wild Pokémon.</summary>
    public BattleMusicKind Kind { get; }

    /// <summary>Display name of the battle type.</summary>
    public string Label { get; }

    /// <summary>Position of the (u16) number in the ARM9 (Gen 4) or in the overlay (Gen 5).</summary>
    internal int Offset { get; }

    /// <summary>Sequence number played during the battle.</summary>
    public int Music { get; set; }

    /// <summary>Music sequence number read from the ROM, before any edit.</summary>
    public int Original { get; private set; }

    /// <summary>True if the music differs from the value read from the ROM.</summary>
    public bool IsModified
    {
        get
        {
            return Music != Original;
        }
    }

    internal void MarkSaved()
    {
        Original = Music;
    }
}

/// <summary>
/// Battle music.
/// <list type="bullet">
/// <item>Gen 4: ARM9 table, one row per opponent group: u16 transition, u16 music. The group depends on the
/// trainer class or the wild species. DP: 31 rows; Platinum: 35; HGSS: 45. It is located by its transitions (12 to 24).</item>
/// <item>Gen 5: encounter overlay. A table of u16 for the special classes (11 groups in BW, 14 in B2W2),
/// then one number for the other trainers; the wild Pokémon music tracks are the constants of the function
/// located just before. These positions are located by the code that reads them.</item>
/// </list>
/// </summary>
public sealed class BattleMusicTable
{
    private readonly int _overlay;

    private BattleMusicTable(int overlay, List<BattleMusicEntry> entries)
    {
        _overlay = overlay;
        Entries = entries;
    }

    /// <summary>Music entries of every battle type found in the ROM.</summary>
    public List<BattleMusicEntry> Entries { get; }

    /// <summary>True if at least one entry has been modified.</summary>
    public bool IsModified
    {
        get
        {
            return Entries.Any(e => e.IsModified);
        }
    }

    /// <summary>Table row: fixed label, or trainer classes whose name is displayed.</summary>
    private sealed record Row(string? Label, BattleMusicKind Kind, int[] Classes)
    {
        public static Row Trainer(params int[] classes)
        {
            return new(null, BattleMusicKind.Trainer, classes);
        }

        public static Row Trainer(string label)
        {
            return new(label, BattleMusicKind.Trainer, []);
        }

        public static Row Wild(string label)
        {
            return new(label, BattleMusicKind.Wild, []);
        }
    }

    // Groups read from the game code (DP 0x020475C0 and 0x02047668; Platinum 0x02051C20 and 0x02051CD0; HGSS tables 0x020FC3CA and 0x020FC3B4).
    private static readonly Row[] s_diamondRows =
    [
        Row.Trainer(62), Row.Trainer(74), Row.Trainer(75), Row.Trainer(76), Row.Trainer(77), Row.Trainer(78), Row.Trainer(64), Row.Trainer(79),
        Row.Trainer(65), Row.Trainer(66), Row.Trainer(67), Row.Trainer(68), Row.Trainer(69), Row.Trainer(63),
        Row.Wild("Shaymin"), Row.Wild("Dialga, Palkia"), Row.Wild("Créhelf, Créfadet"), Row.Wild("Créfollet"), Row.Wild("Arceus"),
        Row.Wild("Motisma, Heatran, Regigigas, Giratina, Darkrai"), Row.Wild("Cresselia"),
        Row.Trainer(73, 89), Row.Trainer(72, 87, 88), Row.Trainer(86),
        Row.Trainer("Tour de Combat"), Row.Trainer("Combat en liaison"), Row.Trainer("Dresseurs en combat double"),
        Row.Wild("Pokémon sauvages en combat double"), Row.Trainer(97),
        Row.Trainer("Autres dresseurs"), Row.Wild("Autres Pokémon sauvages"),
    ];

    private static readonly Row[] s_platinumRows =
    [
        Row.Trainer(62), Row.Trainer(74), Row.Trainer(75), Row.Trainer(76), Row.Trainer(77), Row.Trainer(78), Row.Trainer(64), Row.Trainer(79),
        Row.Trainer(65), Row.Trainer(66), Row.Trainer(67), Row.Trainer(68), Row.Trainer(69), Row.Trainer(63),
        Row.Wild("Shaymin"), Row.Wild("Dialga, Palkia"), Row.Wild("Créhelf, Créfadet"), Row.Wild("Créfollet"), Row.Wild("Arceus"),
        Row.Wild("Motisma, Heatran, Regigigas, Darkrai"), Row.Wild("Cresselia"), Row.Wild("Artikodin, Électhor, Sulfura"), Row.Wild("Giratina"),
        Row.Wild("Regirock, Regice, Registeel"),
        Row.Trainer(73, 89), Row.Trainer(72, 87, 88), Row.Trainer(86),
        Row.Trainer("Tour de Combat"), Row.Trainer("Combat en liaison"), Row.Trainer("Dresseurs en combat double"),
        Row.Wild("Pokémon sauvages en combat double"), Row.Trainer(97, 99, 100, 101, 102), Row.Trainer("Tanguy en combat double"),
        Row.Trainer("Autres dresseurs"), Row.Wild("Autres Pokémon sauvages"),
    ];

    private static readonly Row[] s_heartGoldRows =
    [
        Row.Trainer(66), Row.Trainer(67), Row.Trainer(70), Row.Trainer(72), Row.Trainer(74), Row.Trainer(75), Row.Trainer(73), Row.Trainer(76),
        Row.Trainer(98), Row.Trainer(103), Row.Trainer(104), Row.Trainer(105), Row.Trainer(106), Row.Trainer(107), Row.Trainer(108), Row.Trainer(110),
        Row.Trainer(87), Row.Trainer(89), Row.Trainer(112), Row.Trainer(88), Row.Trainer(86), Row.Trainer(23, 119),
        Row.Wild("Raikou"), Row.Wild("Entei"), Row.Wild("Suicune"), Row.Wild("Ho-Oh"), Row.Wild("Lugia"),
        Row.Wild("Groudon, Kyogre, Rayquaza"), Row.Wild("Mewtwo, Latias, Latios"),
        Row.Trainer(55, 62), Row.Trainer(118), Row.Trainer(117), Row.Trainer(116), Row.Trainer(114), Row.Trainer(124),
        Row.Trainer("Zone de Combat"), Row.Trainer("Combat en liaison"), Row.Trainer("Dresseurs en combat double"),
        Row.Wild("Pokémon sauvages en combat double"), Row.Trainer("Meneurs de la Zone de Combat"), Row.Trainer("Groupe 40 (inutilisé)"),
        Row.Trainer("Autres dresseurs"), Row.Wild("Autres Pokémon sauvages"), Row.Trainer(47), Row.Trainer(109),
    ];

    // Gen 5: class groups (BW 0x0209FEE4, B2W2 0x020922BC), then the constants of the wild Pokémon function.
    private static readonly Row[] s_blackRows =
    [
        Row.Trainer(37), Row.Trainer(38), Row.Trainer(10, 12, 11, 19, 20, 21, 22, 23, 54, 55, 56), Row.Trainer(78, 80, 79, 81),
        Row.Trainer(89), Row.Trainer(40), Row.Trainer(47), Row.Trainer(101), Row.Trainer(82), Row.Trainer(39, 77), Row.Trainer(100),
    ];

    private static readonly string[] s_blackWild =
    [
        "Pokémon puissants (Zoroark, herbe sombre…)", "Reshiram", "Zekrom", "Autres Pokémon sauvages",
        "Victini, Cobaltium, Terrakium, Viridium, Keldeo", "Boréas, Fulguris, Démétéros",
    ];

    private static readonly Row[] s_black2Rows =
    [
        Row.Trainer(115, 116, 113, 112, 117, 114, 118, 119), Row.Trainer(78, 80, 79, 81), Row.Trainer(100), Row.Trainer(145), Row.Trainer(195),
        Row.Trainer(186), Row.Trainer(40), Row.Trainer(187, 188, 192), Row.Trainer(193), Row.Trainer(189), Row.Trainer(191),
        Row.Trainer(227), Row.Trainer(235), Row.Trainer(197, 38),
    ];

    private static readonly string[] s_black2Wild =
    [
        "Pokémon puissants (Latias, Latios, Cresselia, Zoroark, Pyrax…)", "Reshiram", "Zekrom", "Kyurem Blanc", "Kyurem Noir", "Kyurem",
        "Victini, Cobaltium, Terrakium, Viridium, Keldeo", "Boréas, Fulguris, Démétéros", "Regirock, Regice, Registeel, Regigigas",
        "Créhelf, Créfollet, Créfadet", "Heatran", "Autres Pokémon sauvages",
    ];

    /// <summary>
    /// Reads the battle music table for the game of the project, or returns null if the game is unsupported or the
    /// table is not found.
    /// </summary>
    public static BattleMusicTable? Load(RomProject p)
    {
        return p.Game.Family switch
        {
            GameFamily.DiamondPearl => LoadGen4(p, s_diamondRows),
            GameFamily.Platinum => LoadGen4(p, s_platinumRows),
            GameFamily.HeartGoldSoulSilver => LoadGen4(p, s_heartGoldRows),
            GameFamily.BlackWhite => LoadGen5(p, s_blackRows, s_blackWild, 571),
            GameFamily.Black2White2 => LoadGen5(p, s_black2Rows, s_black2Wild, 481),
            _ => null,
        };
    }

    private static BattleMusicTable? LoadGen4(RomProject p, Row[] rows)
    {
        byte[] arm9 = p.GetArm9View();
        int start = FindGen4(arm9, rows.Length);
        if (start < 0)
        {
            return null;
        }

        var names = new ClassLabels(p);
        return new BattleMusicTable(-1, [.. rows.Select((r, i) =>
            new BattleMusicEntry(r.Kind, names.Label(r), start + i * 4 + 2, U16(arm9, start + i * 4 + 2)))]);
    }

    /// <summary>Transitions of the Gym Leaders, the Elite Four and the Champion: 12 to 24, one per row (rows 0 to
    /// 12).</summary>
    private static int FindGen4(ReadOnlySpan<byte> arm9, int count)
    {
        int found = -1;
        for (int o = 0; o + count * 4 <= arm9.Length; o += 2)
        {
            if (arm9[o] != 12 || arm9[o + 1] != 0)
            {
                continue;
            }

            bool isValid = true;
            for (int i = 0; i < count && isValid; i++)
            {
                isValid = (i >= 13 || U16(arm9, o + i * 4) == 12 + i) && U16(arm9, o + i * 4 + 2) is >= SdatInfo.FirstBgm and < 2000;
            }

            if (!isValid)
            {
                continue;
            }

            if (found >= 0)
            {
                return -1; // ambiguous: propose nothing rather than write to the wrong place
            }

            found = o;
        }

        return found;
    }

    /// <summary>
    /// Code that picks a trainer's music: cmp r7,#n / bhs / ldr r1,=table / lsls r2,r7,#1 / ldrh r1,[r1,r2] /
    /// add sp,#12 / strh r1,[r4] / ldr r1,=transitions / ldrb r0,[r1,r0] / str r0,[r5] / pop. -1: wildcard byte.
    /// </summary>
    private static readonly int[] s_gen5Code =
        [-1, 0x2F, -1, 0xD2, -1, 0x49, 0x7A, 0x00, 0x89, 0x5A, 0x03, 0xB0, 0x21, 0x80, -1, 0x49, 0x08, 0x5C, 0x28, 0x60, 0xF0, 0xBD];

    private static BattleMusicTable? LoadGen5(RomProject p, Row[] rows, string[] wild, int speciesBeforeWild)
    {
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

            int code = Find(data, s_gen5Code);
            if (code < 0 || data[code] != rows.Length)
            {
                continue;
            }

            // Constants: table address, transitions address, music of the other trainers.
            int pool = Literal(data, code + 4);
            int table = (int)(U32(data, pool) - entry.RamAddress);
            int others = pool + 8;
            // Wild Pokémon function: its constants end where this function starts (0x20 bytes before the "cmp").
            int wildPool = code - 0x20 - 4 * (wild.Length + 1);
            if (table < 0 || table + rows.Length * 2 > data.Length || others + 4 > data.Length || wildPool < 0
                || U32(data, wildPool) != speciesBeforeWild || !IsMusic(data, others)
                || Enumerable.Range(0, wild.Length).Any(i => !IsMusic(data, wildPool + 4 + i * 4)))
            {
                return null;
            }

            var names = new ClassLabels(p);
            var entries = rows.Select((r, i) => new BattleMusicEntry(r.Kind, names.Label(r), table + i * 2, U16(data, table + i * 2))).ToList();
            entries.Add(new BattleMusicEntry(BattleMusicKind.Trainer, "Autres dresseurs", others, U16(data, others)));
            entries.AddRange(wild.Select((w, i) => new BattleMusicEntry(BattleMusicKind.Wild, w, wildPool + 4 + i * 4, U16(data, wildPool + 4 + i * 4))));
            return new BattleMusicTable((int)entry.Id, entries);
        }

        return null;
    }

    private static bool IsMusic(byte[] data, int o)
    {
        return U32(data, o) is >= SdatInfo.FirstBgm and < 2000;
    }

    /// <summary>Position of the constant read by an "ldr rX,[pc,#n]" (the start of the overlay is 4-byte
    /// aligned).</summary>
    private static int Literal(byte[] data, int instruction)
    {
        return (instruction + 4 & ~3) + data[instruction] * 4;
    }

    private static int Find(byte[] data, int[] pattern)
    {
        for (int o = 0; o + pattern.Length <= data.Length; o += 2)
        {
            int i = 0;
            while (i < pattern.Length && (pattern[i] < 0 || pattern[i] == data[o + i]))
            {
                i++;
            }

            if (i == pattern.Length)
            {
                return o;
            }
        }

        return -1;
    }

    /// <summary>Writes the modified music tracks (the ARM9 or overlay is only touched if it changes).</summary>
    public void Save(RomProject p)
    {
        if (!IsModified)
        {
            return;
        }

        if (Entries.FirstOrDefault(e => e.Music is < SdatInfo.FirstBgm or >= 2000) is { } bad)
        {
            throw new InvalidOperationException($"{bad.Label} : numéro de musique invalide ({bad.Music}).");
        }

        byte[] data;
        if (_overlay < 0)
        {
            p.Rom.DecompressArm9();
            data = p.Rom.Arm9;
        }
        else
        {
            data = (byte[])p.Rom.GetOverlay(_overlay).Clone();
        }

        foreach (BattleMusicEntry e in Entries.Where(e => e.IsModified))
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(e.Offset), (ushort)e.Music);
        }

        if (_overlay >= 0)
        {
            p.Rom.SetOverlay(_overlay, data);
        }

        foreach (BattleMusicEntry e in Entries)
        {
            e.MarkSaved();
        }
    }

    /// <summary>Differences ("Musique de combat" group of the comparison).</summary>
    public static IEnumerable<DiffEntry> Diff(RomProject original, RomProject current)
    {
        if (Load(original) is not { } before || Load(current) is not { } after)
        {
            yield break;
        }

        var sdat = SdatInfo.Load(current);
        string Track(int id)
        {
            return sdat?.Name(id) ?? $"Séquence {id}";
        }

        foreach ((BattleMusicEntry a, BattleMusicEntry b) in before.Entries.Zip(after.Entries))
        {
            if (a.Music != b.Music)
            {
                yield return new DiffEntry(b.Label, [$"{Track(a.Music)} → {Track(b.Music)}"]);
            }
        }
    }

    /// <summary>Label of a class group: class and trainer names, read from the ROM.</summary>
    private sealed class ClassLabels
    {
        private readonly IReadOnlyList<string> _classes;
        private readonly IReadOnlyList<string> _names;
        private readonly ILookup<int, int> _byClass;

        public ClassLabels(RomProject p)
        {
            _classes = p.TrainerClassNames();
            _names = p.TrainerNames().Lines;
            _byClass = p.LoadTrainers().ToLookup(t => (int)t.Class, t => t.Index);
        }

        public string Label(Row row)
        {
            if (row.Label is not null)
            {
                return row.Label;
            }

            IEnumerable<string> parts = row.Classes
                .Select(c => (Class: (_classes.ElementAtOrDefault(c)?.Trim() ?? $"Classe {c}").Replace("₧₦", "PKMN").Replace("⒆⒇", "PKMN"),
                    Names: _byClass[c].Select(t => _names.ElementAtOrDefault(t)?.Trim() ?? "").Where(n => n.Length > 0 && n != "-").Distinct().ToList()))
                .GroupBy(x => x.Class)
                .Select(g =>
                {
                    var names = g.SelectMany(x => x.Names).Distinct().ToList();
                    string text = string.Join(", ", names.Take(11)) + (names.Count > 11 ? "…" : "");
                    return names.Count == 0 ? g.Key : $"{g.Key} {text}";
                });
            return string.Join(" / ", parts);
        }
    }

    private static int U16(ReadOnlySpan<byte> a, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(a[o..]);
    }

    private static uint U32(ReadOnlySpan<byte> a, int o)
    {
        return o >= 0 && o + 4 <= a.Length ? BinaryPrimitives.ReadUInt32LittleEndian(a[o..]) : 0;
    }
}
