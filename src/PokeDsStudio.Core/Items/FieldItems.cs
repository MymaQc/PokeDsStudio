using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Items;

/// <summary>Where a found item is stored (and therefore how to rewrite it).</summary>
public enum FieldItemStorage
{
    /// <summary>Gen 4: "Poké Ball on the ground" script (setvar 0x8008 item / 0x8009 quantity).</summary>
    Gen4Script,
    /// <summary>Gen 4: ARM9 hidden item table (8 bytes: item, quantity, range, 0, flag).</summary>
    Gen4HiddenTable,
    /// <summary>Gen 5: "Poké Ball on the ground" script (setvar 0x800C item / 0x800D quantity).</summary>
    Gen5Script,
    /// <summary>Gen 5: hidden item script (setvar 0x8000 item / 0x8001 quantity / 0x8002 flag).</summary>
    Gen5HiddenScript,
}

/// <summary>A pickable item: visible Poké Ball or hidden item (Itemfinder).</summary>
public sealed class FieldItem
{
    internal FieldItemStorage Storage { get; init; }

    /// <summary>Script file (index in the script archive); -1 for the ARM9 table.</summary>
    internal int File { get; init; }
    internal int ItemOffset { get; init; }
    internal int QuantityOffset { get; init; }
    internal int OriginalItem { get; set; }
    internal int OriginalQuantity { get; set; }

    /// <summary>Number in its list (script 7000+n for visible items, 8000+n for hidden ones).</summary>
    public int Index { get; init; }

    /// <summary>True if the item is a hidden item found with the Itemfinder, false for a visible Poké Ball.</summary>
    public bool IsHidden { get; init; }

    /// <summary>Item number of the pickable item.</summary>
    public int Item { get; set; }

    /// <summary>Quantity of the item given.</summary>
    public int Quantity { get; set; }

    /// <summary>Places where the item is located (deduced from map events; empty if unknown).</summary>
    public List<string> Locations { get; } = [];

    /// <summary>Names of the places where the item is found, or a placeholder text if unknown.</summary>
    public string Location
    {
        get
        {
            return Locations.Count == 0 ? "Lieu inconnu" : string.Join(", ", Locations);
        }
    }

    /// <summary>True if the item or its quantity differs from the original.</summary>
    public bool IsModified
    {
        get
        {
            return Item != OriginalItem || Quantity != OriginalQuantity;
        }
    }

    /// <summary>Highest allowed quantity: 99 for the Gen 4 hidden item table, otherwise 999.</summary>
    public int MaxQuantity
    {
        get
        {
            return Storage == FieldItemStorage.Gen4HiddenTable ? 99 : 999;
        }
    }
}

/// <summary>
/// Found items of the 9 games:
/// <list type="bullet">
/// <item>Visible Poké Balls: a dedicated script file (DP 370, HGSS 141, BW 864, B2 1240), one script per
/// item; it is identified by the shape of its scripts, whatever its number.</item>
/// <item>Hidden items: ARM9 table in Gen 4 (each entry has its own flag), script file in Gen 5 (BW 865, B2 1241).</item>
/// <item>Locations: the "Poké Ball" NPCs call script 7000+n, hidden items 8000+n; the events of
/// each map are linked to the place name through the map headers.</item>
/// </list>
/// Only the item and the quantity are rewritten: everything else stays byte for byte identical.
/// </summary>
public static class FieldItemData
{
    private sealed class Layout
    {
        public int VisibleFile = -1;
        public int HiddenFile = -1;
        public int HiddenTableOffset = -1;
        public int HiddenTableCount;
    }

    private static readonly ConditionalWeakTable<RomProject, Layout> s_layouts = new();

    private const ushort Gen4ItemVar = 0x8008;
    private const ushort Gen4QuantityVar = 0x8009;
    private const ushort Gen4Jump = 0x16;
    private const ushort Gen5Prefix = 0x2E;
    private const ushort Gen5SetVar = 0x28;
    private const ushort Gen5HiddenSetVar = 0x2A;
    private const ushort Gen5ItemVar = 0x800C;
    private const ushort Gen5QuantityVar = 0x800D;
    private const int VisibleScriptBase = 7000;
    private const int HiddenScriptBase = 8000;

    /// <summary>Returns true if the ROM has scripts and a script file of visible items was identified.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Has(GameFile.Scripts) && GetLayout(p).VisibleFile >= 0;
    }

    /// <summary>All found items (visible first, then hidden).</summary>
    public static List<FieldItem> LoadFieldItems(this RomProject p, bool shouldIncludeLocations = true)
    {
        var result = new List<FieldItem>();
        if (!p.Has(GameFile.Scripts))
        {
            return result;
        }

        Layout layout = GetLayout(p);
        Narc narc = p.GetNarc(GameFile.Scripts);
        bool isGen4 = p.Game.Generation == 4;

        if (layout.VisibleFile >= 0)
        {
            byte[] d = narc[layout.VisibleFile];
            List<int> starts = ScriptStarts(d);
            for (int i = 0; i < starts.Count; i++)
            {
                int s = starts[i];
                if (isGen4 ? !IsGen4Visible(d, s, SetVarFor(p)) : !IsGen5Visible(d, s))
                {
                    continue;
                }

                result.Add(Create(isGen4 ? FieldItemStorage.Gen4Script : FieldItemStorage.Gen5Script, layout.VisibleFile, i, false,
                    isGen4 ? s + 4 : s + 6, isGen4 ? s + 10 : s + 12, d));
            }
        }

        if (isGen4 && layout.HiddenTableOffset >= 0)
        {
            byte[] arm9 = p.GetArm9View();
            for (int i = 0; i < layout.HiddenTableCount; i++)
            {
                int o = layout.HiddenTableOffset + i * 8;
                result.Add(new FieldItem
                {
                    Storage = FieldItemStorage.Gen4HiddenTable,
                    File = -1,
                    // The game looks for the entry whose flag is the script number − 8000: the rank is never used.
                    Index = U16(arm9, o + 6),
                    IsHidden = true,
                    ItemOffset = o,
                    QuantityOffset = o + 2,
                    Item = U16(arm9, o),
                    Quantity = arm9[o + 2],
                    OriginalItem = U16(arm9, o),
                    OriginalQuantity = arm9[o + 2],
                });
            }
        }
        else if (!isGen4 && layout.HiddenFile >= 0)
        {
            byte[] d = narc[layout.HiddenFile];
            List<int> starts = ScriptStarts(d);
            for (int i = 0; i < starts.Count; i++)
            {
                if (IsGen5Hidden(d, starts[i]))
                {
                    result.Add(Create(FieldItemStorage.Gen5HiddenScript, layout.HiddenFile, i, true, starts[i] + 6, starts[i] + 12, d));
                }
            }
        }

        if (shouldIncludeLocations)
        {
            try
            {
                ResolveLocations(p, result);
            }
            catch (Exception) { /* optional locations*/ }
        }

        return result;
    }

    private static FieldItem Create(FieldItemStorage storage, int file, int index, bool isHidden, int itemOff, int qtyOff, byte[] d)
    {
        return new()
        {
            Storage = storage,
            File = file,
            Index = index,
            IsHidden = isHidden,
            ItemOffset = itemOff,
            QuantityOffset = qtyOff,
            Item = U16(d, itemOff),
            Quantity = U16(d, qtyOff),
            OriginalItem = U16(d, itemOff),
            OriginalQuantity = U16(d, qtyOff),
        };
    }

    /// <summary>Rewrites the modified items; returns their count.</summary>
    public static int SaveFieldItems(this RomProject p, IEnumerable<FieldItem> items)
    {
        var modified = items.Where(i => i.IsModified).ToList();
        if (modified.Count == 0)
        {
            return 0;
        }

        var scripts = modified.Where(i => i.File >= 0).GroupBy(i => i.File).ToList();
        if (scripts.Count > 0)
        {
            Narc narc = p.GetNarc(GameFile.Scripts);
            foreach (IGrouping<int, FieldItem> group in scripts)
            {
                byte[] d = (byte[])narc[group.Key].Clone();
                foreach (FieldItem it in group)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(it.ItemOffset), (ushort)it.Item);
                    BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(it.QuantityOffset), (ushort)Math.Clamp(it.Quantity, 1, it.MaxQuantity));
                }

                narc[group.Key] = d;
            }

            p.MarkDirty(GameFile.Scripts);
        }

        var table = modified.Where(i => i.Storage == FieldItemStorage.Gen4HiddenTable).ToList();
        if (table.Count > 0)
        {
            // Decompresses the ARM9 once and for all (the offsets of the decompressed view remain valid).
            p.Rom.DecompressArm9();
            byte[] arm9 = p.Rom.Arm9;
            foreach (FieldItem it in table)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(arm9.AsSpan(it.ItemOffset), (ushort)it.Item);
                arm9[it.QuantityOffset] = (byte)Math.Clamp(it.Quantity, 1, it.MaxQuantity);
            }
        }

        foreach (FieldItem it in modified)
        {
            it.Quantity = Math.Clamp(it.Quantity, 1, it.MaxQuantity);
            it.OriginalItem = it.Item;
            it.OriginalQuantity = it.Quantity;
        }

        return modified.Count;
    }

    // ------------------------------------------------------------------ Detection

    private static ushort SetVarFor(RomProject p)
    {
        return p.Game.Family == GameFamily.HeartGoldSoulSilver ? (ushort)0x29 : (ushort)0x28;
    }

    private static Layout GetLayout(RomProject p)
    {
        lock (s_layouts)
        {
            if (s_layouts.TryGetValue(p, out Layout? known))
            {
                return known;
            }

            var layout = new Layout();
            try
            {
                Detect(p, layout);
            }
            catch (Exception) { /* game not recognized: nothing to show*/ }

            s_layouts.Add(p, layout);
            return layout;
        }
    }

    private static void Detect(RomProject p, Layout layout)
    {
        if (!p.Has(GameFile.Scripts))
        {
            return;
        }

        Narc narc = p.GetNarc(GameFile.Scripts);
        bool isGen4 = p.Game.Generation == 4;
        ushort setVar = SetVarFor(p);
        int bestVisible = 0;
        int bestHidden = 0;
        for (int f = 0; f < narc.Count; f++)
        {
            byte[] d = narc[f];
            List<int> starts = ScriptStarts(d);
            if (starts.Count < 30)
            {
                continue;
            }

            int visible = starts.Count(s => isGen4 ? IsGen4Visible(d, s, setVar) : IsGen5Visible(d, s));
            int hidden = isGen4 ? 0 : starts.Count(s => IsGen5Hidden(d, s));
            if (visible > bestVisible && visible >= starts.Count / 2)
            {
                bestVisible = visible;
                layout.VisibleFile = f;
            }

            if (hidden > bestHidden && hidden >= starts.Count / 2)
            {
                bestHidden = hidden;
                layout.HiddenFile = f;
            }
        }

        if (isGen4)
        {
            FindGen4HiddenTable(p.GetArm9View(), p.ItemNames.Count, layout);
        }
    }

    /// <summary>
    /// Gen 4 hidden item table: the longest run (≥ 100) of plausible 8-byte entries
    /// (valid item, quantity 1..99, zero u16 at +4) whose flags are all different and start from 0. They are
    /// contiguous in DP and HGSS; Platinum skips from 228 to 256.
    /// </summary>
    private static void FindGen4HiddenTable(byte[] a, int itemCount, Layout layout)
    {
        bool Valid(int o)
        {
            return o + 8 <= a.Length && U16(a, o) is var it && it > 0 && it < itemCount
                && a[o + 2] is >= 1 and <= 99 && U16(a, o + 4) == 0 && U16(a, o + 6) < 2000;
        }

        int best = 0;
        int bestStart = -1;
        for (int s = 0; s + 8 <= a.Length; s += 4)
        {
            int n = 0;
            while (Valid(s + n * 8))
            {
                n++;
            }

            if (n >= 100 && n > best)
            {
                var flags = Enumerable.Range(0, n).Select(i => U16(a, s + i * 8 + 6)).ToHashSet();
                if (flags.Count == n && Enumerable.Range(0, 100).All(i => flags.Contains((ushort)i)))
                {
                    best = n;
                    bestStart = s;
                    s += (n - 1) * 8;
                }
            }
        }

        layout.HiddenTableOffset = bestStart;
        layout.HiddenTableCount = best;
    }

    /// <summary>
    /// Script starts of a file: header of relative pointers (u32), ended by 0xFD13
    /// or by the start of the first script. Empty list if the header is not valid.
    /// </summary>
    internal static List<int> ScriptStarts(byte[] d)
    {
        var starts = new List<int>();
        int o = 0;
        int min = int.MaxValue;
        while (o + 4 <= d.Length && o < min && starts.Count < 4000)
        {
            if (U16(d, o) == 0xFD13)
            {
                break;
            }

            long abs = o + 4L + BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o));
            if (abs < 0 || abs >= d.Length)
            {
                return [];
            }

            starts.Add((int)abs);
            min = Math.Min(min, (int)abs);
            o += 4;
        }

        return starts;
    }

    private static bool IsGen4Visible(byte[] d, int s, ushort setVar)
    {
        return s + 14 <= d.Length && U16(d, s) == setVar && U16(d, s + 2) == Gen4ItemVar
            && U16(d, s + 6) == setVar && U16(d, s + 8) == Gen4QuantityVar && U16(d, s + 12) == Gen4Jump;
    }

    private static bool IsGen5Visible(byte[] d, int s)
    {
        return s + 14 <= d.Length && U16(d, s) == Gen5Prefix && U16(d, s + 2) == Gen5SetVar && U16(d, s + 4) == Gen5ItemVar
            && U16(d, s + 8) == Gen5SetVar && U16(d, s + 10) == Gen5QuantityVar;
    }

    private static bool IsGen5Hidden(byte[] d, int s)
    {
        return s + 14 <= d.Length && U16(d, s) == Gen5Prefix && U16(d, s + 2) == Gen5HiddenSetVar && U16(d, s + 4) == 0x8000
            && U16(d, s + 8) == Gen5HiddenSetVar && U16(d, s + 10) == 0x8001;
    }

    // ------------------------------------------------------------------ Locations

    private static string? EventsPath(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl => "fielddata/eventdata/zone_event_release.narc",
            GameFamily.Platinum => "fielddata/eventdata/zone_event.narc",
            GameFamily.HeartGoldSoulSilver => "a/0/3/2",
            GameFamily.BlackWhite => "a/1/2/5",
            GameFamily.Black2White2 => "a/1/2/6",
            _ => null,
        };
    }

    private static void ResolveLocations(RomProject p, List<FieldItem> items)
    {
        string? path = EventsPath(p.Game.Family);
        if (path is null || !p.Rom.FileExists(path))
        {
            return;
        }

        IReadOnlyList<string> names = EncounterLocations.LoadLocationNames(p);
        if (names.Count == 0)
        {
            return;
        }

        var events = Narc.Parse(p.Rom.GetFile(path));

        // Event file → names of the places that use it.
        var placeOf = new Dictionary<int, List<string>>();
        foreach ((int ev, int loc) in EventHeaders(p))
        {
            if (ev < 0 || ev >= events.Count || loc < 0 || loc >= names.Count)
            {
                continue;
            }

            string name = names[loc].Trim();
            if (name.Length == 0)
            {
                continue;
            }

            if (!placeOf.TryGetValue(ev, out List<string>? list))
            {
                placeOf[ev] = list = [];
            }

            if (!list.Contains(name))
            {
                list.Add(name);
            }
        }

        var visible = items.Where(i => !i.IsHidden).ToDictionary(i => i.Index);
        var hidden = items.Where(i => i.IsHidden).ToDictionary(i => i.Index);
        bool isGen5 = p.Game.Generation == 5;
        for (int f = 0; f < events.Count; f++)
        {
            if (!placeOf.TryGetValue(f, out List<string>? places))
            {
                continue;
            }

            (List<int> objects, List<int> backgrounds) = isGen5 ? Gen5EventScripts(events[f]) : Gen4EventScripts(events[f]);
            foreach (int sc in objects)
            {
                if (visible.TryGetValue(sc - VisibleScriptBase, out FieldItem? it))
                {
                    AddPlaces(it, places);
                }
            }

            foreach (int sc in backgrounds)
            {
                if (hidden.TryGetValue(sc - HiddenScriptBase, out FieldItem? it))
                {
                    AddPlaces(it, places);
                }
            }
        }
    }

    private static void AddPlaces(FieldItem item, List<string> places)
    {
        foreach (string place in places)
        {
            if (!item.Locations.Contains(place))
            {
                item.Locations.Add(place);
            }
        }
    }

    /// <summary>(event file index, place name index) for each map header.</summary>
    private static List<(int Events, int Location)> EventHeaders(RomProject p)
    {
        var list = new List<(int, int)>();
        if (p.Game.Generation == 5)
        {
            byte[] data = Narc.Parse(p.Rom.GetFile("a/0/1/2"))[0];
            for (int o = 0; o + 48 <= data.Length; o += 48)
            {
                list.Add((U16(data, o + 22), data[o + 26]));
            }

            return list;
        }

        byte[] arm9 = EncounterLocations.DecompressedArm9Copy(p.Rom);
        int encounters = p.Has(GameFile.WildEncounters) ? p.GetNarc(GameFile.WildEncounters).Count : 0;
        int start = EncounterLocations.FindGen4HeaderTable(arm9, p.Game.Family, encounters, out int count);
        for (int i = 0; i < count; i++)
        {
            int o = start + i * 24;
            int loc = p.Game.Family == GameFamily.DiamondPearl ? U16(arm9, o + 18) : arm9[o + 18];
            list.Add((U16(arm9, o + 16), loc));
        }

        return list;
    }

    /// <summary>Gen 4: u32 n + n×20 (background: script u16 @0) then u32 n + n×32 (NPC: script u16 @10).</summary>
    private static (List<int> Objects, List<int> Backgrounds) Gen4EventScripts(byte[] d)
    {
        var objects = new List<int>();
        var bgs = new List<int>();
        if (d.Length < 8)
        {
            return (objects, bgs);
        }

        int nbg = BinaryPrimitives.ReadInt32LittleEndian(d);
        int o = 4;
        for (int i = 0; i < nbg && o + (i + 1) * 20 <= d.Length; i++)
        {
            bgs.Add(U16(d, o + i * 20));
        }

        o += Math.Max(0, nbg) * 20;
        if (o + 4 > d.Length)
        {
            return (objects, bgs);
        }

        int nob = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o));
        o += 4;
        for (int i = 0; i < nob && o + (i + 1) * 32 <= d.Length; i++)
        {
            objects.Add(U16(d, o + i * 32 + 10));
        }

        return (objects, bgs);
    }

    /// <summary>Gen 5: u32 size, u8 number of furniture / NPCs / exits / triggers, furniture 20 bytes, NPCs 36
    /// bytes.</summary>
    private static (List<int> Objects, List<int> Backgrounds) Gen5EventScripts(byte[] d)
    {
        var objects = new List<int>();
        var bgs = new List<int>();
        if (d.Length < 8)
        {
            return (objects, bgs);
        }

        int nf = d[4];
        int nn = d[5];
        int o = 8;
        for (int i = 0; i < nf && o + (i + 1) * 20 <= d.Length; i++)
        {
            bgs.Add(U16(d, o + i * 20));
        }

        o += nf * 20;
        for (int i = 0; i < nn && o + (i + 1) * 36 <= d.Length; i++)
        {
            objects.Add(U16(d, o + i * 36 + 10));
        }

        return (objects, bgs);
    }

    private static int U16(byte[] d, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
    }
}
