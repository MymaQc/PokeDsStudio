using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Graphics;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// Access to the moves, items, TM/HM and shops of a <see cref="RomProject"/>.
/// ARM9 tables are read from a decompressed copy (the ROM is not modified
/// as long as nothing is saved); a write decompresses the ROM's ARM9 once and for all.
/// </summary>
public static class MoveItemExtensions
{
    private sealed class State
    {
        public byte[]? Arm9Source;
        public byte[]? Arm9View;
        public List<ItemIndexEntry>? ItemIndex;
        public readonly Dictionary<int, RgbaImage?> Icons = [];
    }

    private static readonly ConditionalWeakTable<RomProject, State> s_states = new();

    private static State StateOf(RomProject p)
    {
        return s_states.GetOrCreateValue(p);
    }

    // ------------------------------------------------------------------ ARM9

    /// <summary>
    /// Decompressed ARM9, read-only (a copy if the ROM's ARM9 is compressed).
    /// Offsets are identical to those of the ARM9 after <see cref="NdsRom.DecompressArm9"/>.
    /// </summary>
    public static byte[] GetArm9View(this RomProject p)
    {
        State s = StateOf(p);
        if (s.Arm9View is not null && ReferenceEquals(s.Arm9Source, p.Rom.Arm9))
        {
            return s.Arm9View;
        }

        s.Arm9Source = p.Rom.Arm9;
        s.Arm9View = Decompressed(p.Rom);
        return s.Arm9View;
    }

    private static byte[] Decompressed(NdsRom rom)
    {
        byte[] arm9 = rom.Arm9;
        int mp = rom.FindModuleParamsOffset();
        if (mp < 0)
        {
            return arm9;
        }

        uint compEnd = BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(mp + 0x14));
        if (compEnd == 0)
        {
            return arm9;
        }

        int compLen = (int)(compEnd - rom.Header.Arm9RamAddress);
        if (compLen <= 0 || compLen > arm9.Length)
        {
            throw new InvalidDataException("Adresse de fin de compression ARM9 incohérente.");
        }

        byte[] dec = Blz.Decompress(arm9.AsSpan(0, compLen));
        byte[] result = new byte[dec.Length + (arm9.Length - compLen)];
        dec.CopyTo(result, 0);
        arm9.AsSpan(compLen).CopyTo(result.AsSpan(dec.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(mp + 0x14), 0);
        return result;
    }

    /// <summary>Decompresses the ROM's ARM9 (if needed) then applies <paramref name="write"/>.</summary>
    private static void EditArm9(RomProject p, Action<byte[]> write)
    {
        p.Rom.DecompressArm9();
        write(p.Rom.Arm9);
        State s = StateOf(p);
        s.Arm9Source = p.Rom.Arm9;
        s.Arm9View = p.Rom.Arm9;
    }

    // ------------------------------------------------------------------ Moves

    /// <summary>Reads all moves of the ROM project's move NARC.</summary>
    public static List<MoveData> LoadMoves(this RomProject p)
    {
        Narc narc = p.GetNarc(GameFile.Moves);
        return narc.Files.Select((f, i) => MoveData.Read(p.Game.Generation, i, f)).ToList();
    }

    /// <summary>Writes the moves back into the move NARC and marks it modified.</summary>
    public static void SaveMoves(this RomProject p, IEnumerable<MoveData> moves)
    {
        Narc narc = p.GetNarc(GameFile.Moves);
        foreach (MoveData m in moves)
        {
            narc[m.Index] = m.Write();
        }

        p.MarkDirty(GameFile.Moves);
    }

    // ------------------------------------------------------------------ Items

    /// <summary>Data of all items, indexed by data index (not by item number in Gen 4).</summary>
    public static List<ItemData> LoadItemData(this RomProject p)
    {
        Narc narc = p.GetNarc(GameFile.Items);
        return narc.Files.Select((f, i) => ItemData.Read(p.Game.Generation, i, f)).ToList();
    }

    /// <summary>Writes the item data back into the item NARC and marks it modified.</summary>
    public static void SaveItemData(this RomProject p, IEnumerable<ItemData> items)
    {
        Narc narc = p.GetNarc(GameFile.Items);
        foreach (ItemData it in items)
        {
            narc[it.DataIndex] = it.Write();
        }

        p.MarkDirty(GameFile.Items);
    }

    /// <summary>
    /// Mapping item number → data index / icon / palette.
    /// Gen 4: ARM9 table; Gen 5: identity for data, ARM9 icon table.
    /// </summary>
    public static IReadOnlyList<ItemIndexEntry> GetItemIndex(this RomProject p)
    {
        State s = StateOf(p);
        if (s.ItemIndex is not null)
        {
            return s.ItemIndex;
        }

        int count = p.ItemNames.Count;
        int dataCount = p.GetNarc(GameFile.Items).Count;
        List<ItemIndexEntry>? list = null;
        if (p.Game.Generation == 4)
        {
            byte[] arm9 = p.GetArm9View();
            int tm = MachineTable.Find(arm9, 4, p.MoveNames.Count);
            int off = Gen4ItemMap.Find(arm9, tm);
            if (off >= 0)
            {
                list = Gen4ItemMap.Read(arm9, off, count);
            }
        }
        else if (p.Game.Generation == 5)
        {
            byte[] arm9 = p.GetArm9View();
            int off = Gen5ItemIconMap.Find(arm9);
            if (off >= 0)
            {
                list = Gen5ItemIconMap.Read(arm9, off, count, dataCount);
            }
        }

        list ??= Enumerable.Range(0, count)
            .Select(i => new ItemIndexEntry(i, i < dataCount ? i : 0, -1, -1, -1)).ToList();
        s.ItemIndex = list;
        return list;
    }

    /// <summary>Icon of an item (Gen 4 and 5; null if unavailable).</summary>
    public static RgbaImage? GetItemIcon(this RomProject p, int itemId)
    {
        State s = StateOf(p);
        if (s.Icons.TryGetValue(itemId, out RgbaImage? cached))
        {
            return cached;
        }

        RgbaImage? image = null;
        try
        {
            IReadOnlyList<ItemIndexEntry> index = p.GetItemIndex();
            if (p.Has(GameFile.ItemIcons) && itemId >= 0 && itemId < index.Count && index[itemId].IconIndex >= 0)
            {
                Narc narc = p.GetNarc(GameFile.ItemIcons);
                ItemIndexEntry e = index[itemId];
                if (e.IconIndex < narc.Count && e.PaletteIndex < narc.Count)
                {
                    byte[] gfx = narc[e.IconIndex];
                    byte[] pal = narc[e.PaletteIndex];
                    if (Lz.LooksCompressed(gfx))
                    {
                        gfx = Lz.Decompress(gfx);
                    }

                    if (Lz.LooksCompressed(pal))
                    {
                        pal = Lz.Decompress(pal);
                    }

                    if (Ncgr.IsNcgr(gfx) && Nclr.IsNclr(pal))
                    {
                        image = Ncgr.Parse(gfx).Render(Nclr.Parse(pal).Palettes[0]);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Unexpected data: no icon rather than a crash.
        }

        s.Icons[itemId] = image;
        return image;
    }

    // ------------------------------------------------------------------ TM / HM

    /// <summary>TM/HM table (null if the pattern is not found in the ARM9).</summary>
    public static MachineTable? LoadMachines(this RomProject p)
    {
        return MachineTable.Read(p.GetArm9View(), p.Game.Generation, p.MoveNames.Count);
    }

    /// <summary>Writes the TM/HM table into the ARM9 (decompressed on the way if it was not).</summary>
    public static void SaveMachines(this RomProject p, MachineTable table)
    {
        EditArm9(p, arm9 => table.WriteTo(arm9));
        Places.SpecialPlaces.RefreshCasinoMenus(p);
    }

    // ------------------------------------------------------------------ Shops (Gen 4)

    /// <summary>Reads the Gen 4 shops of the ROM, or returns null for Gen 5.</summary>
    public static Gen4Shops? LoadGen4Shops(this RomProject p)
    {
        return p.Game.Generation == 4
            ? Gen4Shops.Read(p.GetArm9View(), p.Rom.Header.Arm9RamAddress, p.ItemNames.Count)
            : null;
    }

    /// <summary>Writes the Gen 4 shops into the ARM9.</summary>
    public static void SaveGen4Shops(this RomProject p, Gen4Shops shops)
    {
        EditArm9(p, arm9 => shops.WriteTo(arm9));
    }
}
