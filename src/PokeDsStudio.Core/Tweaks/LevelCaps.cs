using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Level caps according to the badge count (Gen 4: DP, HGSS; Platinum if the code is recognized; Gen 5: see
/// <c>LevelCaps.Gen5.cs</c>).
/// <para>
/// A Pokémon whose level reaches the cap matching the player's badge count no longer gains experience
/// in battle, and a Pokémon below the cap cannot exceed it (the experience gained is reduced to stop
/// exactly at the cap level). The Rare Candy has no effect on a Pokémon at the cap.
/// HGSS counts the 16 badges (Johto then Kanto): the table has 17 entries (0 to 16 badges), DP/Pt 9 (0 to 8).
/// </para>
/// <para>
/// How it works: a small block of Thumb code is added to the ARM9 as a new "autoload" section copied at
/// startup into the ITCM, right at the start of the free area of the ITCM (the SDK's "ITCM arena", whose start is moved
/// back by the same amount: nothing else can use it). This block contains the "LCAP" signature, the cap table, then:
/// <list type="bullet">
/// <item>"cap": save → player profile → badge count (game functions) → table;</item>
/// <item>"level": replaces the call <c>GetMonData(pkm, LEVEL)</c> followed by <c>cmp r0,#100</c> in the battle
/// experience task and in the Rare Candy test: returns 100 if the level reaches the cap, which makes
/// the game take its own "level 100" path (no experience, no message / "no effect");</item>
/// <item>"experience": replaces <c>ldr r0,[sp,#gain] ; adds r2,r1,r0</c> (current experience + gain): the gain is
/// reduced to the experience missing to reach the cap level (computed by the game's function
/// "experience of a species at a level") and rewritten into the caller's stack (the message shows the reduced
/// gain).</item> </list>
/// All locations are found by pattern (and must be unique); removing the tweak restores exactly
/// the original ARM9 and battle overlay (decompressed content).
/// </para>
/// </summary>
public static partial class LevelCaps
{
    /// <summary>Maximum level: a cap of 100 amounts to no limit.</summary>
    public const int MaxLevel = 100;

    private const uint Magic = 0x5041434C; // "LCAP"
    private const byte Version = 1;
    private const int TableOffset = 8;
    private const int TableCapacity = 20;
    private const int OriginalsOffset = 0x1C;
    private const int CodeOffset = 0x28;

    private const uint ItcmStart = 0x01FF8000;
    private const uint ItcmEnd = 0x02000000;

    // ------------------------------------------------------------------ Patterns

    /// <summary>Badge count (DP/Pt): popcount of the badge byte (profile +0x1A).</summary>
    private const string CountBadges8Pattern = "83 7E 00 22 00 2B 06 D0 01 20 19 1C 01 42 00 D0 52 1C 5B 08 F9 D1 10 1C 70 47";

    /// <summary>Badge count (HGSS): Johto badges (+0x1A) then Kanto badges (+0x1F).</summary>
    private const string CountBadges16Pattern =
        "18 B4 84 7E 00 23 00 2C 06 D0 01 21 22 1C 0A 42 00 D0 5B 1C 64 08 F9 D1 " +
        "C2 7F 00 2A 06 D0 01 20 11 1C 01 42 00 D0 5B 1C 52 08 F9 D1 18 1C 18 BC 70 47";

    /// <summary>Player profile: <c>push {r3,lr}; movs r1,#1; bl SaveArray_Get; adds r0,#4; pop {r3,pc}</c>.</summary>
    private const string GetProfilePattern = "08 B5 01 21 ?? ?? ?? ?? 00 1D 08 BD";

    /// <summary>Global save pointer (with assertion), located right before SaveArray_Get.</summary>
    private const string GetSavePattern = "08 B5 ?? 48 00 68 00 28 01 D1 ?? ?? ?? ?? ?? 48 00 68 08 BD";

    /// <summary>Experience of the current level: species (5) and level via GetMonData, then "experience at a
    /// level".</summary>
    private const string BaseExpPattern =
        "38 B5 05 1C 05 21 00 22 ?? ?? ?? ?? 04 1C 28 1C ?? 21 00 22 ?? ?? ?? ?? 01 1C 20 1C ?? ?? ?? ?? 38 BD";

    /// <summary>Battle experience task: <c>adds r0,r6,#0; movs r1,#LEVEL; movs r2,#0; bl GetMonData; cmp
    /// r0,#100</c>.</summary>
    private const string BattleLevelPattern = "30 1C ?? 21 00 22 ?? ?? ?? ?? 64 28";

    /// <summary>
    /// Experience task: current experience (GetMonData 8), bar (experience of the current level), then
    /// <c>ldr r1,[sp,#exp]; ldr r0,[sp,#gain]; adds r2,r1,r0; str r2,[sp,#exp]</c> (the 4 bytes at +0x1A are replaced).
    /// </summary>
    private const string BattleExpPattern =
        "30 1C 08 21 00 22 ?? ?? ?? ?? ?? 90 30 1C ?? ?? ?? ?? ?? 99 08 1A E0 63 ?? 99 ?? ?? ?? ?? ?? 92";

    /// <summary>Rare Candy: "level up" parameter (0x19) then <c>GetMonData(LEVEL) &lt; 100</c>.</summary>
    private const string RareCandyPattern = "?? 1C 19 21 ?? ?? ?? ?? 00 28 ?? D0 ?? 1C ?? 21 00 22 ?? ?? ?? ?? 64 28 ?? D2";

    // ------------------------------------------------------------------ Sites

    /// <summary>Installed block: autoload section (ITCM address, size) and position of its data in the ARM9.</summary>
    internal sealed record Installed(uint Address, int Size, int DataOffset, int[] Caps);

    /// <summary>Locations common to both generations: table, autoload list, ITCM arena, placed block.</summary>
    internal abstract record Sites(int Count, int ModuleParams, int ArenaLiteral, uint ItcmLo, Installed? Block);

    internal sealed record Gen4Sites(
        int Count, int LevelId, int ModuleParams, int ArenaLiteral, uint ItcmLo,
        int Overlay, uint OverlayBase, int BattleLevel, int BattleExp, int GainOffset, int? RareCandy,
        uint GetMonData, uint ExpAt, uint GetSave, uint GetProfile, uint CountBadges, Installed? Block)
        : Sites(Count, ModuleParams, ArenaLiteral, ItcmLo, Block);

    /// <summary>True if the level cap code was recognized in this ROM.</summary>
    public static bool IsSupported(RomProject p)
    {
        return Find(p) is not null;
    }

    /// <summary>Number of caps (0 badges … all badges): 9, or 17 for HGSS.</summary>
    public static int CapCount(RomProject p)
    {
        return Find(p)?.Count ?? (p.Game.Family == GameFamily.HeartGoldSoulSilver ? 17 : 9);
    }

    /// <summary>Current caps (index = badge count), or null if the tweak is not applied.</summary>
    public static int[]? GetCaps(RomProject p)
    {
        return Find(p)?.Block?.Caps;
    }

    /// <summary>Applies (or updates) the caps; null removes the tweak and restores the original bytes.</summary>
    public static void SetCaps(RomProject p, int[]? caps)
    {
        Sites s = Find(p) ?? throw new NotSupportedException("Plafonds de niveau non pris en charge pour cette ROM (code d'expérience introuvable).");
        if (caps is not null)
        {
            if (caps.Length != s.Count)
            {
                throw new ArgumentException($"{s.Count} plafonds attendus (0 à {s.Count - 1} badges).", nameof(caps));
            }

            if (caps.Any(c => c is < 1 or > MaxLevel))
            {
                throw new ArgumentOutOfRangeException(nameof(caps), "Chaque plafond doit être compris entre 1 et 100.");
            }
        }

        if (s.Block is { } b && caps is not null)
        {
            if (b.Caps.SequenceEqual(caps))
            {
                return;
            }
            // Table update only.
            p.Rom.DecompressArm9();
            for (int i = 0; i < s.Count; i++)
            {
                p.Rom.Arm9[b.DataOffset + TableOffset + i] = (byte)caps[i];
            }

            return;
        }

        if (s.Block is null && caps is null)
        {
            return;
        }

        p.Rom.DecompressArm9();
        switch (s)
        {
            case Gen4Sites g4 when caps is not null:
            {
                Install(p, g4, caps);
                break;
            }
            case Gen4Sites g4:
            {
                Uninstall(p, g4, g4.Block!);
                break;
            }
            case Gen5Sites g5 when caps is not null:
            {
                Install(p, g5, caps);
                break;
            }
            case Gen5Sites g5:
            {
                Uninstall(p, g5, g5.Block!);
                break;
            }
        }
    }

    // ------------------------------------------------------------------ Default values

    /// <summary>
    /// Suggested caps: level of the strongest Pokémon of the next Gym Leader (then Elite Four / Champion), read from
    /// the ROM's trainers (so it follows level changes), always increasing; fixed values otherwise.
    /// </summary>
    public static int[] DefaultCaps(RomProject p)
    {
        int count = CapCount(p);
        (int[][] groups, int[] fallback) = DefaultsOf(p.Game.Family, count);
        int[] caps;
        try
        {
            List<Trainer> trainers = p.LoadTrainers();
            if (groups.Length != count)
            {
                throw new InvalidOperationException();
            }

            caps = groups.Select((g, i) =>
            {
                int best = g.Where(t => t < trainers.Count).SelectMany(t => trainers[t].Team).Select(m => m.Level).DefaultIfEmpty(0).Max();
                return best > 0 ? best : fallback[i];
            }).ToArray();
        }
        catch (Exception)
        {
            caps = (int[])fallback.Clone();
        }

        for (int i = 0; i < caps.Length; i++)
        {
            caps[i] = Math.Clamp(i > 0 ? Math.Max(caps[i], caps[i - 1]) : caps[i], 1, MaxLevel);
        }

        return caps;
    }

    /// <summary>Trainers (indexes) of each tier and fixed fallback values (original US/EU games).</summary>
    internal static (int[][] Groups, int[] Fallback) DefaultsOf(GameFamily family, int count)
    {
        switch (family)
        {
            case GameFamily.DiamondPearl:
            {
                // Roark, Gardenia, Maylene, Crasher Wake, Fantina, Byron, Candice, Volkner, then Elite Four + Cynthia.
                return ([[246], [315], [317], [316], [318], [250], [319], [320], [261, 262, 263, 264, 267]],
                    [14, 22, 30, 30, 36, 39, 42, 49, 66]);
            }
            case GameFamily.Platinum:
            {
                // Roark, Gardenia, Fantina, Maylene, Crasher Wake, Byron, Candice, Volkner, then Elite Four + Cynthia.
                return ([[246], [315], [318], [317], [316], [250], [319], [320], [261, 262, 263, 264, 267]],
                    [14, 22, 26, 32, 37, 41, 44, 50, 62]);
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                // Johto (usual order), then at 8 badges Elite Four + Lance and the first Kanto Gym, the following
                // Kanto Gyms (free order: by increasing level), finally Red (16 badges).
                int[][] johto = [[20], [21], [30], [31], [34], [33], [32], [35]];
                int[][] league = [[245, 246, 247, 418, 244, 257]];
                int[][] kanto = [[255], [253], [254], [258], [256], [259], [261]];
                int[][] red = [[260]];
                return ([.. johto, .. league, .. kanto, .. red],
                    [13, 17, 19, 25, 31, 35, 35, 41, 50, 53, 54, 54, 55, 56, 59, 60, 88]);
            }
            case GameFamily.BlackWhite:
            {
                // Cilan/Chili/Cress, Lenora, Burgh, Elesa, Clay, Skyla, Brycen, Iris/Drayden, then Elite Four + N +
                // Ghetsis.
                return ([[11, 12, 13], [21], [22], [23], [24], [25], [131], [132, 133], [228, 229, 230, 231, 586, 587, 232]],
                    [14, 20, 23, 27, 31, 35, 39, 43, 54]);
            }
            case GameFamily.Black2White2:
            {
                // Cheren, Roxie, Burgh, Elesa, Clay, Skyla, Drayden, Marlon, then Elite Four + Iris.
                return ([[156], [157], [154], [153], [158], [155], [159], [160], [38, 39, 40, 41, 341]],
                    [13, 18, 24, 30, 33, 39, 48, 51, 59]);
            }
            default:
            {
                int[] fixedCaps = count == 9 ? [14, 22, 26, 32, 37, 41, 44, 50, 62] : [.. Enumerable.Range(0, count).Select(i => Math.Min(MaxLevel, 12 + 6 * i))];
                return ([.. Enumerable.Range(0, count).Select(_ => Array.Empty<int>())], fixedCaps);
            }
        }
    }

    // ------------------------------------------------------------------ Search

    internal static Sites? Find(RomProject p)
    {
        try
        {
            return p.Game.Generation switch
            {
                4 => FindGen4(p),
                5 => FindGen5(p),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static uint U32(byte[] a, int o)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(o));
    }

    private static Gen4Sites? FindGen4(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        uint ram = p.Rom.Header.Arm9RamAddress;
        int mp = p.Rom.FindModuleParamsOffset();
        if (mp < 0)
        {
            return null;
        }

        if (Autoload(arm9, ram, mp) is not { } al)
        {
            return null;
        }

        // Start of the ITCM arena in OS_GetInitArenaLo: literals (main, extended, 0x023E0000, ITCM, DTCM, shared,
        // WRAM).
        var pools = new List<int>();
        for (int o = 0; o + 28 <= arm9.Length; o += 4)
        {
            if (U32(arm9, o + 20) == 0x027FF000 && U32(arm9, o + 24) == 0x037F8000 && U32(arm9, o + 8) == 0x023E0000
                && U32(arm9, o + 12) is >= ItcmStart and < ItcmEnd && U32(arm9, o + 16) is >= 0x027E0000 and < 0x02800000)
            {
                pools.Add(o + 12);
            }
        }

        if (pools.Count != 1)
        {
            return null;
        }

        int arena = pools[0];
        uint itcmLo = U32(arm9, arena);

        if (!TryReadBlock(arm9, al, itcmLo, out Installed? block))
        {
            return null;
        }

        // ARM9 functions.
        List<int> count8 = Thumb.FindAll(arm9, CountBadges8Pattern, 4);
        List<int> count16 = Thumb.FindAll(arm9, CountBadges16Pattern, 4);
        if (count8.Count + count16.Count != 1)
        {
            return null;
        }

        int capCount = count16.Count == 1 ? 17 : 9;
        uint countBadges = ram + (uint)(count16.Count == 1 ? count16[0] : count8[0]);

        (uint Profile, uint Save)? profile = null;
        foreach (int o in Thumb.FindAll(arm9, GetProfilePattern, 4))
        {
            if (Thumb.BlTarget(arm9, o + 4) is not { } arrayGet || !Thumb.Matches(arm9, arrayGet - 0x18, GetSavePattern))
            {
                continue;
            }

            if (profile is not null)
            {
                return null;
            }

            profile = (ram + (uint)o, ram + (uint)(arrayGet - 0x18));
        }

        if (profile is not { } pr)
        {
            return null;
        }

        List<int> baseExp = Thumb.FindAll(arm9, BaseExpPattern, 4);
        if (baseExp.Count != 1)
        {
            return null;
        }

        int be = baseExp[0];
        if (Thumb.BlTarget(arm9, be + 8) is not { } gmd || Thumb.BlTarget(arm9, be + 20) != gmd || Thumb.BlTarget(arm9, be + 28) is not { } expAt)
        {
            return null;
        }

        int levelId = arm9[be + 16];
        uint getMonData = ram + (uint)gmd;
        uint baseExpAddr = ram + (uint)be;

        // Addresses of the added code (if placed): the tweaked calls lead there.
        uint stubLevel = block is null ? 0 : block.Address + (uint)StubLevelOffset(capCount);
        uint stubExp = block is null ? 0 : block.Address + (uint)StubExpOffset(capCount);

        // Rare Candy (ARM9), optional.
        int? rareCandy = null;
        var candies = Thumb.FindAll(arm9, RareCandyPattern)
            .Where(o => arm9[o + 14] == levelId && CallTarget(arm9, ram, o + 18) is { } t && (t == getMonData || (block is not null && t == stubLevel)))
            .ToList();
        if (candies.Count == 1)
        {
            rareCandy = candies[0];
        }

        // Battle overlay: experience task (the two sites, in this order, less than 0x200 bytes apart).
        (int Id, uint Base, int Level, int Exp, int Gain)? battle = null;
        foreach (OverlayEntry entry in p.Rom.Arm9Overlays)
        {
            if (entry.RamSize < 0x10000)
            {
                continue;
            }

            byte[] ov;
            try
            {
                ov = p.Rom.GetOverlay((int)entry.Id);
            }
            catch (Exception)
            {
                continue;
            }

            uint ob = entry.RamAddress;
            var exps = Thumb.FindAll(ov, BattleExpPattern)
                .Where(o => ov[o + 10] == ov[o + 18] && ov[o + 18] == ov[o + 24] && ov[o + 24] == ov[o + 30]
                    && CallTarget(ov, ob, o + 6) == getMonData && CallTarget(ov, ob, o + 14) == baseExpAddr)
                .ToList();
            if (exps.Count == 0)
            {
                continue;
            }

            if (battle is not null || exps.Count != 1)
            {
                return null;
            }

            var levels = Thumb.FindAll(ov, BattleLevelPattern)
                .Where(o => o < exps[0] && exps[0] - o <= 0x200 && ov[o + 2] == levelId
                    && CallTarget(ov, ob, o + 6) is { } t && (t == getMonData || (block is not null && t == stubLevel)))
                .ToList();
            if (levels.Count != 1)
            {
                return null;
            }

            int site = exps[0] + 0x1A;
            int gain;
            if (ov[site + 1] == 0x98 && Thumb.U16(ov, site + 2) == 0x180A)
            {
                gain = ov[site] * 4; // original ldr r0,[sp,#gain]
            }
            else if (block is not null && CallTarget(ov, ob, site) == stubExp)
            {
                gain = ReadGainOffset(arm9, block, capCount);
            }
            else
            {
                return null;
            }

            battle = ((int)entry.Id, ob, levels[0], exps[0], gain);
        }

        if (battle is not { } bt)
        {
            return null;
        }

        // Consistent state: everything placed or nothing.
        bool isLevelPatched = block is not null && CallTarget(p.Rom.GetOverlay(bt.Id), bt.Base, bt.Level + 6) == stubLevel;
        bool isExpPatched = block is not null && CallTarget(p.Rom.GetOverlay(bt.Id), bt.Base, bt.Exp + 0x1A) == stubExp;
        bool isCandyPatched = block is not null && rareCandy is { } rc && CallTarget(arm9, ram, rc + 18) == stubLevel;
        if (block is not null && (!isLevelPatched || !isExpPatched || (rareCandy is not null) != isCandyPatched || block.Caps.Length != capCount))
        {
            return null;
        }

        if (block is null && (isLevelPatched || isExpPatched))
        {
            return null;
        }

        return new Gen4Sites(capCount, levelId, mp, arena, block?.Address ?? itcmLo,
            bt.Id, bt.Base, bt.Level, bt.Exp, bt.Gain, rareCandy,
            getMonData, ram + (uint)expAt, pr.Save, pr.Profile, countBadges, block);
    }

    /// <summary>Address targeted by a <c>bl</c> (null if it is not one).</summary>
    private static uint? CallTarget(byte[] data, uint baseAddr, int o)
    {
        return Thumb.BlTarget(data, o) is { } t ? (uint)(baseAddr + t) : null;
    }

    /// <summary>Offset of the gain in the caller's stack, read back from the placed code (<c>ldr
    /// r5,[sp,#gain+16]</c>).</summary>
    private static int ReadGainOffset(byte[] arm9, Installed block, int count)
    {
        int op = Thumb.U16(arm9, block.DataOffset + StubExpOffset(count) + 4);
        return (op & 0xFF00) == 0x9D00 ? (op & 0xFF) * 4 - 16 : -1;
    }

    // ------------------------------------------------------------------ Install / removal

    private static void Install(RomProject p, Gen4Sites s, int[] caps)
    {
        byte[] arm9 = p.Rom.Arm9;
        uint ram = p.Rom.Header.Arm9RamAddress;
        uint address = s.ItcmLo;
        byte[] ovOriginal = p.Rom.GetOverlay(s.Overlay);
        byte[] originals = new byte[12];
        ovOriginal.AsSpan(s.BattleLevel + 6, 4).CopyTo(originals);
        ovOriginal.AsSpan(s.BattleExp + 0x1A, 4).CopyTo(originals.AsSpan(4));
        if (s.RareCandy is { } candy)
        {
            arm9.AsSpan(candy + 18, 4).CopyTo(originals.AsSpan(8));
        }

        byte[] block = Emit(s, address, caps, originals);

        byte[] result = InsertBlock(arm9, ram, s, address, block);

        // Hooked calls.
        uint stubLevel = address + (uint)StubLevelOffset(s.Count);
        uint stubExp = address + (uint)StubExpOffset(s.Count);
        if (s.RareCandy is { } rc)
        {
            WriteBlAbs(result, ram, rc + 18, stubLevel);
        }

        p.Rom.Arm9 = result;

        byte[] ov = (byte[])p.Rom.GetOverlay(s.Overlay).Clone();
        WriteBlAbs(ov, s.OverlayBase, s.BattleLevel + 6, stubLevel);
        WriteBlAbs(ov, s.OverlayBase, s.BattleExp + 0x1A, stubExp);
        p.Rom.SetOverlay(s.Overlay, ov);
    }

    private static void Uninstall(RomProject p, Gen4Sites s, Installed b)
    {
        byte[] arm9 = p.Rom.Arm9;
        uint ram = p.Rom.Header.Arm9RamAddress;
        // Original bytes of the three sites, kept in the block.
        byte[] originals = arm9.AsSpan(b.DataOffset + OriginalsOffset, 12).ToArray();

        byte[] ov = (byte[])p.Rom.GetOverlay(s.Overlay).Clone();
        originals.AsSpan(0, 4).CopyTo(ov.AsSpan(s.BattleLevel + 6));
        originals.AsSpan(4, 4).CopyTo(ov.AsSpan(s.BattleExp + 0x1A));
        p.Rom.SetOverlay(s.Overlay, ov);

        byte[] result = RemoveBlock(arm9, s, b);
        if (s.RareCandy is { } rc)
        {
            originals.AsSpan(8, 4).CopyTo(result.AsSpan(rc + 18));
        }

        p.Rom.Arm9 = result;
    }

    /// <summary>Autoload list: (address, size, bss) × n at the end of the ARM9, consecutive data starting at
    /// dataStart.</summary>
    internal readonly record struct AutoloadInfo(int List, int ListEnd, int DataStart);

    private static AutoloadInfo? Autoload(byte[] arm9, uint ram, int mp)
    {
        int list = (int)(U32(arm9, mp) - ram);
        int listEnd = (int)(U32(arm9, mp + 4) - ram);
        int dataStart = (int)(U32(arm9, mp + 8) - ram);
        if (list < 0 || listEnd != arm9.Length || (listEnd - list) % 12 != 0 || listEnd - list < 12 || dataStart < 0 || dataStart > list)
        {
            return null;
        }

        return new AutoloadInfo(list, listEnd, dataStart);
    }

    /// <summary>
    /// Block already placed: last autoload section in the ITCM, signed, ending exactly at the start of the ITCM arena.
    /// False if a signed block is inconsistent (unknown ROM: touch nothing).
    /// </summary>
    private static bool TryReadBlock(byte[] arm9, AutoloadInfo al, uint itcmLo, out Installed? block)
    {
        block = null;
        int lastEntry = al.ListEnd - 12;
        uint lastAddr = U32(arm9, lastEntry);
        int lastSize = (int)U32(arm9, lastEntry + 4);
        int lastData = al.List - lastSize;
        if (lastAddr is >= ItcmStart and < ItcmEnd && U32(arm9, lastEntry + 8) == 0 && lastSize >= CodeOffset && lastData >= al.DataStart
            && U32(arm9, lastData) == Magic && lastAddr + (uint)lastSize == itcmLo)
        {
            int count = arm9[lastData + 4];
            if (count is < 1 or > TableCapacity || arm9[lastData + 5] != Version)
            {
                return false;
            }

            block = new Installed(lastAddr, lastSize, lastData, [.. arm9.AsSpan(lastData + TableOffset, count).ToArray().Select(b => (int)b)]);
        }

        return true;
    }

    /// <summary>ARM9 with the block inserted right before the autoload list, one more entry and the ITCM arena moved
    /// back.</summary>
    private static byte[] InsertBlock(byte[] arm9, uint ram, Sites s, uint address, byte[] block)
    {
        int list = (int)(U32(arm9, s.ModuleParams) - ram);
        byte[] result = new byte[arm9.Length + block.Length + 12];
        arm9.AsSpan(0, list).CopyTo(result);
        block.CopyTo(result, list);
        arm9.AsSpan(list).CopyTo(result.AsSpan(list + block.Length));
        int entry = arm9.Length + block.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(entry), address);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(entry + 4), (uint)block.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(entry + 8), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(s.ModuleParams), U32(arm9, s.ModuleParams) + (uint)block.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(s.ModuleParams + 4), U32(arm9, s.ModuleParams + 4) + (uint)block.Length + 12);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(s.ArenaLiteral), address + (uint)block.Length);
        return result;
    }

    /// <summary>ARM9 without the block (exact inverse of <see cref="InsertBlock"/>).</summary>
    private static byte[] RemoveBlock(byte[] arm9, Sites s, Installed b)
    {
        byte[] result = new byte[arm9.Length - b.Size - 12];
        arm9.AsSpan(0, b.DataOffset).CopyTo(result);
        arm9.AsSpan(b.DataOffset + b.Size, arm9.Length - 12 - (b.DataOffset + b.Size)).CopyTo(result.AsSpan(b.DataOffset));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(s.ModuleParams), U32(arm9, s.ModuleParams) - (uint)b.Size);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(s.ModuleParams + 4), U32(arm9, s.ModuleParams + 4) - (uint)b.Size - 12);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(s.ArenaLiteral), b.Address);
        return result;
    }

    private static void WriteBlAbs(byte[] data, uint baseAddr, int at, uint target)
    {
        (int h1, int h2) = Thumb.EncodeBl((int)(baseAddr + (uint)at), (int)target);
        Thumb.W16(data, at, h1);
        Thumb.W16(data, at + 2, h2);
    }

    // ------------------------------------------------------------------ Added code

    /// <summary>Size of the "cap" subroutine (literal included).</summary>
    private const int CapLevelSize = 0x20;
    private const int StubLevelSize = 0x16;

    private static int StubLevelOffset(int count)
    {
        return CodeOffset + CapLevelSize;
    }

    private static int StubExpOffset(int count)
    {
        return StubLevelOffset(count) + StubLevelSize;
    }

    /// <summary>
    /// Complete block (header, table, original bytes, code), assembled for the ITCM address <paramref name="address"/>.
    /// </summary>
    internal static byte[] Emit(Gen4Sites s, uint address, int[] caps, byte[] originals)
    {
        var e = new Asm(address);
        e.Word(Magic);
        e.Byte(s.Count);
        e.Byte(Version);
        e.Byte(0);
        e.Byte(0);
        for (int i = 0; i < TableCapacity; i++)
        {
            e.Byte(i < caps.Length ? caps[i] : 0);
        }
        // Original bytes: level call (battle), "ldr r0,[sp,#gain]; adds r2,r1,r0", level call (Rare Candy).
        Check(originals.Length == 12);
        foreach (byte b in originals)
        {
            e.Byte(b);
        }

        Check(e.Pos == CodeOffset);

        // cap() → r0 = cap for the current badge count (r1-r3 clobbered).
        int capLevel = e.Pos;
        e.Op(0xB508);                                  // push {r3,lr}
        e.Bl(s.GetSave);                               // save
        e.Bl(s.GetProfile);                            // player profile
        e.Bl(s.CountBadges);                           // badge count
        e.Op(0x2800 | (s.Count - 1));                  // cmp r0,#max
        e.Op(0xD900);                                  // bls +0
        e.Op(0x2000 | (s.Count - 1));                  // movs r0,#max
        e.Op(0x4901);                                  // ldr r1,=table
        e.Op(0x5C08);                                  // ldrb r0,[r1,r0]
        e.Op(0xBD08);                                  // pop {r3,pc}
        e.Op(0x46C0);                                  // nop (alignment)
        e.Word(address + TableOffset);                 // .word table
        Check(e.Pos - capLevel == CapLevelSize && (capLevel + 0x14 + 4 & ~3) + 4 == capLevel + 0x1C);

        // level(pkm, LEVEL, 0) → level, or 100 if it reaches the cap (the game then ignores the Pokémon).
        int stubLevel = e.Pos;
        Check(stubLevel == StubLevelOffset(s.Count));
        e.Op(0xB510);                                  // push {r4,lr}
        e.Bl(s.GetMonData);                            // level
        e.Op(0x1C04);                                  // adds r4,r0,#0
        e.Bl(address + (uint)capLevel);                // cap
        e.Op(0x4284);                                  // cmp r4,r0
        e.Op(0xD300);                                  // blo +0
        e.Op(0x2400 | MaxLevel);                       // movs r4,#100
        e.Op(0x1C20);                                  // adds r0,r4,#0
        e.Op(0xBD10);                                  // pop {r4,pc}
        Check(e.Pos - stubLevel == StubLevelSize);

        // experience: r1 = current experience, r6 = Pokémon, [sp+gain] = gain (caller's stack).
        // Output: r2 = experience + reduced gain, reduced gain written back. r4-r7 preserved.
        int stubExp = e.Pos;
        int gain = s.GainOffset + 16;
        if (gain > 1020 || gain % 4 != 0)
        {
            throw new InvalidOperationException("Décalage du gain hors de portée.");
        }

        e.Op(0xB5B0);                                  // push {r4,r5,r7,lr}
        e.Op(0x1C0C);                                  // adds r4,r1,#0 (current experience)
        e.Op(0x9D00 | gain / 4);                       // ldr r5,[sp,#gain]
        e.Bl(address + (uint)capLevel);                // cap
        e.Op(0x2800 | MaxLevel);                       // cmp r0,#100
        int toDone1 = e.Pos;
        e.Op(0);                  // bhs end
        e.Op(0x1C07);                                  // adds r7,r0,#0
        e.Op(0x1C30);                                  // adds r0,r6,#0
        e.Op(0x2105);                                  // movs r1,#5 (species)
        e.Op(0x2200);                                  // movs r2,#0
        e.Bl(s.GetMonData);                            // species
        e.Op(0x1C39);                                  // adds r1,r7,#0
        e.Bl(s.ExpAt);                                 // experience at the cap level
        e.Op(0x1B00);                                  // subs r0,r0,r4 (remainder)
        e.Op(0xDC00);                                  // bgt +0
        e.Op(0x2000);                                  // movs r0,#0
        e.Op(0x4285);                                  // cmp r5,r0
        int toDone2 = e.Pos;
        e.Op(0);                  // bls end
        e.Op(0x1C05);                                  // adds r5,r0,#0
        e.Op(0x9500 | gain / 4);                       // str r5,[sp,#gain]
        int done = e.Pos;
        e.Op(0x1962);                                  // end: adds r2,r4,r5
        e.Op(0xBDB0);                                  // pop {r4,r5,r7,pc}
        e.Patch(toDone1, 0xD200 | (done - (toDone1 + 4)) / 2);
        e.Patch(toDone2, 0xD900 | (done - (toDone2 + 4)) / 2);
        while (e.Pos % 4 != 0)
        {
            e.Op(0x46C0);
        }

        return e.Bytes;
    }

    private static void Check(bool isValid)
    {
        if (!isValid)
        {
            throw new InvalidOperationException("Code des plafonds de niveau incohérent.");
        }
    }

    /// <summary>Minimal assembler: halfwords, words and <c>bl</c> to absolute addresses.</summary>
    internal sealed class Asm(uint address)
    {
        private readonly List<byte> _bytes = [];

        public int Pos
        {
            get
            {
                return _bytes.Count;
            }
        }

        public byte[] Bytes
        {
            get
            {
                return [.. _bytes];
            }
        }

        public void Byte(int v)
        {
            _bytes.Add((byte)v);
        }

        public void Op(int op)
        {
            _bytes.Add((byte)op);
            _bytes.Add((byte)(op >> 8));
        }

        public void Word(uint v)
        {
            Op((int)(v & 0xFFFF));
            Op((int)(v >> 16));
        }

        public void Patch(int at, int op)
        {
            _bytes[at] = (byte)op;
            _bytes[at + 1] = (byte)(op >> 8);
        }

        /// <summary><c>bl</c> to an absolute address.</summary>
        public void Bl(uint target)
        {
            (int h1, int h2) = Thumb.EncodeBl((int)(address + (uint)Pos), (int)target);
            Op(h1);
            Op(h2);
        }
    }
}
