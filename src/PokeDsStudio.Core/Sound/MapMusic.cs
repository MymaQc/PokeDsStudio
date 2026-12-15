using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Sound;

/// <summary>Music of a zone (one map header): one sequence number per period.</summary>
public sealed class MapMusicEntry
{
    private int[] _original;

    internal MapMusicEntry(int zone, int locationId, string location, int[] music)
    {
        Zone = zone;
        LocationId = locationId;
        Location = location;
        Music = music;
        _original = (int[])music.Clone();
    }

    /// <summary>Map header number (zone).</summary>
    public int Zone { get; }

    /// <summary>Location name number (-1 if unknown).</summary>
    public int LocationId { get; }

    /// <summary>Location name shown in the game (empty if unknown). Several zones often share the same
    /// location.</summary>
    public string Location { get; }

    /// <summary>Sequences per period (Gen 4: day, night; Gen 5: spring, summer, autumn, winter). Editable.</summary>
    public int[] Music { get; }

    /// <summary>Sequences read from the ROM (or at the last save).</summary>
    public IReadOnlyList<int> Original
    {
        get
        {
            return _original;
        }
    }

    /// <summary>True if the music of any period differs from the value read from the ROM.</summary>
    public bool IsModified
    {
        get
        {
            return !Music.AsSpan().SequenceEqual(_original);
        }
    }

    internal void MarkSaved()
    {
        _original = (int[])Music.Clone();
    }
}

/// <summary>
/// Background music of each zone, read from the map headers:
/// <list type="bullet">
/// <item>Gen 4: table of 24-byte headers in the ARM9 (found by its structure, see
/// <see cref="EncounterLocations.FindGen4HeaderTable"/>). DP/Pt: u16 day music @10, night @12;
/// HGSS: day @12, night @14 (identical almost everywhere). Location: DP u16 @18, Pt/HGSS u8 @18.</item>
/// <item>Gen 5: file 0 of a/0/1/2, 48-byte records: u16 spring music @12, summer @14,
/// autumn @16, winter @18; location u8 @26.</item>
/// </list>
/// Only these fields are rewritten, and only if they changed (otherwise the ROM stays identical byte for byte).
/// Music played by scripts (events, rival, battles, fanfares) is not affected.
/// </summary>
public sealed class MapMusicTable
{
    /// <summary>Path of the Gen 5 zone header archive in the ROM.</summary>
    public const string Gen5ZoneHeaders = "a/0/1/2";
    private const int Gen4HeaderSize = 24;
    private const int Gen5HeaderSize = 48;

    /// <summary>Labels of the Gen 4 music slots: day and night.</summary>
    public static readonly IReadOnlyList<string> Gen4Slots = ["Jour", "Nuit"];

    /// <summary>Labels of the Gen 5 music slots: the four seasons.</summary>
    public static readonly IReadOnlyList<string> Gen5Slots = ["Printemps", "Été", "Automne", "Hiver"];

    private readonly int _tableOffset;
    private readonly int _musicOffset;

    private MapMusicTable(int generation, int tableOffset, int musicOffset, string source, List<MapMusicEntry> entries)
    {
        Generation = generation;
        _tableOffset = tableOffset;
        _musicOffset = musicOffset;
        Source = source;
        Entries = entries;
    }

    /// <summary>Game generation of the table, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Periods (columns of <see cref="MapMusicEntry.Music"/>).</summary>
    public IReadOnlyList<string> SlotNames
    {
        get
        {
            return Generation == 5 ? Gen5Slots : Gen4Slots;
        }
    }

    /// <summary>Location of the headers, for information ("ARM9 @0xEEDBC" or "a/0/1/2").</summary>
    public string Source { get; }

    /// <summary>Music entries of every zone, in map header order.</summary>
    public List<MapMusicEntry> Entries { get; }

    /// <summary>True if at least one zone has modified music.</summary>
    public bool IsModified
    {
        get
        {
            return Entries.Any(e => e.IsModified);
        }
    }

    // ------------------------------------------------------------------ Reading

    /// <summary>Music of the zones (null if the header table is not found).</summary>
    public static MapMusicTable? Load(RomProject p)
    {
        IReadOnlyList<string> names = EncounterLocations.LoadLocationNames(p);
        string Name(int loc)
        {
            return loc >= 0 && loc < names.Count ? names[loc].Trim() : "";
        }

        return p.Game.Generation == 5 ? LoadGen5(p, Name) : LoadGen4(p, Name);
    }

    private static MapMusicTable? LoadGen4(RomProject p, Func<int, string> name)
    {
        byte[] arm9 = p.GetArm9View();
        GameFamily family = p.Game.Family;
        int start = EncounterLocations.FindGen4HeaderTable(arm9, family, EncounterCount(p), out int count);
        if (count == 0 || start < 0)
        {
            return null;
        }

        bool isHgss = family == GameFamily.HeartGoldSoulSilver;
        int musicOffset = isHgss ? 12 : 10;
        var entries = new List<MapMusicEntry>(count);
        for (int i = 0; i < count; i++)
        {
            int o = start + i * Gen4HeaderSize;
            int loc = family == GameFamily.DiamondPearl ? U16(arm9, o + 18) : arm9[o + 18];
            entries.Add(new MapMusicEntry(i, loc, name(loc), [U16(arm9, o + musicOffset), U16(arm9, o + musicOffset + 2)]));
        }

        return new MapMusicTable(4, start, musicOffset, $"ARM9 @0x{start:X} ({count} en-têtes de 24 octets)", entries);
    }

    private static MapMusicTable? LoadGen5(RomProject p, Func<int, string> name)
    {
        if (!p.Rom.FileExists(Gen5ZoneHeaders))
        {
            return null;
        }

        var narc = Narc.Parse(p.Rom.GetFile(Gen5ZoneHeaders));
        if (narc.Count == 0)
        {
            return null;
        }

        byte[] data = narc[0];
        int count = data.Length / Gen5HeaderSize;
        if (count == 0)
        {
            return null;
        }

        var entries = new List<MapMusicEntry>(count);
        for (int i = 0; i < count; i++)
        {
            int o = i * Gen5HeaderSize;
            int loc = data[o + 26];
            entries.Add(new MapMusicEntry(i, loc, name(loc),
                [U16(data, o + 12), U16(data, o + 14), U16(data, o + 16), U16(data, o + 18)]));
        }

        return new MapMusicTable(5, 0, 12, $"{Gen5ZoneHeaders}, fichier 0 ({count} en-têtes de 48 octets)", entries);
    }

    private static int EncounterCount(RomProject p)
    {
        try
        {
            return p.Has(GameFile.WildEncounters) ? p.GetNarc(GameFile.WildEncounters).Count : 255;
        }
        catch (Exception)
        {
            return 255;
        }
    }

    // ------------------------------------------------------------------ Writing

    /// <summary>
    /// Writes the modified music into the project. Gen 4: the ARM9 is decompressed only if there is
    /// something to change; Gen 5: a/0/1/2 is rewritten only if it differs.
    /// </summary>
    public void Save(RomProject p)
    {
        // Gen 4: the table is found thanks to its music values (1000 to 1999); any other value would make it impossible
        // to find.
        (int min, int max) = Generation == 4 ? (SdatInfo.FirstBgm, 1999) : (0, 0xFFFF);
        foreach (MapMusicEntry e in Entries)
        {
            foreach (int m in e.Music)
            {
                if (m < min || m > max)
                {
                    throw new InvalidOperationException($"Zone {e.Zone} : numéro de musique invalide ({m}, attendu entre {min} et {max}).");
                }
            }
        }

        if (Generation == 4)
        {
            SaveGen4(p);
        }
        else
        {
            SaveGen5(p);
        }

        foreach (MapMusicEntry e in Entries)
        {
            e.MarkSaved();
        }
    }

    private void SaveGen4(RomProject p)
    {
        byte[] view = p.GetArm9View();
        if (!Differs(view, _tableOffset, Gen4HeaderSize))
        {
            return;
        }

        p.Rom.DecompressArm9();
        WriteAll(p.Rom.Arm9, _tableOffset, Gen4HeaderSize);
    }

    private void SaveGen5(RomProject p)
    {
        var narc = Narc.Parse(p.Rom.GetFile(Gen5ZoneHeaders));
        byte[] data = (byte[])narc[0].Clone();
        if (!Differs(data, 0, Gen5HeaderSize))
        {
            return;
        }

        WriteAll(data, 0, Gen5HeaderSize);
        narc[0] = data;
        p.Rom.SetFile(Gen5ZoneHeaders, narc.ToBytes());
    }

    private bool Differs(byte[] data, int start, int size)
    {
        return Entries.Any(e =>
            e.Music.Where((m, k) => U16(data, start + e.Zone * size + _musicOffset + k * 2) != m).Any());
    }

    private void WriteAll(byte[] data, int start, int size)
    {
        foreach (MapMusicEntry e in Entries)
        {
            for (int k = 0; k < e.Music.Length; k++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(start + e.Zone * size + _musicOffset + k * 2), (ushort)e.Music[k]);
            }
        }
    }

    // ------------------------------------------------------------------ Comparison

    /// <summary>Music differences zone by zone ("Musique" group of the comparison).</summary>
    public static IEnumerable<DiffEntry> Diff(RomProject original, RomProject current)
    {
        MapMusicTable? before = Load(original);
        MapMusicTable? after = Load(current);
        if (before is null || after is null)
        {
            yield break;
        }

        var sdat = SdatInfo.Load(current);
        string Track(int id)
        {
            return sdat?.Name(id) ?? $"Séquence {id}";
        }

        foreach ((MapMusicEntry a, MapMusicEntry b) in before.Entries.Zip(after.Entries))
        {
            var changes = new List<string>();
            for (int k = 0; k < Math.Min(a.Music.Length, b.Music.Length); k++)
            {
                if (a.Music[k] != b.Music[k])
                {
                    changes.Add($"{after.SlotNames[k]} : {Track(a.Music[k])} → {Track(b.Music[k])}");
                }
            }

            if (changes.Count > 0)
            {
                yield return new DiffEntry(ZoneTitle(b), changes);
            }
        }
    }

    /// <summary>"Zone 3 · Twinleaf Town" (or "Zone 3" if the location is unknown).</summary>
    public static string ZoneTitle(MapMusicEntry e)
    {
        return e.Location.Length > 0 ? $"Zone {e.Zone} · {e.Location}" : $"Zone {e.Zone}";
    }

    private static int U16(byte[] a, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(o));
    }
}

/// <summary>Extension methods to load and save map music on a project.</summary>
public static class MapMusicExtensions
{
    /// <summary>Reads the map music table of the project, or returns null if unavailable.</summary>
    public static MapMusicTable? LoadMapMusic(this RomProject p)
    {
        return MapMusicTable.Load(p);
    }

    /// <summary>Writes the map music table back into the project.</summary>
    public static void SaveMapMusic(this RomProject p, MapMusicTable table)
    {
        table.Save(p);
    }
}
