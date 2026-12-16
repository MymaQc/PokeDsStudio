using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Tweaks;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Trainers;

/// <summary>
/// Code tweaks that allow a lone trainer (a single character on the map) to start a double battle,
/// taken from the "Double Battle Mode" of Universal Pokemon Randomizer ZX. Each site is recognized by its code
/// (pattern + expected bytes, a single occurrence): nothing is modified if a single site is missing.
/// <list type="bullet">
/// <item><b>Gen 4</b>: an original "double" trainer (two characters, e.g. Twins) has flag 2; converted
/// trainers get 3. The ARM9 code is modified so that only value 2 is treated as "two characters"
/// (walking up to the player, dialogue boxes), and to keep the intro and music of special trainers.
/// The end-of-battle script (sub_seq no. 4) tests "value = 2" instead of "value &amp; 2".</item>
/// <item><b>Gen 5</b>: battle type 1 and AI bit 0x80 (otherwise the AI may target its own Pokémon). The field
/// overlay is modified so that double-battle trainers spot you even with a single Pokémon and so that the first
/// trainer of a pair uses the dialogue boxes of a lone trainer; the boxes of original pairs are
/// adjusted in the dialogue table (type no. 3/5/6 → 0/2/0x18). In battle, the
/// functions that read a stat and the displayed appearance accept a missing Pokémon (0 HP, therefore fainted): the
/// original ones freeze the game if the player starts a double battle with a single Pokémon, which never happens in
/// the original games.</item>
/// </list>
/// The tweaks are idempotent: an already tweaked ROM is recognized.
/// </summary>
public static class DoubleBattles
{
    /// <summary>Value of the Gen 4 flag for a lone trainer converted to a double battle (2 = original trainer
    /// pair).</summary>
    public const byte Gen4ConvertedFlag = 3;

    /// <summary>Gen 5 AI bit specific to double battles.</summary>
    public const uint Gen5DoubleAiFlag = 0x80;

    /// <summary>A code site (recognized by a single occurrence of its original form; if there is none
    /// but the tweaked form exists, the ROM is considered already tweaked): bytes to write starting at
    /// <paramref name="Offset"/> (-1 = byte kept).</summary>
    private sealed record Edit(int Offset, int[] Bytes)
    {
        public void ApplyTo(byte[] data)
        {
            for (int i = 0; i < Bytes.Length; i++)
            {
                if (Bytes[i] >= 0)
                {
                    data[Offset + i] = (byte)Bytes[i];
                }
            }
        }
    }

    /// <summary>
    /// Prepares the game code. Returns null if everything is ready, or the reason for the failure (nothing has been
    /// modified then). <paramref name="originalDoubles"/>: trainers that are already doubles in the original game (Gen
    /// 5: dialogue boxes). </summary>
    public static string? PrepareCode(RomProject p, IReadOnlySet<int> originalDoubles)
    {
        return p.Game.Generation == 4 ? PrepareGen4(p) : PrepareGen5(p, originalDoubles);
    }

    // ------------------------------------------------------------------ Gen 4

    private static string? PrepareGen4(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        var edits = new List<Edit>();
        string? error = null;

        void Site(string label, string original, string patched, Func<byte[], int, bool> check, int at, int[] bytes)
        {
            if (error is not null)
            {
                return;
            }

            var o = Thumb.FindAll(arm9, original).Where(x => check(arm9, x)).ToList();
            var done = Thumb.FindAll(arm9, patched).Where(x => check(arm9, x)).ToList();
            if (o.Count == 1)
            {
                edits.Add(new Edit(o[0] + at, bytes));
            }
            else if (!(o.Count == 0 && done.Count >= 1))
            {
                error = $"code « {label} » introuvable ({o.Count} occurrences)";
            }
        }

        static bool Any(byte[] data, int offset)
        {
            return true;
        }

        static bool BlAt(byte[] a, int o)
        {
            return Thumb.BlTarget(a, o) is not null;
        }

        // Special intro of doubles: beq → b (special trainers keep their intro and music).
        string intro = p.Game.Family == GameFamily.HeartGoldSoulSilver ? "2C 28 ?? D0" : "02 29 ?? D9";
        Site("introduction des duos", $"{intro} 02 21 21 42 ?? D0", $"{intro} 02 21 21 42 ?? E0", Any, 9, [0xE0]);
        // Reading the flag: return the raw value (0, 2 or 3) instead of 0/1.
        Site("indicateur de duo", "08 B5 09 21 ?? ?? ?? ?? 00 28 01 D0 01 20", "08 B5 09 21 ?? ?? ?? ?? 08 BD 01 D0 01 20",
            (a, o) => BlAt(a, o + 4), 8, [0x08, 0xBD]);
        // Walking of the two characters: only for value 2 (cmp r0,#2 ; beq).
        Site("marche des paires (1)", "16 B0 00 20 F8 BD 14 98 00 28 ?? D1", "16 B0 00 20 F8 BD 14 98 02 28 ?? D0",
            Any, 8, [0x02, -1, -1, 0xD0]);
        Site("marche des paires (2)", "16 B0 01 20 F8 BD 01 28 ?? D1", "16 B0 01 20 F8 BD 02 28 ?? D1",
            (a, o) => BlAt(a, o - 4), 6, [0x02]);
        // Dialogue boxes: nop ; cmp r0,#2 ; beq.
        Site("boîtes de dialogue", "00 04 00 0C 03 D1 00 20 02 21", "C0 46 02 28 03 D0 00 20 02 21",
            (a, o) => BlAt(a, o - 8) && BlAt(a, o - 4), 0, [0xC0, 0x46, 0x02, 0x28, 0x03, 0xD0]);

        // End-of-battle script (battle/skill/sub_seq, file 4, byte 0xD8: 4 → 0).
        string subSeqPath = p.Game.Family == GameFamily.HeartGoldSoulSilver ? "a/0/0/1" : "battle/skill/sub_seq.narc";
        Narc? subSeq = null;
        bool hasSubSeqPatch = false;
        if (error is null)
        {
            if (!p.Rom.FileExists(subSeqPath))
            {
                error = $"fichier {subSeqPath} introuvable";
            }
            else
            {
                subSeq = Narc.Parse(p.Rom.GetFile(subSeqPath));
                const int File = 4;
                const int Offset = 0xD8;
                byte value = subSeq.Count > File && subSeq[File].Length > Offset ? subSeq[File][Offset] : (byte)0xFF;
                if (value == 4)
                {
                    hasSubSeqPatch = true;
                }
                else if (value != 0)
                {
                    error = "script de fin de combat inattendu";
                }
            }
        }

        if (error is not null)
        {
            return error;
        }

        // All tweaks were found: write them.
        p.Rom.DecompressArm9();
        foreach (Edit e in edits)
        {
            e.ApplyTo(p.Rom.Arm9);
        }

        if (hasSubSeqPatch)
        {
            subSeq![4][0xD8] = 0;
            p.Rom.SetFile(subSeqPath, subSeq.ToBytes());
        }

        return null;
    }

    // ------------------------------------------------------------------ Gen 5

    private static string? PrepareGen5(RomProject p, IReadOnlySet<int> originalDoubles)
    {
        bool isB2W2 = p.Game.Family == GameFamily.Black2White2;
        // Field overlay: the one that contains the code of the trainers' dialogue boxes.
        const string TextOriginal = "00 04 00 0C 03 D1 03 20 05 21 06 22";
        const string TextPatched = "00 04 00 0C 03 D1 00 20 02 21 18 22";
        // Battle code: "read a stat" (jump to the common "return 0") and "displayed appearance" (Illusion).
        const string ReadStatOriginal = "10 B5 04 1C ?? ?? ?? ?? 01 1C 15 29 00 D9 ?? E0 48 18 78 44 C0 88";
        const string ReadStatPatched = "10 B5 04 1C ?? ?? ?? ?? 15 28 77 D8 00 2C 75 D0 00 18 78 44 C0 88";
        const string AppearanceOriginal = "42 68 00 2A 05 D0 C1 7E 49 06 C9 0F 01 D0 10 1C 70 47 00 68 70 47 00 00";
        const string AppearancePatched = "00 28 08 D0 C1 7E 49 06 04 D5 42 68 00 2A 01 D0 10 1C 70 47 00 68 70 47";
        const string ReturnZero = "00 20 10 BD";
        int overlay = -1;
        byte[]? ovl = null;
        int battleOverlay = -1;
        byte[]? battle = null;
        bool isBattlePatched = false;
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

            List<int> readStat = Thumb.FindAll(data, ReadStatOriginal);
            List<int> appearance = Thumb.FindAll(data, AppearanceOriginal);
            if (readStat.Count == 1 && appearance.Count == 1 && Thumb.Matches(data, readStat[0] + 0xFC, ReturnZero))
            {
                if (battle is not null)
                {
                    return "overlay de combat ambigu";
                }

                battleOverlay = (int)entry.Id;
                battle = (byte[])data.Clone();
                // cmp r0,#0x15 ; bhi zero ; cmp r4,#0 ; beq zero ; adds r0,r0,r0
                Convert.FromHexString("152877D8002C75D00018").CopyTo(battle, readStat[0] + 8);
                // A missing Pokémon stays "none"; otherwise the same choice as before.
                Convert.FromHexString(AppearancePatched.Replace(" ", "")).CopyTo(battle, appearance[0]);
            }
            else if (Thumb.FindAll(data, ReadStatPatched).Count == 1 && Thumb.FindAll(data, AppearancePatched).Count == 1)
            {
                isBattlePatched = true;
            }

            // The tweaked form already exists once in the original game (the lone trainer case).
            int original = Thumb.FindAll(data, TextOriginal).Count;
            if ((original == 1 || (original == 0 && Thumb.FindAll(data, TextPatched).Count >= 2))
                && Thumb.FindAll(data, "0A 99 06 98 09 04 09 0C").Count == 1)
            {
                if (ovl is not null)
                {
                    return "overlay du terrain ambigu";
                }

                overlay = (int)entry.Id;
                ovl = (byte[])data.Clone();
            }
        }

        if (ovl is null)
        {
            return "overlay du terrain introuvable";
        }

        if (battle is null && !isBattlePatched)
        {
            return "overlay de combat introuvable";
        }

        var ovlEdits = new List<Edit>();
        string? error = null;
        void Site(byte[] data, List<Edit> edits, string label, string original, string patched, int at, int[] bytes)
        {
            if (error is not null)
            {
                return;
            }

            List<int> o = Thumb.FindAll(data, original);
            List<int> done = Thumb.FindAll(data, patched);
            if (o.Count == 1)
            {
                edits.Add(new Edit(o[0] + at, bytes));
            }
            else if (!(o.Count == 0 && done.Count >= 1))
            {
                error = $"code « {label} » introuvable ({o.Count} occurrences)";
            }
        }

        // The 1st trainer of a pair uses the boxes of a lone trainer (types 0, 2, 0x18).
        Site(ovl, ovlEdits, "boîtes de dialogue", TextOriginal, TextPatched, 6, [0x00, 0x20, 0x02, 0x21, 0x18]);
        // No more minimum of 2 Pokémon to be spotted by a double-battle trainer: cmp r?,#2 ; bcc → nop ; nop.
        Site(ovl, ovlEdits, "limite des duos", "01 ?? 17 D1 02 ?? 24 D3", "01 ?? 17 D1 C0 46 C0 46", 4,
            [0xC0, 0x46, 0xC0, 0x46]);
        // If the second trainer does not exist (null pointer), go to the "lone trainer" case.
        // BW: beq -0x5A (D0D1); B2W2: beq -0x6E (D0C7) — checked by the exact bytes that follow.
        string reg = isB2W2 ? "38" : "30";
        byte beq = isB2W2 ? (byte)0xC7 : (byte)0xD1;
        Site(ovl, ovlEdits, "dresseur seul",
            $"0A 99 06 98 09 04 09 0C ?? ?? ?? ?? 08 9B ?? ?? 1B 04 01 1C 07 9A {reg} 1C 1B 0C",
            $"0A 99 06 98 09 04 09 0C ?? ?? ?? ?? 08 9B ?? ?? 00 28 {beq:X2} D0 01 1C 07 9A {reg} 1C",
            16, [0x00, 0x28, beq, 0xD0, 0x01, 0x1C, 0x07, 0x9A, Convert.ToByte(reg, 16), 0x1C]);

        // ARM9: only look at the trainer concerned to choose the dialogue box (bne +0x0A → +0x02).
        byte[] arm9 = p.GetArm9View();
        var armEdits = new List<Edit>();
        Site(arm9, armEdits, "choix de la boîte de dialogue", "60 88 ?? 42 0A D1 A0 88", "60 88 ?? 42 02 D1 A0 88", 4, [0x02]);

        // Table of trainer dialogue boxes (u16 pairs: trainer, box type).
        string textBoxPath = isB2W2 ? "a/0/8/9" : "a/0/9/0";
        Narc? boxes = null;
        if (error is null)
        {
            if (!p.Rom.FileExists(textBoxPath))
            {
                error = $"table des dialogues {textBoxPath} introuvable";
            }
            else
            {
                boxes = Narc.Parse(p.Rom.GetFile(textBoxPath));
                if (boxes.Count != 1 || boxes[0].Length % 4 != 0)
                {
                    error = "table des dialogues des dresseurs inattendue";
                }
            }
        }

        if (error is not null)
        {
            return error;
        }

        foreach (Edit e in ovlEdits)
        {
            e.ApplyTo(ovl);
        }

        if (ovlEdits.Count > 0)
        {
            p.Rom.SetOverlay(overlay, ovl);
        }

        if (battle is not null)
        {
            p.Rom.SetOverlay(battleOverlay, battle);
        }

        if (armEdits.Count > 0)
        {
            p.Rom.DecompressArm9();
            foreach (Edit e in armEdits)
            {
                e.ApplyTo(p.Rom.Arm9);
            }
        }

        byte[] table = boxes![0];
        bool hasChanged = false;
        for (int i = 0; i + 4 <= table.Length; i += 4)
        {
            int trainer = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(i));
            if (!originalDoubles.Contains(trainer))
            {
                continue;
            }

            int box = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(i + 2));
            int? fixedBox = box switch { 3 => 0, 5 => 2, 6 => 0x18, _ => null };
            if (fixedBox is { } f)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(i + 2), (ushort)f);
                hasChanged = true;
            }
        }

        if (hasChanged)
        {
            p.Rom.SetFile(textBoxPath, boxes.ToBytes());
        }

        return null;
    }
}
