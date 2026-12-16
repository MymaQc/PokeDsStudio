using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Maps;

/// <summary>Settings of a zone (a map header): location name, weather and battle background.</summary>
public sealed class ZoneSettings
{
    /// <summary>Days of the weather calendar (Gen 5, leap year).</summary>
    public const int DaysPerYear = 366;

    /// <summary>Number of days in each month, with 29 for February.</summary>
    public static readonly IReadOnlyList<int> DaysPerMonth = [31, 29, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];

    private (int Place, int Weather, int Background, int ModeLevels) _original;
    private byte[]? _originalCalendar;

    internal ZoneSettings(int zone, string? internalName, int place, int weather, int background, int modeLevels, byte[]? calendar)
    {
        Zone = zone;
        InternalName = internalName;
        Place = place;
        Weather = weather;
        Background = background;
        ModeLevels = modeLevels;
        Calendar = calendar;
        _original = (place, weather, background, modeLevels);
        _originalCalendar = (byte[]?)calendar?.Clone();
    }

    /// <summary>Index of the zone, which is its map header number.</summary>
    public int Zone { get; }

    /// <summary>Internal name ("T01R0101"), only in Diamond/Pearl/Platinum.</summary>
    public string? InternalName { get; }

    /// <summary>Number of the location name displayed when entering the zone and in the Pokédex.</summary>
    public int Place { get; set; }

    /// <summary>Weather value of the zone.</summary>
    public int Weather { get; set; }

    /// <summary>Background of the zone's battles.</summary>
    public int Background { get; set; }

    /// <summary>
    /// B2W2: levels added to the zone's trainers in Challenge Mode, and subtracted in Easy Mode (0 to 7). 0 in the
    /// other games. </summary>
    public int ModeLevels { get; set; }

    /// <summary>Location name number the zone had in the ROM.</summary>
    public int OriginalPlace
    {
        get
        {
            return _original.Place;
        }
    }

    /// <summary>Weather value the zone had in the ROM.</summary>
    public int OriginalWeather
    {
        get
        {
            return _original.Weather;
        }
    }

    /// <summary>Battle background value the zone had in the ROM.</summary>
    public int OriginalBackground
    {
        get
        {
            return _original.Background;
        }
    }

    /// <summary>Mode levels value the zone had in the ROM.</summary>
    public int OriginalModeLevels
    {
        get
        {
            return _original.ModeLevels;
        }
    }

    /// <summary>
    /// Gen 5: weather for each day of the year (366 values), or null if the zone is not in the calendar.
    /// When it exists, the game uses it instead of <see cref="Weather"/>.
    /// </summary>
    public byte[]? Calendar { get; }

    /// <summary>Daily weather calendar the zone had in the ROM, or null if it has none.</summary>
    public IReadOnlyList<byte>? OriginalCalendar
    {
        get
        {
            return _originalCalendar;
        }
    }

    /// <summary>True if the weather calendar was changed.</summary>
    public bool IsCalendarModified
    {
        get
        {
            return Calendar is not null && !Calendar.AsSpan().SequenceEqual(_originalCalendar);
        }
    }

    internal bool IsHeaderModified
    {
        get
        {
            return (Place, Weather, Background, ModeLevels) != _original;
        }
    }

    /// <summary>True if the header or the calendar was changed.</summary>
    public bool IsModified
    {
        get
        {
            return IsHeaderModified || IsCalendarModified;
        }
    }

    /// <summary>First day (0 to 365) of a month (0 to 11).</summary>
    public static int FirstDay(int month)
    {
        return DaysPerMonth.Take(month).Sum();
    }

    /// <summary>Weather of a calendar month, or null if it changes during the month.</summary>
    public int? MonthWeather(int month)
    {
        Span<byte> days = Calendar.AsSpan(FirstDay(month), DaysPerMonth[month]);
        return days.IndexOfAnyExcept(days[0]) < 0 ? days[0] : null;
    }

    /// <summary>Sets the weather of every day of a month, with month 0 being January.</summary>
    public void SetMonth(int month, int weather)
    {
        Calendar.AsSpan(FirstDay(month), DaysPerMonth[month]).Fill((byte)weather);
    }

    /// <summary>Reverts to the last saved settings.</summary>
    public void Reset()
    {
        (Place, Weather, Background, ModeLevels) = _original;
        _originalCalendar?.CopyTo(Calendar!, 0);
    }

    internal void MarkSaved()
    {
        _original = (Place, Weather, Background, ModeLevels);
        _originalCalendar = (byte[]?)Calendar?.Clone();
    }
}

/// <summary>
/// Location, weather and battle background of each zone, read from the map headers (see <see cref="MapHeaders"/>).
/// <list type="bullet">
/// <item>DP: location u16 @18, weather u8 @20, background = low 4 bits of byte @23.</item>
/// <item>Pt: location u8 @18, weather u8 @20, background = bits 7 to 11 of word @22.</item>
/// <item>HGSS: location u8 @18, 32-bit word @20: weather bits 1 to 7, background bits 20 to 24.</item>
/// <item>Gen 5: location u8 @26, weather = low 6 bits of word @28, background = bits 5 to 9 of word @30;
/// B2W2: level offset for Easy and Challenge Modes = high 3 bits of word @34.</item>
/// </list>
/// In Gen 5, a calendar (BW a/0/9/7, B2W2 a/0/9/6) gives the weather for each day of the year for most outdoor zones
/// and takes precedence over the header: file 0 = 366 bytes per zone; file 1 = u16 number of zones, then per zone
/// u16 zone number and u16 position in file 0. The weather of a zone and a day is read there directly by the game.
/// Only these fields are rewritten, and only if they have changed.
/// </summary>
public sealed class ZoneSettingsTable
{
    private readonly GameFamily _family;
    private readonly int _start;
    private readonly int _size;
    private readonly List<string> _places;
    private readonly List<string> _originalPlaces;

    private ZoneSettingsTable(GameFamily family, int start, int size, List<ZoneSettings> zones, IReadOnlyList<string> places)
    {
        _family = family;
        _start = start;
        _size = size;
        Zones = zones;
        _places = [.. places];
        _originalPlaces = [.. places];
    }

    /// <summary>Settings of every zone.</summary>
    public List<ZoneSettings> Zones { get; }

    /// <summary>Location names of the game (index = <see cref="ZoneSettings.Place"/>).</summary>
    public IReadOnlyList<string> Places
    {
        get
        {
            return _places;
        }
    }

    /// <summary>True if any zone or place name was changed.</summary>
    public bool IsModified
    {
        get
        {
            return Zones.Any(z => z.IsModified) || !_places.SequenceEqual(_originalPlaces);
        }
    }

    /// <summary>Highest weather value the game family allows.</summary>
    public int MaxWeather
    {
        get
        {
            return _family is GameFamily.DiamondPearl or GameFamily.Platinum ? 0xFF : _family == GameFamily.HeartGoldSoulSilver ? 0x7F : 0x3F;
        }
    }

    /// <summary>Highest value of the mode levels setting, 7.</summary>
    public const int MaxModeLevels = 7;

    /// <summary>True if the game has the mode levels setting, which is Black 2 and White 2.</summary>
    public bool HasModeLevels
    {
        get
        {
            return _family == GameFamily.Black2White2;
        }
    }

    /// <summary>Highest battle background value the game family allows.</summary>
    public int MaxBackground
    {
        get
        {
            return _family == GameFamily.DiamondPearl ? 15 : 31;
        }
    }

    /// <summary>Returns the name of a location number, or a placeholder if it is missing.</summary>
    public string PlaceName(int place)
    {
        return place >= 0 && place < Places.Count && Places[place].Trim() is { Length: > 0 } n ? n : $"Lieu {place}";
    }

    /// <summary>Renames a location: all the zones with that name change.</summary>
    public void RenamePlace(int place, string name)
    {
        if (place >= 0 && place < _places.Count)
        {
            _places[place] = name;
        }
    }

    /// <summary>Zone settings, or null if the header table is not found.</summary>
    public static ZoneSettingsTable? Load(RomProject p)
    {
        if (Headers(p) is not { } h)
        {
            return null;
        }

        List<MapHeader> names = p.Game.Family == GameFamily.DiamondPearl || p.Game.Family == GameFamily.Platinum ? MapHeaders.Load(p) : [];
        WeatherCalendar? calendar = ReadCalendar(p);
        var zones = new List<ZoneSettings>(h.Count);
        for (int i = 0; i < h.Count; i++)
        {
            Span<byte> r = h.Data.AsSpan(h.Start + i * h.Size, h.Size);
            (int place, int weather, int background, int modeLevels) = Read(p.Game.Family, r);
            zones.Add(new ZoneSettings(i, i < names.Count ? names[i].InternalName : null, place, weather, background, modeLevels,
                calendar is { } c && c.Offsets.TryGetValue(i, out int o) ? c.Days.AsSpan(o, ZoneSettings.DaysPerYear).ToArray() : null));
        }

        return new ZoneSettingsTable(p.Game.Family, h.Start, h.Size, zones, EncounterLocations.LoadLocationNames(p));
    }

    private sealed record WeatherCalendar(string Path, Narc Archive, byte[] Days, Dictionary<int, int> Offsets);

    /// <summary>Gen 5 weather calendar, recognized by its format (null if absent).</summary>
    private static WeatherCalendar? ReadCalendar(RomProject p)
    {
        if (p.Game.Generation != 5)
        {
            return null;
        }

        string path = p.Game.Family == GameFamily.BlackWhite ? "a/0/9/7" : "a/0/9/6";
        if (!p.Rom.FileExists(path))
        {
            return null;
        }

        var narc = Narc.Parse(p.Rom.GetFile(path));
        if (narc.Count != 2 || narc[1].Length < 2)
        {
            return null;
        }

        byte[] days = narc[0];
        byte[] index = narc[1];
        int count = BinaryPrimitives.ReadUInt16LittleEndian(index);
        if (count == 0 || index.Length != 2 + count * 4 || days.Length != count * ZoneSettings.DaysPerYear)
        {
            return null;
        }

        var offsets = new Dictionary<int, int>(count);
        for (int i = 0; i < count; i++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan(4 + i * 4));
            if (offset + ZoneSettings.DaysPerYear > days.Length)
            {
                return null;
            }

            offsets[BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan(2 + i * 4))] = offset;
        }

        return new WeatherCalendar(path, narc, days, offsets);
    }

    private static void SaveCalendar(RomProject p, IReadOnlyList<ZoneSettings> zones)
    {
        WeatherCalendar c = ReadCalendar(p)!;
        byte[] days = (byte[])c.Days.Clone();
        foreach (ZoneSettings z in zones)
        {
            z.Calendar!.CopyTo(days, c.Offsets[z.Zone]);
        }

        c.Archive[0] = days;
        p.Rom.SetFile(c.Path, c.Archive.ToBytes());
    }

    private sealed record HeaderTable(byte[] Data, int Start, int Size, int Count);

    private static HeaderTable? Headers(RomProject p)
    {
        if (p.Game.Generation == 5)
        {
            if (!p.Has(GameFile.MapHeaders))
            {
                return null;
            }

            var narc = Narc.Parse(p.Rom.GetFile(p.Paths[GameFile.MapHeaders]));
            return narc.Count == 0 || narc[0].Length < 48 ? null : new HeaderTable(narc[0], 0, 48, narc[0].Length / 48);
        }

        byte[] arm9 = p.GetArm9View();
        int encounters = p.Has(GameFile.WildEncounters) ? p.GetNarc(GameFile.WildEncounters).Count : 255;
        int start = EncounterLocations.FindGen4HeaderTable(arm9, p.Game.Family, encounters, out int count);
        return count == 0 || start < 0 ? null : new HeaderTable(arm9, start, 24, count);
    }

    private static (int Place, int Weather, int Background, int ModeLevels) Read(GameFamily family, ReadOnlySpan<byte> r)
    {
        switch (family)
        {
            case GameFamily.DiamondPearl:
            {
                return (BinaryPrimitives.ReadUInt16LittleEndian(r[18..]), r[20], r[23] & 0xF, 0);
            }
            case GameFamily.Platinum:
            {
                return (r[18], r[20], BinaryPrimitives.ReadUInt16LittleEndian(r[22..]) >> 7 & 0x1F, 0);
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                uint v = BinaryPrimitives.ReadUInt32LittleEndian(r[20..]);
                return (r[18], (int)(v >> 1 & 0x7F), (int)(v >> 20 & 0x1F), 0);
            }
            default:
            {
                return (r[26], BinaryPrimitives.ReadUInt16LittleEndian(r[28..]) & 0x3F, BinaryPrimitives.ReadUInt16LittleEndian(r[30..]) >> 5 & 0x1F,
                    family == GameFamily.Black2White2 ? r[35] >> 5 : 0);
            }
        }
    }

    private static void Write(GameFamily family, Span<byte> r, ZoneSettings z)
    {
        switch (family)
        {
            case GameFamily.DiamondPearl:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(r[18..], (ushort)z.Place);
                r[20] = (byte)z.Weather;
                r[23] = (byte)(r[23] & 0xF0 | z.Background);
                break;
            }
            case GameFamily.Platinum:
            {
                r[18] = (byte)z.Place;
                r[20] = (byte)z.Weather;
                Bits16(r[22..], 7, 0x1F, z.Background);
                break;
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                r[18] = (byte)z.Place;
                uint v = BinaryPrimitives.ReadUInt32LittleEndian(r[20..]);
                v = v & ~(0x7Fu << 1 | 0x1Fu << 20) | (uint)z.Weather << 1 | (uint)z.Background << 20;
                BinaryPrimitives.WriteUInt32LittleEndian(r[20..], v);
                break;
            }
            default:
            {
                r[26] = (byte)z.Place;
                Bits16(r[28..], 0, 0x3F, z.Weather);
                Bits16(r[30..], 5, 0x1F, z.Background);
                if (family == GameFamily.Black2White2)
                {
                    r[35] = (byte)(r[35] & 0x1F | z.ModeLevels << 5);
                }

                break;
            }
        }
    }

    private static void Bits16(Span<byte> r, int shift, int mask, int value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(r, (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(r) & ~(mask << shift) | value << shift));
    }

    /// <summary>
    /// Writes the changed zone settings and place names to the ROM, throwing if a value is out of range.
    /// </summary>
    public void Save(RomProject p)
    {
        if (!IsModified)
        {
            return;
        }

        int maxPlace = _family == GameFamily.DiamondPearl ? 0xFFFF : 0xFF;
        foreach (ZoneSettings z in Zones)
        {
            if (z.Weather < 0 || z.Weather > MaxWeather || z.Background < 0 || z.Background > MaxBackground || z.Place < 0 || z.Place > maxPlace || z.ModeLevels is < 0 or > MaxModeLevels)
            {
                throw new InvalidOperationException($"Zone {z.Zone} : lieu, météo, décor ou écart de niveau hors limites.");
            }
        }

        if (Zones.FirstOrDefault(z => z.IsCalendarModified && z.Calendar.AsSpan().ContainsAnyExceptInRange((byte)0, (byte)MaxWeather)) is { } bad)
        {
            throw new InvalidOperationException($"Zone {bad.Zone} : météo du calendrier hors limites.");
        }

        if (Zones.Any(z => z.Background != z.OriginalBackground && BattleIntro.NeedsFix(_family, z.Background)))
        {
            BattleIntro.Fix(p);
        }

        if (Zones.Where(z => z.IsCalendarModified).ToList() is { Count: > 0 } calendars)
        {
            SaveCalendar(p, calendars);
        }

        if (!Zones.Any(z => z.IsHeaderModified))
        {
            // Headers unchanged: do not decompress the ARM9 or rewrite their archive.
        }
        else if (p.Game.Generation == 5)
        {
            string path = p.Paths[GameFile.MapHeaders];
            var narc = Narc.Parse(p.Rom.GetFile(path));
            byte[] data = (byte[])narc[0].Clone();
            WriteAll(data);
            narc[0] = data;
            p.Rom.SetFile(path, narc.ToBytes());
        }
        else
        {
            p.Rom.DecompressArm9();
            WriteAll(p.Rom.Arm9);
        }

        foreach (ZoneSettings z in Zones)
        {
            z.MarkSaved();
        }

        SavePlaces(p);
    }

    private void SavePlaces(RomProject p)
    {
        if (_places.SequenceEqual(_originalPlaces))
        {
            return;
        }

        int bank = EncounterLocations.LocationNamesBank(_family).Bank;
        TextBank text = p.GetText(bank);
        for (int i = 0; i < _places.Count && i < text.Lines.Count; i++)
        {
            if (_places[i] != _originalPlaces[i])
            {
                text.Lines[i] = _originalPlaces[i] = _places[i];
            }
        }

        p.MarkTextDirty(bank);
    }

    private void WriteAll(byte[] data)
    {
        foreach (ZoneSettings z in Zones.Where(z => z.IsHeaderModified))
        {
            Write(_family, data.AsSpan(_start + z.Zone * _size, _size), z);
        }
    }

    /// <summary>Zone-by-zone differences ("Zones" group of the comparison).</summary>
    public static IEnumerable<DiffEntry> Diff(RomProject original, RomProject current)
    {
        if (Load(original) is not { } before || Load(current) is not { } after)
        {
            yield break;
        }

        foreach ((ZoneSettings a, ZoneSettings b) in before.Zones.Zip(after.Zones))
        {
            var changes = new List<string>();
            if (a.Place != b.Place)
            {
                changes.Add($"Lieu : {before.PlaceName(a.Place)} → {after.PlaceName(b.Place)}");
            }

            if (a.Weather != b.Weather)
            {
                changes.Add($"Météo : {ZoneLabels.Weather(current.Game.Family, a.Weather)} → {ZoneLabels.Weather(current.Game.Family, b.Weather)}");
            }

            if (a.Calendar is not null && b.Calendar is not null && !a.Calendar.AsSpan().SequenceEqual(b.Calendar))
            {
                changes.Add($"Calendrier météo : {a.Calendar.Zip(b.Calendar).Count(x => x.First != x.Second)} jour(s) changé(s)");
            }

            if (a.Background != b.Background)
            {
                changes.Add($"Décor de combat : {ZoneLabels.Background(current.Game.Family, a.Background)} → {ZoneLabels.Background(current.Game.Family, b.Background)}");
            }

            if (a.ModeLevels != b.ModeLevels)
            {
                changes.Add($"Écart de niveau (modes Facile et Défi) : {a.ModeLevels} → {b.ModeLevels}");
            }

            if (changes.Count > 0)
            {
                yield return new DiffEntry($"Zone {b.Zone} · {after.PlaceName(b.Place)}", changes);
            }
        }
    }
}
