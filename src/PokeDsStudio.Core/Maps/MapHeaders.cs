using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Maps;

/// <summary>Map header: links a map to its matrix, its scripts, its events and its location name.</summary>
public sealed class MapHeader
{
    /// <summary>Index of the header in the header table.</summary>
    public int Index { get; init; }

    /// <summary>Map matrix (index into <see cref="GameFile.MapMatrices"/>).</summary>
    public int Matrix { get; init; }

    /// <summary>Number of the map's script file.</summary>
    public int ScriptFile { get; init; }

    /// <summary>Number of the map's level script file.</summary>
    public int LevelScriptFile { get; init; }

    /// <summary>Number of the text bank used by the map.</summary>
    public int TextBank { get; init; }

    /// <summary>Event file (index into <see cref="GameFile.MapEvents"/>).</summary>
    public int EventFile { get; init; }

    /// <summary>Location name index (location name bank).</summary>
    public int LocationName { get; init; }

    /// <summary>Wild encounter file, or -1 if there is none.</summary>
    public int WildEncounters { get; init; }

    /// <summary>Internal name of the map ("T01R0101"), only in Diamond/Pearl/Platinum.</summary>
    public string? InternalName { get; init; }
}

/// <summary>
/// Reading of the map headers (read-only):
/// <list type="bullet">
/// <item>Gen 4: ARM9 table, 24-byte records (located as in <see cref="EncounterLocations"/>).
/// DP/Pt: u8 zone @0, u16 matrix @2, script @4, level script @6, texts @8, music @10/@12, encounters @14
/// (0xFFFF = none), events @16, location @18 (u16 in DP, u8 in Pt).
/// HGSS: u8 encounters @0 (0xFF = none), u16 matrix @4, script @6, level script @8, texts @10,
/// music @12/@14, events @16, u8 location @18.</item>
/// <item>Gen 5: file 0 of a/0/1/2, 48-byte records: u16 matrix @4, script @6, level script @8,
/// texts @10, 4 music tracks @12…@18, encounters @20 (13 bits, 0x1FFF = none), events @22, parent zone @24,
/// u8 location @26.</item>
/// </list>
/// DP/Pt: internal names in fielddata/maptable/mapname.bin (16 ASCII bytes per map).
/// </summary>
public static class MapHeaders
{
    private const string Gen4InternalNames = "fielddata/maptable/mapname.bin";

    /// <summary>Reads all map headers of the ROM, or returns an empty list on failure.</summary>
    public static List<MapHeader> Load(RomProject p)
    {
        try
        {
            return p.Game.Generation == 5 ? ReadGen5(p) : ReadGen4(p);
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static List<MapHeader> ReadGen5(RomProject p)
    {
        if (!p.Has(GameFile.MapHeaders))
        {
            return [];
        }

        byte[] data = Narc.Parse(p.Rom.GetFile(p.Paths[GameFile.MapHeaders]))[0];
        var list = new List<MapHeader>(data.Length / 48);
        for (int i = 0, o = 0; o + 48 <= data.Length; i++, o += 48)
        {
            int wild = U16(data, o + 20) & 0x1FFF;
            list.Add(new MapHeader
            {
                Index = i,
                Matrix = U16(data, o + 4),
                ScriptFile = U16(data, o + 6),
                LevelScriptFile = U16(data, o + 8),
                TextBank = U16(data, o + 10),
                WildEncounters = wild == 0x1FFF ? -1 : wild,
                EventFile = U16(data, o + 22),
                LocationName = data[o + 26],
            });
        }

        return list;
    }

    private static List<MapHeader> ReadGen4(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        GameFamily family = p.Game.Family;
        int encounters = p.Has(GameFile.WildEncounters) ? p.GetNarc(GameFile.WildEncounters).Count : 0;
        int start = EncounterLocations.FindGen4HeaderTable(arm9, family, encounters, out int count);
        if (count == 0)
        {
            return [];
        }

        byte[]? names = p.Rom.FileExists(Gen4InternalNames) ? p.Rom.GetFile(Gen4InternalNames) : null;
        if (names is not null && names.Length != count * 16)
        {
            names = null;
        }

        bool isHgss = family == GameFamily.HeartGoldSoulSilver;
        var list = new List<MapHeader>(count);
        for (int i = 0; i < count; i++)
        {
            int o = start + i * 24;
            string? internalName = null;
            if (names is not null)
            {
                internalName = System.Text.Encoding.ASCII.GetString(names, i * 16, 16).TrimEnd('\0', ' ');
            }

            if (isHgss)
            {
                list.Add(new MapHeader
                {
                    Index = i,
                    WildEncounters = arm9[o] == 0xFF ? -1 : arm9[o],
                    Matrix = U16(arm9, o + 4),
                    ScriptFile = U16(arm9, o + 6),
                    LevelScriptFile = U16(arm9, o + 8),
                    TextBank = U16(arm9, o + 10),
                    EventFile = U16(arm9, o + 16),
                    LocationName = arm9[o + 18],
                });
            }
            else
            {
                int wild = U16(arm9, o + 14);
                list.Add(new MapHeader
                {
                    Index = i,
                    Matrix = U16(arm9, o + 2),
                    ScriptFile = U16(arm9, o + 4),
                    LevelScriptFile = U16(arm9, o + 6),
                    TextBank = U16(arm9, o + 8),
                    WildEncounters = wild == 0xFFFF ? -1 : wild,
                    EventFile = U16(arm9, o + 16),
                    LocationName = family == GameFamily.Platinum ? arm9[o + 18] : U16(arm9, o + 18),
                    InternalName = internalName,
                });
            }
        }

        return list;
    }

    private static int U16(byte[] d, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
    }
}
