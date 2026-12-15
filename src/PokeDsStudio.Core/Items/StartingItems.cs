using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Tweaks;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Items;

/// <summary>Item present in the bag at the start of a new game.</summary>
public readonly record struct StartingItem(int Item, int Quantity);

/// <summary>
/// Starting items: adds "give item" commands (without a message) to a game script that runs only once
/// at the start. No code tweak; everything is recognized by structure and is removed exactly.
/// <list type="bullet">
/// <item>Gen 4: hook (<see cref="ScriptHook"/>) on the command that gives the starter: 0x96 with the species read just
/// before by 0xDE in DP/Pt, choice screen 0xA7 in HGSS. The new game initialization script is not suitable:
/// it runs before the field memory is created, which "give item" needs (black screen, seen in game).</item>
/// <item>Gen 5: the command that gives the starter (species in a variable, level 5) is
/// replaced by a jump to a block added at the end of the file: items, original command, return.</item>
/// </list>
/// In all games, the items therefore arrive at the same time as the starter.
/// </summary>
public static class StartingItems
{
    /// <summary>Maximum number of starting items, 20.</summary>
    public const int MaxEntries = 20;

    /// <summary>Maximum quantity of one starting item, 999.</summary>
    public const int MaxQuantity = 999;

    private const ushort Gen5Jump = 0x1E;
    private const ushort Gen5GiveItem = 0xB5;
    private const ushort Gen5GivePokemon = 0x10C;
    private const ushort Gen4GetStarter = 0xDE;
    private const ushort Gen4GivePokemon = 0x96;
    private const ushort Gen4ChooseStarter = 0xA7;

    /// <summary>Script "result" variable (ignored here, rewritten before its next read).</summary>
    private const ushort Gen4ResultVar = 0x800C;
    private const int GiveItemSize = 8;
    private const int GivePokemonSize = 10;
    private const int JumpSize = 6;

    /// <summary>Script file concerned (the number does not change when the ROM is modified), -1 if not found.</summary>
    private static readonly ConditionalWeakTable<RomProject, StrongBox<int>> s_files = [];

    /// <summary>Returns true if a script that can give starting items was found.</summary>
    public static bool IsSupported(RomProject p)
    {
        return Locate(p) >= 0;
    }

    /// <summary>Moment when the items arrive in the bag.</summary>
    public const string WhenText = "en même temps que le starter";

    /// <summary>Returns the starting items currently given by the script, or an empty list if none.</summary>
    public static IReadOnlyList<StartingItem> Get(RomProject p)
    {
        return Locate(p) is var f and >= 0 && Read(p, p.GetNarc(GameFile.Scripts)[f]) is { } site ? site.Items : [];
    }

    /// <summary>Replaces the list of starting items (empty = original script).</summary>
    public static void Set(RomProject p, IReadOnlyList<StartingItem> items)
    {
        if (items.Count > MaxEntries)
        {
            throw new ArgumentException($"Au plus {MaxEntries} objets de départ.", nameof(items));
        }

        if (items.Any(i => i.Item is < 1 or >= 0x4000 || i.Quantity is < 1 or > MaxQuantity))
        {
            throw new ArgumentOutOfRangeException(nameof(items), $"Objet inconnu ou quantité hors de 1 à {MaxQuantity}.");
        }

        int file = Locate(p);
        if (file < 0)
        {
            throw new NotSupportedException("Objets de départ non pris en charge pour cette ROM (script de début introuvable).");
        }

        Narc narc = p.GetNarc(GameFile.Scripts);
        Site site = Read(p, narc[file])!;
        if (site.Items.SequenceEqual(items))
        {
            return;
        }

        narc[file] = p.Game.Generation == 4 ? Write4(p, narc[file], site, items) : Write5(narc[file], site, items);
        p.MarkDirty(GameFile.Scripts);
    }

    /// <param name="At">Command that gives the starter (or jump to the block).</param>
    /// <param name="Block">Start of the block added at the end of the file, -1 if it is not placed.</param>
    /// <param name="Items">Items currently given by the block.</param>
    /// <param name="Length">Gen 4: size of the original commands replaced by the jump.</param>
    private sealed record Site(int At, int Block, IReadOnlyList<StartingItem> Items, int Length = 0);

    private static int Locate(RomProject p)
    {
        if (!p.Has(GameFile.Scripts))
        {
            return -1;
        }

        return s_files.GetValue(p, static project =>
        {
            Narc narc = project.GetNarc(GameFile.Scripts);
            int found = -1;
            for (int f = 0; f < narc.Count; f++)
            {
                if (Read(project, narc[f]) is null)
                {
                    continue;
                }

                if (found >= 0)
                {
                    return new StrongBox<int>(-1); // ambiguous: touch nothing
                }

                found = f;
            }

            return new StrongBox<int>(found);
        }).Value;
    }

    private static Site? Read(RomProject p, byte[] data)
    {
        return p.Game.Generation == 4 ? Read4(p, data) : Read5(p, data);
    }

    private static ushort U16(byte[] d, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
    }

    private static void Put(Span<byte> d, params ushort[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(d[(i * 2)..], values[i]);
        }
    }

    // ------------------------------------------------------------------ Gen 4

    private static ushort Gen4GiveItem(RomProject p)
    {
        return p.Game.Family == GameFamily.HeartGoldSoulSilver ? (ushort)0x7D : (ushort)0x7B;
    }

    /// <summary>Does the command at index <paramref name="i"/> give the starter?</summary>
    private static bool IsStarterGift4(RomProject p, ScriptFile s, int i)
    {
        ScriptCommand c = s.Commands[i];
        if (p.Game.Family == GameFamily.HeartGoldSoulSilver)
        {
            return c.Opcode == Gen4ChooseStarter;
        }

        return c.Opcode == Gen4GivePokemon && i > 0 && s.Commands[i - 1] is { Opcode: Gen4GetStarter } get
            && get.Offset + get.Length == c.Offset && s.ReadParam(get, 0) == s.ReadParam(c, 0);
    }

    private static Site? Read4(RomProject p, byte[] d)
    {
        // Avoids decoding files that do not contain the command (also present in the added block).
        bool isHgss = p.Game.Family == GameFamily.HeartGoldSoulSilver;
        if (d.AsSpan().IndexOf(isHgss ? [Gen4ChooseStarter & 0xFF, 0] : (ReadOnlySpan<byte>)[Gen4GetStarter & 0xFF, 0]) < 0)
        {
            return null;
        }

        var table = ScriptCommandTable.For(p.Game.Family);
        var s = ScriptFile.Parse(d, table);
        // Block placed: a jump leads to it; original commands, items, return right after the replaced commands.
        for (int i = 0; i < s.Commands.Count; i++)
        {
            int at = s.Commands[i].Offset;
            if (ScriptHook.JumpTarget(d, at, 4) is { } block && s.Commands[i].Opcode == ScriptHook.JumpOpcode(4)
                && ReadBlock4(p, s, i, at, block) is { } hooked)
            {
                return hooked;
            }
        }

        Site? found = null;
        for (int i = 0; i < s.Commands.Count; i++)
        {
            if (!IsStarterGift4(p, s, i))
            {
                continue;
            }

            if (found is not null || ScriptHook.ReplaceableLength(s, table, i) is not { } length)
            {
                return null;
            }

            found = new Site(s.Commands[i].Offset, -1, [], length);
        }

        return found;
    }

    private static Site? ReadBlock4(RomProject p, ScriptFile s, int jump, int at, int block)
    {
        byte[] d = s.Data;
        var commands = s.Commands.Where(c => c.Offset >= block).OrderBy(c => c.Offset).ToList();
        var items = new List<StartingItem>();
        int length = -1;
        int expected = block;
        for (int i = 0; i < commands.Count && commands[i].Offset == expected; i++)
        {
            ScriptCommand c = commands[i];
            expected += c.Length;
            if (i == 0)
            {
                // First command: the starter one (in DP/Pt, the species read precedes the jump).
                bool isStarter = p.Game.Family == GameFamily.HeartGoldSoulSilver ? c.Opcode == Gen4ChooseStarter
                    : c.Opcode == Gen4GivePokemon && jump > 0 && s.Commands[jump - 1] is { Opcode: Gen4GetStarter } get && s.ReadParam(get, 0) == s.ReadParam(c, 0);
                if (!isStarter)
                {
                    return null;
                }
            }
            else if (c.Opcode == Gen4GiveItem(p) && U16(d, c.Offset + 6) == Gen4ResultVar)
            {
                if (length < 0)
                {
                    length = c.Offset - block;
                }

                items.Add(new StartingItem(U16(d, c.Offset + 2), U16(d, c.Offset + 4)));
            }
            else if (length >= 0)
            {
                return c.Opcode == ScriptHook.JumpOpcode(4) && c.Offset + c.Length + s.ReadParam(c, 0) == at + length
                    ? new Site(at, block, items, length) : null;
            }
        }

        return null;
    }

    private static byte[] Write4(RomProject p, byte[] d, Site site, IReadOnlyList<StartingItem> items)
    {
        if (site.Block >= 0)
        {
            d = ScriptHook.Remove(d, site.At, site.Block, site.Length, site.Length + site.Items.Count * GiveItemSize + ScriptHook.JumpSize);
        }

        if (items.Count == 0)
        {
            return (byte[])d.Clone();
        }

        byte[] added = new byte[items.Count * GiveItemSize];
        for (int i = 0; i < items.Count; i++)
        {
            Put(added.AsSpan(i * GiveItemSize), Gen4GiveItem(p), (ushort)items[i].Item, (ushort)items[i].Quantity, Gen4ResultVar);
        }

        return ScriptHook.Install(d, site.At, site.Length, added, 4);
    }

    // ------------------------------------------------------------------ Gen 5

    /// <summary>"Give a Pokémon": result variable, species in a script variable, form 0, level 5.</summary>
    private static bool IsStarterGift(byte[] d, int o)
    {
        return o >= 0 && o + GivePokemonSize <= d.Length && U16(d, o) == Gen5GivePokemon && U16(d, o + 2) >= 0x8000
            && U16(d, o + 4) >= 0x8000 && U16(d, o + 6) == 0 && U16(d, o + 8) == 5;
    }

    private static Site? Read5(RomProject p, byte[] d)
    {
        int candidate = -1;
        for (int o = 4; o + GivePokemonSize <= d.Length && candidate < 0; o++)
        {
            if (IsStarterGift(d, o))
            {
                candidate = o;
            }
        }

        if (candidate < 0)
        {
            return null;
        }
        // Confirmed by decoding the script (and not by chance in some data).
        var script = ScriptFile.Parse(d, ScriptCommandTable.For(p.Game.Family));
        var gifts = script.Commands.Where(c => c.Opcode == Gen5GivePokemon && IsStarterGift(d, c.Offset)).ToList();
        if (gifts.Count != 1)
        {
            return null;
        }

        int gift = gifts[0].Offset;
        // Block placed: a jump leads to it, the original command there is followed by a return jump at the end of the
        // file.
        ScriptCommand? jump = script.Commands.FirstOrDefault(c => c.Opcode == Gen5Jump && Target(d, c.Offset) is var t && t < gift
            && gift - t <= MaxEntries * GiveItemSize && (gift - t) % GiveItemSize == 0 && Target(d, gift + GivePokemonSize) == c.Offset + GivePokemonSize
            && gift + GivePokemonSize + JumpSize == d.Length);
        if (jump is null)
        {
            return new Site(gift, -1, []);
        }

        int block = Target(d, jump.Offset);
        var items = new List<StartingItem>();
        for (int o = block; o < gift; o += GiveItemSize)
        {
            if (U16(d, o) != Gen5GiveItem)
            {
                return null;
            }

            items.Add(new StartingItem(U16(d, o + 2), U16(d, o + 4)));
        }

        return new Site(jump.Offset, block, items);
    }

    private static int Target(byte[] d, int jump)
    {
        return jump >= 0 && jump + JumpSize <= d.Length && U16(d, jump) == Gen5Jump
            ? jump + JumpSize + BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(jump + 2)) : -1;
    }

    private static void PutJump(Span<byte> d, int at, int target)
    {
        Put(d[at..], Gen5Jump);
        BinaryPrimitives.WriteInt32LittleEndian(d[(at + 2)..], target - (at + JumpSize));
    }

    private static byte[] Write5(byte[] d, Site site, IReadOnlyList<StartingItem> items)
    {
        // Original file: the command goes back to its place, the block is removed.
        byte[] clean;
        if (site.Block >= 0)
        {
            clean = d[..site.Block];
            d.AsSpan(site.Block + site.Items.Count * GiveItemSize, GivePokemonSize).CopyTo(clean.AsSpan(site.At));
        }
        else
        {
            clean = d;
        }

        if (items.Count == 0)
        {
            return (byte[])clean.Clone();
        }

        byte[] result = new byte[clean.Length + items.Count * GiveItemSize + GivePokemonSize + JumpSize];
        clean.CopyTo(result, 0);
        int o = clean.Length;
        ushort resultVar = U16(clean, site.At + 2); // rewritten right after by the original command
        foreach (StartingItem i in items)
        {
            Put(result.AsSpan(o), Gen5GiveItem, (ushort)i.Item, (ushort)i.Quantity, resultVar);
            o += GiveItemSize;
        }

        clean.AsSpan(site.At, GivePokemonSize).CopyTo(result.AsSpan(o));
        PutJump(result, o + GivePokemonSize, site.At + GivePokemonSize);
        result.AsSpan(site.At, GivePokemonSize).Clear();
        PutJump(result, site.At, clean.Length);
        return result;
    }
}
