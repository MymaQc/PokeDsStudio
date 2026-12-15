using PokeDsStudio.Core.Items;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Level caps, Gen 5 (Black/White, Black 2/White 2). Same ITCM block as in Gen 4 (signature, table, original bytes,
/// code), but two different hooks:
/// <list type="bullet">
/// <item>"badges": when each battle is set up, the ARM9 copies the player's badge count into the battle
/// parameters; the call to the function that counts them is hooked to keep a copy in the block
/// (the battle has no simple access to the save);</item>
/// <item>"level": in the experience distribution (battle overlay), the call
/// <c>BPP_GetValue(pokémon, LEVEL)</c> followed by <c>cmp r0,#100; bge</c> returns 100 if the level reaches the
/// cap (the game then skips that Pokémon: no experience, no message); otherwise the gain stored in
/// that Pokémon's record is reduced to the experience missing to reach the cap, before the game
/// reads it for the message and the actual gain.</item>
/// </list>
/// The Rare Candy is not capped in Gen 5 (its code has no access to the badge count).
/// </summary>
public static partial class LevelCaps
{
    /// <summary>Badge count (Gen 5): popcount of the badge byte (profile +4).</summary>
    private const string CountBadges5Pattern = "43 68 00 22 00 2B 06 D0 01 20 19 1C 01 42 00 D0";

    /// <summary>Battle setup: <c>bl BadgeCount; adds r1,r5,#0; adds r1,#off; strb r0,[r1]</c>.</summary>
    private const string SetupBadgesPattern = "?? ?? ?? ?? 29 1C ?? 31 08 70";

    /// <summary>
    /// Experience added to a battle Pokémon (r0 = pokémon, r1 = gain pointer): exits if level ≥ 100, then
    /// compares the experience to the threshold of the next level (<c>ldr r1,=form offset</c> at +0x1A, call
    /// "experience of a species at a level" at +0x26).
    /// </summary>
    private const string AddExpPattern =
        "F8 B5 88 B0 05 1C 14 1C 2A 7E 0E 1C 64 2A 00 D3 ?? E0 A8 68 31 68 52 1C 47 18 ?? 49 07 90 12 04 A8 89 69 5C 12 0C";

    /// <summary>
    /// Experience distribution: <c>bl BattlePokémon; movs r1,#0xF (level); adds r4,r0,#0; bl BPP_GetValue;
    /// cmp r0,#100; bge next</c>, then reading the gain in that Pokémon's record.
    /// </summary>
    private const string DistributionPattern = "?? ?? ?? ?? 0F 21 04 1C ?? ?? ?? ?? 64 28 ?? DA";

    /// <summary>Offsets of the Gen 5 code in the block.</summary>
    private const int BadgeHookOffset = CodeOffset;
    private const int LevelHookOffset = CodeOffset + 0x10;
    private const int BadgeCacheOffset = 6;

    /// <summary>Battle Pokémon: species (u16) at +0xC, experience (u32) at +8; form at an offset read from the
    /// game.</summary>
    internal sealed record Gen5Sites(
        int Count, int ModuleParams, int ArenaLiteral, uint ItcmLo, Installed? Block,
        int Setup, uint CountBadges, int Overlay, uint OverlayBase, int Level, uint GetValue, uint ExpAt, int FormOffset,
        int RecordRegister, int RecordStack)
        : Sites(Count, ModuleParams, ArenaLiteral, ItcmLo, Block);

    private static Gen5Sites? FindGen5(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        uint ram = p.Rom.Header.Arm9RamAddress;
        int mp = p.Rom.FindModuleParamsOffset();
        if (mp < 0)
        {
            return null;
        }
        // TWL SDK autoload list: (address, size, sinit, bss) × n; the first section is the ITCM.
        int list = (int)(U32(arm9, mp) - ram);
        int listEnd = (int)(U32(arm9, mp + 4) - ram);
        int dataStart = (int)(U32(arm9, mp + 8) - ram);
        if (list < 0 || listEnd != arm9.Length || (listEnd - list) % 16 != 0 || listEnd - list < 16 || dataStart < 0 || dataStart > list
            || U32(arm9, list) != ItcmStart || U32(arm9, list + 12) != 0)
        {
            return null;
        }

        int itcmSize = (int)U32(arm9, list + 4);

        // Start of the ITCM arena (TWL SDK): literals 0x0D000000, 0x02400060, ITCM, 0x02FE00C0, 0x02FFF000.
        var pools = new List<int>();
        for (int o = 0; o + 20 <= arm9.Length; o += 4)
        {
            if (U32(arm9, o) == 0x0D000000 && U32(arm9, o + 4) == 0x02400060 && U32(arm9, o + 8) is >= ItcmStart and < ItcmEnd
                && U32(arm9, o + 12) == 0x02FE00C0 && U32(arm9, o + 16) == 0x02FFF000)
            {
                pools.Add(o + 8);
            }
        }

        if (pools.Count != 1)
        {
            return null;
        }

        int arena = pools[0];
        if (ItcmStart + (uint)itcmSize != U32(arm9, arena) || dataStart + itcmSize > list)
        {
            return null;
        }
        // Block already placed: at the end of the data of the ITCM section (its size, in words, is stored at +7).
        Installed? block = null;
        for (int size = 0x40; size <= 0x3FC && size <= itcmSize; size += 4)
        {
            int at = dataStart + itcmSize - size;
            if (U32(arm9, at) != Magic || arm9[at + 7] * 4 != size)
            {
                continue;
            }

            if (arm9[at + 4] != 9 || arm9[at + 5] != Version)
            {
                return null;
            }

            block = new Installed(ItcmStart + (uint)(itcmSize - size), size, at, [.. arm9.AsSpan(at + TableOffset, 9).ToArray().Select(b => (int)b)]);
            break;
        }

        uint stubBadge = block is null ? 0 : block.Address + BadgeHookOffset;
        uint stubLevel = block is null ? 0 : block.Address + LevelHookOffset;

        // Badge counter and battle setup (ARM9).
        List<int> counters = Thumb.FindAll(arm9, CountBadges5Pattern, 4);
        if (counters.Count != 1)
        {
            return null;
        }

        uint countBadges = ram + (uint)counters[0];
        var setups = Thumb.FindAll(arm9, SetupBadgesPattern)
            .Where(o => CallTarget(arm9, ram, o) is { } t && (t == countBadges || (block is not null && t == stubBadge)))
            .ToList();
        if (setups.Count != 1)
        {
            return null;
        }

        int setup = setups[0];

        // Battle overlay: experience addition and distribution.
        (int Id, uint Base, int Level, uint GetValue, uint ExpAt, int Form, int Reg, int Stack)? battle = null;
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

            List<int> adds = Thumb.FindAll(ov, AddExpPattern);
            if (adds.Count == 0)
            {
                continue;
            }

            if (battle is not null || adds.Count != 1)
            {
                return null;
            }

            uint ob = entry.RamAddress;
            int add = adds[0];
            int lit = ((add + 0x1A + 4) & ~3) + ov[add + 0x1A] * 4;
            if (lit + 4 > ov.Length || U32(ov, lit) is not (> 0 and < 0x400) || CallTarget(ov, ob, add + 0x26) is not { } expAt)
            {
                return null;
            }

            int form = (int)U32(ov, lit);

            var sites = new List<(int Site, int Reg, int Stack)>();
            foreach (int o in Thumb.FindAll(ov, DistributionPattern))
            {
                if (Thumb.BlTarget(ov, o) is null || Thumb.BlTarget(ov, o + 8) is null)
                {
                    continue;
                }
                // Reading of the gain right after: "ldr r0,[sp,#x]; ldr r7,[r0]" or "…; ldr r7,[rN]".
                int h0 = Thumb.U16(ov, o + 16);
                int h1 = Thumb.U16(ov, o + 18);
                if ((h0 & 0xFF00) == 0x9800 && h1 == 0x6807)
                {
                    sites.Add((o + 8, -1, (h0 & 0xFF) * 4));
                }
                else if ((h1 & 0xFFC7) == 0x6807 && ((h1 >> 3) & 7) is >= 2 and <= 7 and not 4)
                {
                    sites.Add((o + 8, (h1 >> 3) & 7, -1));
                }
                else if ((h0 & 0xFFC7) == 0x6807 && ((h0 >> 3) & 7) is >= 2 and <= 7 and not 4)
                {
                    sites.Add((o + 8, (h0 >> 3) & 7, -1));
                }
            }

            if (sites.Count != 1)
            {
                return null;
            }

            (int site, int reg, int stack) = sites[0];
            uint target = CallTarget(ov, ob, site)!.Value;
            uint getValue;
            if (block is null)
            {
                getValue = target;
            }
            else if (target == stubLevel)
            {
                getValue = OriginalTarget(arm9, block, 4, ob + (uint)site);
            }
            else
            {
                return null;
            }

            if (stack is > 1020 - 20)
            {
                return null;
            }

            battle = ((int)entry.Id, ob, site, getValue, expAt, form, reg, stack);
        }

        if (battle is not { } bt)
        {
            return null;
        }

        // Consistent state: both calls hooked, or neither.
        bool isSetupPatched = block is not null && CallTarget(arm9, ram, setup) == stubBadge;
        bool isLevelPatched = block is not null && CallTarget(p.Rom.GetOverlay(bt.Id), bt.Base, bt.Level) == stubLevel;
        if (block is not null && (!isSetupPatched || !isLevelPatched || block.Caps.Length != 9))
        {
            return null;
        }

        return new Gen5Sites(9, mp, arena, block?.Address ?? U32(arm9, arena), block,
            setup, countBadges, bt.Id, bt.Base, bt.Level, bt.GetValue, bt.ExpAt, bt.Form, bt.Reg, bt.Stack);
    }

    /// <summary>Target of an original <c>bl</c> kept in the block (original bytes no.
    /// <paramref name="index"/>).</summary>
    private static uint OriginalTarget(byte[] arm9, Installed block, int index, uint siteAddress)
    {
        byte[] bl = arm9.AsSpan(block.DataOffset + OriginalsOffset + index, 4).ToArray();
        return Thumb.BlTarget(bl, 0) is { } t ? siteAddress + (uint)t : 0;
    }

    private static void Install(RomProject p, Gen5Sites s, int[] caps)
    {
        byte[] arm9 = p.Rom.Arm9;
        uint ram = p.Rom.Header.Arm9RamAddress;
        uint address = s.ItcmLo;
        byte[] ovOriginal = p.Rom.GetOverlay(s.Overlay);
        byte[] originals = new byte[12];
        arm9.AsSpan(s.Setup, 4).CopyTo(originals);
        ovOriginal.AsSpan(s.Level, 4).CopyTo(originals.AsSpan(4));
        byte[] block = Emit(s, address, caps, originals);

        // Block added at the end of the data of the ITCM section, which grows accordingly; the ITCM arena moves back.
        int list = (int)(U32(arm9, s.ModuleParams) - ram);
        int dataStart = (int)(U32(arm9, s.ModuleParams + 8) - ram);
        int at = dataStart + (int)(address - ItcmStart);
        byte[] result = new byte[arm9.Length + block.Length];
        arm9.AsSpan(0, at).CopyTo(result);
        block.CopyTo(result, at);
        arm9.AsSpan(at).CopyTo(result.AsSpan(at + block.Length));
        int entry = list + block.Length;
        Write32(result, entry + 4, U32(result, entry + 4) + (uint)block.Length);
        Write32(result, s.ModuleParams, U32(arm9, s.ModuleParams) + (uint)block.Length);
        Write32(result, s.ModuleParams + 4, U32(arm9, s.ModuleParams + 4) + (uint)block.Length);
        Write32(result, s.ArenaLiteral, address + (uint)block.Length);
        WriteBlAbs(result, ram, s.Setup, address + BadgeHookOffset);
        p.Rom.Arm9 = result;

        byte[] ov = (byte[])ovOriginal.Clone();
        WriteBlAbs(ov, s.OverlayBase, s.Level, address + LevelHookOffset);
        p.Rom.SetOverlay(s.Overlay, ov);
    }

    private static void Uninstall(RomProject p, Gen5Sites s, Installed b)
    {
        byte[] arm9 = p.Rom.Arm9;
        byte[] originals = arm9.AsSpan(b.DataOffset + OriginalsOffset, 12).ToArray();

        byte[] ov = (byte[])p.Rom.GetOverlay(s.Overlay).Clone();
        originals.AsSpan(4, 4).CopyTo(ov.AsSpan(s.Level));
        p.Rom.SetOverlay(s.Overlay, ov);

        uint ram = p.Rom.Header.Arm9RamAddress;
        byte[] result = new byte[arm9.Length - b.Size];
        arm9.AsSpan(0, b.DataOffset).CopyTo(result);
        arm9.AsSpan(b.DataOffset + b.Size).CopyTo(result.AsSpan(b.DataOffset));
        int list = (int)(U32(result, s.ModuleParams) - ram) - b.Size;
        Write32(result, list + 4, U32(result, list + 4) - (uint)b.Size);
        Write32(result, s.ModuleParams, U32(arm9, s.ModuleParams) - (uint)b.Size);
        Write32(result, s.ModuleParams + 4, U32(arm9, s.ModuleParams + 4) - (uint)b.Size);
        Write32(result, s.ArenaLiteral, b.Address);
        originals.AsSpan(0, 4).CopyTo(result.AsSpan(s.Setup));
        p.Rom.Arm9 = result;
    }

    private static void Write32(byte[] a, int o, uint v)
    {
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(o), v);
    }

    /// <summary>Complete Gen 5 block, assembled for the ITCM address <paramref name="address"/>.</summary>
    internal static byte[] Emit(Gen5Sites s, uint address, int[] caps, byte[] originals)
    {
        var e = new Asm(address);
        e.Word(Magic);
        // +6: badge count of the last battle; +7: block size in words (filled in at the end).
        e.Byte(s.Count);
        e.Byte(Version);
        e.Byte(0);
        e.Byte(0);
        for (int i = 0; i < TableCapacity; i++)
        {
            e.Byte(i < caps.Length ? caps[i] : 0);
        }

        Check(originals.Length == 12);
        foreach (byte b in originals)
        {
            e.Byte(b);
        }

        Check(e.Pos == BadgeHookOffset);

        // badges(profile) → badge count, kept in the block.
        e.Op(0xB508);                                  // push {r3,lr}
        e.Bl(s.CountBadges);
        e.Op(0x4901);                                  // ldr r1,=block
        e.Op(0x7000 | BadgeCacheOffset << 6 | 1 << 3); // strb r0,[r1,#badges]
        e.Op(0xBD08);                                  // pop {r3,pc}
        Check(e.Pos == BadgeHookOffset + 0xC);
        e.Word(address);                               // .word block
        Check(e.Pos == LevelHookOffset);

        // level(pokémon, LEVEL): caller's r4-r7 preserved, r0/r1 = original arguments.
        e.Op(0xB5F0);                                  // push {r4-r7,lr}
        if (s.RecordStack >= 0)
        {
            e.Op(0x9D00 | (s.RecordStack + 20) / 4);   // ldr r5,[sp,#record] (caller's stack)
        }
        else
        {
            e.Op(0x1C05 | s.RecordRegister << 3);      // adds r5,rN,#0
        }

        e.Op(0x1C04);                                  // adds r4,r0,#0 (pokémon)
        e.Bl(s.GetValue);                              // level
        e.Op(0x1C06);                                  // adds r6,r0,#0
        int ldrBlock = e.Pos;
        e.Op(0);                 // ldr r0,=block
        e.Op(0x7800 | BadgeCacheOffset << 6 | 0 << 3 | 1); // ldrb r1,[r0,#badges]
        e.Op(0x2900 | (s.Count - 1));                  // cmp r1,#max
        e.Op(0xD900);                                  // bls +0
        e.Op(0x2100 | (s.Count - 1));                  // movs r1,#max
        e.Op(0x1840);                                  // adds r0,r0,r1
        e.Op(0x7800 | TableOffset << 6 | 0 << 3 | 7);  // ldrb r7,[r0,#table] (cap)
        e.Op(0x42BE);                                  // cmp r6,r7
        int toCap = e.Pos;
        e.Op(0);                    // bhs cap
        e.Op(0x89A0);                                  // ldrh r0,[r4,#0xC] (species)
        int ldrForm = e.Pos;
        e.Op(0);                  // ldr r1,=form offset
        e.Op(0x5C61);                                  // ldrb r1,[r4,r1]
        e.Op(0x1C3A);                                  // adds r2,r7,#0
        e.Bl(s.ExpAt);                                 // experience at the cap level
        e.Op(0x68A1);                                  // ldr r1,[r4,#8] (current experience)
        e.Op(0x1A40);                                  // subs r0,r0,r1 (remainder)
        e.Op(0xD800);                                  // bhi +0
        e.Op(0x2000);                                  // movs r0,#0
        e.Op(0x6829);                                  // ldr r1,[r5] (gain)
        e.Op(0x4281);                                  // cmp r1,r0
        int toDone = e.Pos;
        e.Op(0);                   // bls end
        e.Op(0x6028);                                  // str r0,[r5] (reduced gain)
        int done = e.Pos;
        e.Op(0x1C30);                                  // end: adds r0,r6,#0 (level)
        e.Op(0xBDF0);                                  // pop {r4-r7,pc}
        int cap = e.Pos;
        e.Op(0x2000 | MaxLevel);                       // cap: movs r0,#100
        e.Op(0xBDF0);                                  // pop {r4-r7,pc}
        while (e.Pos % 4 != 0)
        {
            e.Op(0x46C0);
        }

        int litBlock = e.Pos;
        e.Word(address);
        int litForm = e.Pos;
        e.Word((uint)s.FormOffset);
        e.Patch(toCap, 0xD200 | (cap - (toCap + 4)) / 2);
        e.Patch(toDone, 0xD900 | (done - (toDone + 4)) / 2);
        e.Patch(ldrBlock, 0x4800 | (litBlock - ((ldrBlock + 4) & ~3)) / 4);
        e.Patch(ldrForm, 0x4900 | (litForm - ((ldrForm + 4) & ~3)) / 4);
        byte[] bytes = e.Bytes;
        Check(bytes.Length % 4 == 0 && bytes.Length <= 0x3FC);
        bytes[7] = (byte)(bytes.Length / 4);
        return bytes;
    }
}
