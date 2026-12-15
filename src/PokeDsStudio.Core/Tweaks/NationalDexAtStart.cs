using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// National Pokédex as soon as the Pokédex is obtained (Gen 4: DP, Pt, HGSS; Gen 5: BW, B2W2).
/// <para>
/// <b>Gen 4.</b>
/// The script where the professor hands over the Pokédex ("give Pokédex" command, no parameter) is hooked: that command
/// and the next one (at least 6 bytes) are replaced by a jump to a block added at the end of the same file, which
/// runs them, then runs the game command that enables the National Dex (action 1 = enable, like the original script
/// of Professor Oak / Elm after the League) and returns. This enables exactly the two flags that the game
/// enables itself (Pokédex and trainer card), at the moment the player receives the Pokédex — before that, there is no
/// Pokédex to look at.
/// </para>
/// <para>
/// Expected side effects, identical to a normally obtained National Dex: the Pokédex offers the National mode, the
/// scripts that test "National Dex obtained" behave as after the League (Professor Oak event
/// ignored, access to areas reserved for the National Dex such as the Pal Park in DP, some Great Marsh
/// and Trophy Garden encounters in DPPt…).
/// </para>
/// <para>
/// <b>Gen 5.</b> The "National Dex" flag is bit 0 of the status word of the Pokédex save (the Pokédex
/// itself is given by a simple event flag). The whole game reads it through a single ARM9 getter
/// (<c>ldr r0,[r0,#4] ; lsls r0,r0,#31 ; lsrs r0,r0,#31 ; bx lr</c>), placed right after the setter that enables it; it
/// is recognized by this pair. The tweak makes it return 1 (<c>movs r0,#1 ; bx lr</c>, 4 bytes): as soon as the player
/// has a Pokédex, the National mode is available, including on an existing save. Expected side effects,
/// like a normally obtained National Dex: national numbering in the summaries, Pokédex rating by the
/// professor on the National Dex, "National Dex obtained" scripts (command BW 0x1D1, B2W2 0x1C7) as after the League.
/// Nothing is written to the save: disabling the tweak restores the original behavior.
/// </para>
/// </summary>
public static class NationalDexAtStart
{
    /// <summary>Opcodes of a family: give the Pokédex, enable/disable / read the National Dex (u8 action, u16
    /// variable).</summary>
    private sealed record Opcodes(ushort GivePokedex, ushort NationalDex);

    private static Opcodes? OpcodesOf(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => new(0x158, 0x22D),
            GameFamily.HeartGoldSoulSilver => new(0x123, 0x1DD),
            _ => null,
        };
    }

    private const byte ActionEnable = 1;

    /// <summary>Default "result" variable (the one used by the game scripts).</summary>
    private const ushort DefaultVar = 0x800C;

    /// <summary>A location: script file, "give Pokédex" command and hook state.</summary>
    internal sealed record Site(int File, int Offset, int Length, int? Block);

    /// <summary>True if the National Pokédex patch can be applied to this ROM.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Game.Generation == 5 ? FindGen5(p.GetArm9View()) is not null : FindSites(p).Count > 0;
    }

    /// <summary>True if the National Pokédex patch is currently applied.</summary>
    public static bool IsEnabled(RomProject p)
    {
        if (p.Game.Generation == 5)
        {
            return FindGen5(p.GetArm9View()) is { IsPatched: true };
        }

        List<Site> sites = FindSites(p);
        return sites.Count > 0 && sites.All(s => s.Block is not null);
    }

    /// <summary>Enables or disables the National Dex upon obtaining the Pokédex (disabling restores the original code /
    /// scripts).</summary>
    public static void SetEnabled(RomProject p, bool isEnabled)
    {
        if (p.Game.Generation == 5)
        {
            SetEnabledGen5(p, isEnabled);
            return;
        }

        Opcodes? ops = OpcodesOf(p.Game.Family);
        List<Site> sites = FindSites(p);
        if (ops is null || sites.Count == 0)
        {
            throw new NotSupportedException("Pokédex national au départ non pris en charge pour cette ROM (script du Pokédex introuvable).");
        }

        Narc narc = p.GetNarc(GameFile.Scripts);
        bool hasChanged = false;
        ushort var = FindGameVariable(p, ops) ?? DefaultVar;
        // From last to first: removing / placing a hook does not shift the earlier hooks of the same file.
        foreach (Site site in sites.OrderByDescending(s => s.File).ThenByDescending(s => s.Offset))
        {
            if ((site.Block is not null) == isEnabled)
            {
                continue;
            }

            byte[] data = narc[site.File];
            narc[site.File] = isEnabled
                ? ScriptHook.Install(data, site.Offset, site.Length, Added(ops, var), 4)
                : ScriptHook.Remove(data, site.Offset, site.Block!.Value, site.Length, site.Length + AddedLength + ScriptHook.JumpSize);
            hasChanged = true;
        }

        if (hasChanged)
        {
            p.MarkDirty(GameFile.Scripts);
        }
    }

    private const int AddedLength = 5;

    /// <summary>Added code: "enable the National Dex" (opcode, action 1, result variable).</summary>
    private static byte[] Added(Opcodes ops, ushort var)
    {
        byte[] code = new byte[AddedLength];
        BinaryPrimitives.WriteUInt16LittleEndian(code, ops.NationalDex);
        code[2] = ActionEnable;
        BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(3), var);
        return code;
    }

    /// <summary>Variable used by the game when it enables the National Dex itself (so as not to overwrite anything
    /// unexpected).</summary>
    private static ushort? FindGameVariable(RomProject p, Opcodes ops)
    {
        var table = ScriptCommandTable.For(p.Game.Family);
        Narc narc = p.GetNarc(GameFile.Scripts);
        for (int f = 0; f < narc.Count; f++)
        {
            var s = ScriptFile.Parse(narc[f], table);
            foreach (ScriptCommand c in s.Commands)
            {
                if (c.Opcode == ops.NationalDex && c.ParamSizes is [1, 2] && s.ReadParam(c, 0) == ActionEnable)
                {
                    return (ushort)s.ReadParam(c, 1);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Locations: each original "give Pokédex" command (replaceable by a jump), or each jump to an
    /// end-of-file block that starts with this command and contains the National Dex activation (hook already placed).
    /// </summary>
    internal static List<Site> FindSites(RomProject p)
    {
        var result = new List<Site>();
        Opcodes? ops = OpcodesOf(p.Game.Family);
        if (ops is null || !p.Has(GameFile.Scripts))
        {
            return result;
        }

        var table = ScriptCommandTable.For(p.Game.Family);
        Narc narc = p.GetNarc(GameFile.Scripts);
        for (int f = 0; f < narc.Count; f++)
        {
            byte[] data = narc[f];
            var s = ScriptFile.Parse(data, table);
            if (s.IsCodeless)
            {
                continue;
            }
            // Hooks already placed: jump to a recognized end-of-file block.
            var hooks = new List<Site>();
            foreach (ScriptCommand c in s.Commands)
            {
                if (c.Opcode == ScriptHook.JumpOpcode(4) && ScriptHook.JumpTarget(data, c.Offset, 4) is { } block
                    && ReadHook(data, table, c.Offset, block, ops) is { } length)
                {
                    hooks.Add(new Site(f, c.Offset, length, block));
                }
            }

            result.AddRange(hooks);
            int blocksStart = hooks.Count > 0 ? hooks.Min(h => h.Block!.Value) : int.MaxValue;
            // Original commands (excluding added blocks).
            for (int i = 0; i < s.Commands.Count; i++)
            {
                ScriptCommand c = s.Commands[i];
                if (c.Opcode == ops.GivePokedex && c.ParamSizes.Length == 0 && c.Offset < blocksStart
                    && ScriptHook.ReplaceableLength(s, table, i) is { } len)
                {
                    result.Add(new Site(f, c.Offset, len, null));
                }
            }
        }

        return result;
    }

    /// <summary>Length of the copied commands if <paramref name="block"/> is a block placed by this tweak.</summary>
    private static int? ReadHook(byte[] data, ScriptCommandTable table, int site, int block, Opcodes ops)
    {
        if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(block)) != ops.GivePokedex)
        {
            return null;
        }
        // Commands copied up to the National Dex activation, then a return jump right after them, at the end of the
        // file.
        int pos = block;
        while (pos + 2 <= data.Length)
        {
            ushort op = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
            if (op == ops.NationalDex && pos > block)
            {
                break;
            }

            int[]? sizes = table.ParameterSizes(op, data, pos + 2);
            if (sizes is null || table.FlowOf(op).Flow != ScriptFlow.Normal)
            {
                return null;
            }

            pos += 2 + sizes.Sum();
        }

        int length = pos - block;
        int back = pos + AddedLength;
        if (length < ScriptHook.JumpSize || back + ScriptHook.JumpSize > data.Length || data[pos + 2] != ActionEnable)
        {
            return null;
        }

        int target = back + ScriptHook.JumpSize + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(back + 2));
        return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(back)) == ScriptHook.JumpOpcode(4) && target == site + length
            ? length : null;
    }

    // ------------------------------------------------------------------ Gen 5

    /// <summary>
    /// Setter that enables the National Dex (<c>ldr r2,[r0,#4] ; movs r1,#1 ; bics r2,r1 ; movs r1,#1 ; orrs r1,r2 ;
    /// str r1,[r0,#4] ; bx lr</c> + 2 alignment bytes), followed by the getter that reads it.
    /// </summary>
    private const string Gen5Setter = "42 68 01 21 8A 43 01 21 11 43 41 60 70 47 ?? ??";

    /// <summary>Original read: <c>ldr r0,[r0,#4] ; lsls r0,r0,#31 ; lsrs r0,r0,#31 ; bx lr</c>.</summary>
    private static readonly byte[] s_gen5Getter = [0x40, 0x68, 0xC0, 0x07, 0xC0, 0x0F, 0x70, 0x47];

    /// <summary>Tweaked read: <c>movs r0,#1 ; bx lr</c> (the original continuation is no longer executed).</summary>
    private static readonly byte[] s_gen5GetterPatched = [0x01, 0x20, 0x70, 0x47, 0xC0, 0x0F, 0x70, 0x47];

    /// <summary>Gen 5 site: offset of the National Dex read getter in the decompressed ARM9.</summary>
    internal sealed record Gen5Site(int Offset, bool IsPatched);

    internal static Gen5Site? FindGen5(byte[] arm9)
    {
        Gen5Site? found = null;
        foreach (int o in Thumb.FindAll(arm9, Gen5Setter, 4))
        {
            int g = o + 16;
            if (g + s_gen5Getter.Length > arm9.Length)
            {
                continue;
            }

            Span<byte> code = arm9.AsSpan(g, s_gen5Getter.Length);
            bool isOriginal = code.SequenceEqual(s_gen5Getter);
            bool isPatched = code.SequenceEqual(s_gen5GetterPatched);
            if (!isOriginal && !isPatched)
            {
                continue;
            }

            if (found is not null)
            {
                return null; // ambiguous: touch nothing
            }

            found = new Gen5Site(g, isPatched);
        }

        return found;
    }

    private static void SetEnabledGen5(RomProject p, bool isEnabled)
    {
        Gen5Site site = FindGen5(p.GetArm9View())
            ?? throw new NotSupportedException("Pokédex national au départ non pris en charge pour cette ROM (indicateur du national introuvable).");
        if (site.IsPatched == isEnabled)
        {
            return;
        }

        p.Rom.DecompressArm9();
        (isEnabled ? s_gen5GetterPatched : s_gen5Getter).CopyTo(p.Rom.Arm9, site.Offset);
    }
}
