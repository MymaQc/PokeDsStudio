using System.Buffers.Binary;

namespace PokeDsStudio.Core.Maps;

/// <summary>Map event type, in the order of the file's sections.</summary>
public enum MapEventKind
{
    /// <summary>Signpost, scenery object or hidden item ("background event" / furniture in Gen 5).</summary>
    Sign,
    /// <summary>Character or animated object (NPC, trainer, Poké Ball on the ground…).</summary>
    Npc,
    /// <summary>Warp (door, stairs, exit) to another map.</summary>
    Warp,
    /// <summary>Zone that runs a script when the player enters it (depending on a variable).</summary>
    Trigger,
}

/// <summary>
/// A map event. The original bytes are kept as is; only the modified fields
/// (position) are rewritten. Coordinates are in tiles, relative to the origin of the map's matrix.
/// </summary>
public sealed class MapEvent
{
    internal MapEvent(MapEventKind kind, int generation, int index, byte[] raw)
    {
        Kind = kind;
        Generation = generation;
        Index = index;
        Raw = raw;
    }

    /// <summary>Kind of the event, such as trigger or warp.</summary>
    public MapEventKind Kind { get; }

    /// <summary>Game generation of the event format, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Rank within its section (0 = first NPC, etc.); renumbered after an addition or a deletion.</summary>
    public int Index { get; internal set; }

    /// <summary>Independent copy (same bytes).</summary>
    public MapEvent Clone()
    {
        return new(Kind, Generation, Index, (byte[])Raw.Clone());
    }

    /// <summary>Bytes of the event (fixed size depending on the type and the generation).</summary>
    public byte[] Raw { get; }

    private bool IsGen5
    {
        get
        {
            return Generation == 5;
        }
    }

    // ------------------------------------------------------------------ Position

    private int XOffset
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Sign => IsGen5 ? 8 : 4,
                MapEventKind.Npc => IsGen5 ? 28 : 24,
                MapEventKind.Warp => IsGen5 ? 8 : 0,
                _ => IsGen5 ? 10 : 2,
            };
        }
    }

    private int YOffset
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Sign => IsGen5 ? 12 : 8,
                MapEventKind.Npc => IsGen5 ? 30 : 26,
                MapEventKind.Warp => IsGen5 ? 12 : 2,
                _ => IsGen5 ? 12 : 4,
            };
        }
    }

    /// <summary>Gen 5: warps are in 1/16 of a tile (tile center: x×16 + 8).</summary>
    private bool IsInSixteenths
    {
        get
        {
            return IsGen5 && Kind == MapEventKind.Warp;
        }
    }

    /// <summary>
    /// Gen 5: NPCs and warps "on rails" (coordinate type ≠ 0): their position is not a grid tile;
    /// it is neither displayed nor editable here.
    /// </summary>
    public bool IsOnRail
    {
        get
        {
            return IsGen5 && Kind switch
            {
                MapEventKind.Npc => U16(24) != 0,
                MapEventKind.Warp => U16(6) != 0,
                _ => false,
            };
        }
    }

    /// <summary>True if the event can be moved, which is false for events on a rail.</summary>
    public bool CanMove
    {
        get
        {
            return !IsOnRail;
        }
    }

    /// <summary>Largest coordinate that can be stored.</summary>
    public int MaxCoordinate
    {
        get
        {
            return IsInSixteenths ? 0xFFF : 0xFFFF;
        }
    }

    /// <summary>X position in tiles, relative to the origin of the map matrix.</summary>
    public int X
    {
        get
        {
            return IsInSixteenths ? U16(XOffset) >> 4 : U16(XOffset);
        }
        set
        {
            SetCoordinate(XOffset, value);
        }
    }

    /// <summary>Y position in tiles, relative to the origin of the map matrix.</summary>
    public int Y
    {
        get
        {
            return IsInSixteenths ? U16(YOffset) >> 4 : U16(YOffset);
        }
        set
        {
            SetCoordinate(YOffset, value);
        }
    }

    private void SetCoordinate(int offset, int value)
    {
        value = Math.Clamp(value, 0, MaxCoordinate);
        int raw = IsInSixteenths ? value << 4 | U16(offset) & 0xF : value;
        SetU16(offset, raw);
    }

    /// <summary>Width and height in tiles (triggers; warps in Gen 5); 1 otherwise.</summary>
    public int Width
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Trigger => Math.Max(1, U16(IsGen5 ? 14 : 6)),
                MapEventKind.Warp when IsGen5 => Math.Max(1, U16(14)),
                _ => 1,
            };
        }
    }

    /// <summary>Height of the event in tiles, at least 1.</summary>
    public int Height
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Trigger => Math.Max(1, U16(IsGen5 ? 16 : 8)),
                MapEventKind.Warp when IsGen5 => Math.Max(1, U16(16)),
                _ => 1,
            };
        }
    }

    // ------------------------------------------------------------------ Fields

    /// <summary>Script that is run (signpost, NPC, trigger); -1 for a warp.</summary>
    public int Script
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Npc => U16(10),
                MapEventKind.Warp => -1,
                _ => U16(0),
            };
        }
        set
        {
            if (Kind != MapEventKind.Warp)
            {
                SetU16(Kind == MapEventKind.Npc ? 10 : 0, Clamp16(value));
            }
        }
    }

    /// <summary>Signpost: type (u16 @2). NPC: type (0 = normal, 1 = trainer…).</summary>
    public int Type
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Sign => U16(2),
                MapEventKind.Npc => U16(6),
                _ => 0,
            };
        }
    }

    /// <summary>NPC: number within the map (scripts refer to characters by this number).</summary>
    public int NpcId
    {
        get
        {
            return Kind == MapEventKind.Npc ? U16(0) : -1;
        }
        internal set
        {
            SetNpc(0, value);
        }
    }

    /// <summary>NPC: in-game appearance (sprite).</summary>
    public int Sprite
    {
        get
        {
            return Npc(2);
        }
        set
        {
            SetNpc(2, value);
        }
    }

    /// <summary>Movement type of the NPC.</summary>
    public int Movement
    {
        get
        {
            return Npc(4);
        }
        set
        {
            SetNpc(4, value);
        }
    }

    /// <summary>NPC: flag that makes it disappear (item picked up, character gone…).</summary>
    public int Flag
    {
        get
        {
            return Npc(8);
        }
        set
        {
            SetNpc(8, value);
        }
    }

    /// <summary>Direction the NPC faces.</summary>
    public int Direction
    {
        get
        {
            return Npc(12);
        }
        set
        {
            SetNpc(12, value);
        }
    }

    /// <summary>NPC: sight range (trainers).</summary>
    public int SightRange
    {
        get
        {
            return Npc(14);
        }
        set
        {
            SetNpc(14, value);
        }
    }

    /// <summary>Warp: header of the destination map.</summary>
    public int DestinationHeader
    {
        get
        {
            return Kind == MapEventKind.Warp ? U16(IsGen5 ? 0 : 4) : -1;
        }
        set
        {
            if (Kind == MapEventKind.Warp)
            {
                SetU16(IsGen5 ? 0 : 4, Clamp16(value));
            }
        }
    }

    /// <summary>Warp: number of the arrival warp in the destination map.</summary>
    public int DestinationWarp
    {
        get
        {
            return Kind == MapEventKind.Warp ? U16(IsGen5 ? 2 : 6) : -1;
        }
        set
        {
            if (Kind == MapEventKind.Warp)
            {
                SetU16(IsGen5 ? 2 : 6, Clamp16(value));
            }
        }
    }

    /// <summary>Trigger: watched variable and expected value.</summary>
    public int Variable
    {
        get
        {
            return Kind == MapEventKind.Trigger ? U16(IsGen5 ? 4 : 14) : -1;
        }
        set
        {
            if (Kind == MapEventKind.Trigger)
            {
                SetU16(IsGen5 ? 4 : 14, Clamp16(value));
            }
        }
    }

    /// <summary>Value a trigger compares its variable against, or -1 if the event is not a trigger.</summary>
    public int ExpectedValue
    {
        get
        {
            return Kind == MapEventKind.Trigger ? U16(IsGen5 ? 2 : 12) : -1;
        }
        set
        {
            if (Kind == MapEventKind.Trigger)
            {
                SetU16(IsGen5 ? 2 : 12, Clamp16(value));
            }
        }
    }

    /// <summary>
    /// Height (altitude) of NPCs and signposts: 4 bytes copied as is from another event of the destination
    /// map, so that an event moved from one map to another does not float or sink.
    /// </summary>
    private int HeightOffset
    {
        get
        {
            return Kind switch
            {
                MapEventKind.Npc => IsGen5 ? 32 : 28,
                MapEventKind.Sign => IsGen5 ? 16 : 12,
                _ => -1,
            };
        }
    }

    internal void CopyHeightFrom(MapEvent other)
    {
        if (other.Kind == Kind && other.Generation == Generation && HeightOffset >= 0)
        {
            other.Raw.AsSpan(HeightOffset, 4).CopyTo(Raw.AsSpan(HeightOffset));
        }
    }

    private int Npc(int o)
    {
        return Kind == MapEventKind.Npc ? U16(o) : -1;
    }

    private void SetNpc(int o, int v)
    {
        if (Kind == MapEventKind.Npc)
        {
            SetU16(o, Clamp16(v));
        }
    }

    private static int Clamp16(int v)
    {
        return Math.Clamp(v, 0, 0xFFFF);
    }

    private int U16(int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(o));
    }

    private void SetU16(int o, int v)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Raw.AsSpan(o), (ushort)v);
    }
}

/// <summary>
/// Event file of a map.
/// <list type="bullet">
/// <item>Gen 4 (DP, Pt, HGSS): four sections, each a u32 count followed by entries:
/// signposts 20 bytes (u16 script, u16 type, u32 x, u32 y, u32 z, u32 ?),
/// NPCs 32 bytes (u16 no., sprite, movement, type, flag, script, direction, sight range, 2 parameters,
/// x range, y range, x, y; s32 z),
/// warps 12 bytes (u16 x, y, destination header, arrival warp; u32 height),
/// triggers 16 bytes (u16 script, x, y, width, height, z, expected value, variable).</item>
/// <item>Gen 5 (BW, B2W2): u32 size (counts + entries), u8 number of signposts / NPCs / warps /
/// triggers, then signposts 20 bytes (u16 script, u16 type, 2 u16, u32 x, u32 y, u32 z),
/// NPCs 36 bytes (as in Gen 4 up to @24 coordinate type, x @28, y @30, z @32),
/// warps 20 bytes (u16 destination header, u16 arrival warp, u8 direction, u8 transition,
/// u16 coordinate type, u16 x×16+8, u16 z, u16 y×16+8, u16 width, u16 height, u16 ?),
/// triggers 22 bytes (u16 script, expected value, variable, 2 u16, x, y, width, height, z, ?),
/// then a tail not counted in the size (initialization scripts), kept as is.</item>
/// </list>
/// Coordinates: in tiles, from the matrix origin (block x×32 + tile within the block).
/// Writing reproduces the original file byte for byte when nothing has changed.
/// </summary>
public sealed class MapEventFile
{
    private static readonly int[] s_gen4Sizes = [20, 32, 12, 16];
    private static readonly int[] s_gen5Sizes = [20, 36, 20, 22];

    /// <summary>Game generation of the file format, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Events of the map, all kinds together.</summary>
    public List<MapEvent> Events { get; } = [];

    /// <summary>Bytes that follow the sections (kept).</summary>
    private byte[] _trailer = [];

    /// <summary>Unrecognized file: rewritten as is.</summary>
    private byte[]? _unparsed;

    private MapEventFile(int generation)
    {
        Generation = generation;
    }

    /// <summary>True if the file was parsed; otherwise its original bytes are kept unchanged.</summary>
    public bool IsParsed
    {
        get
        {
            return _unparsed is null;
        }
    }

    /// <summary>Returns the events of the given kind.</summary>
    public IEnumerable<MapEvent> OfKind(MapEventKind kind)
    {
        return Events.Where(e => e.Kind == kind);
    }

    /// <summary>Maximum number of events of one type that the format can store (Gen 5: one byte).</summary>
    public int FormatLimit
    {
        get
        {
            return Generation == 5 ? 255 : 1000;
        }
    }

    /// <summary>Adds an event at the end of its section (the numbers of the others do not change).</summary>
    public void Add(MapEvent e)
    {
        if (!IsParsed)
        {
            throw new InvalidOperationException("Fichier d'événements non reconnu : modification impossible.");
        }

        if (e.Generation != Generation || e.Raw.Length != EntrySize(Generation, e.Kind))
        {
            throw new ArgumentException("Événement d'un autre format.", nameof(e));
        }

        if (OfKind(e.Kind).Count() >= FormatLimit)
        {
            throw new InvalidOperationException("Trop d'événements de ce type dans la carte.");
        }

        Events.Add(e);
        Renumber();
    }

    /// <summary>Removes an event; the following ones in the same section are renumbered.</summary>
    public bool Remove(MapEvent e)
    {
        bool wasRemoved = Events.Remove(e);
        if (wasRemoved)
        {
            Renumber();
        }

        return wasRemoved;
    }

    private void Renumber()
    {
        int[] next = new int[4];
        foreach (MapEvent e in Events)
        {
            e.Index = next[(int)e.Kind]++;
        }
    }

    /// <summary>Returns the size in bytes of an event entry for a generation and event kind.</summary>
    public static int EntrySize(int generation, MapEventKind kind)
    {
        return (generation == 5 ? s_gen5Sizes : s_gen4Sizes)[(int)kind];
    }

    /// <summary>Parses an event file of the given generation, keeping the raw bytes if it cannot be parsed.</summary>
    public static MapEventFile Parse(byte[] d, int generation)
    {
        var file = new MapEventFile(generation);
        try
        {
            if (generation == 5)
            {
                file.ReadGen5(d);
            }
            else
            {
                file.ReadGen4(d);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
        {
            file.Events.Clear();
            file._unparsed = (byte[])d.Clone();
        }

        return file;
    }

    private void ReadGen4(byte[] d)
    {
        int o = 0;
        for (int k = 0; k < 4; k++)
        {
            if (o + 4 > d.Length)
            {
                throw new InvalidDataException("Fichier d'événements incomplet.");
            }

            long n = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
            int size = s_gen4Sizes[k];
            o += 4;
            if (n > 1000 || o + n * size > d.Length)
            {
                throw new InvalidDataException("Nombre d'événements invalide.");
            }

            for (int i = 0; i < n; i++)
            {
                Events.Add(new MapEvent((MapEventKind)k, 4, i, d.AsSpan(o + i * size, size).ToArray()));
            }

            o += (int)n * size;
        }

        _trailer = d.AsSpan(o).ToArray();
    }

    private void ReadGen5(byte[] d)
    {
        if (d.Length < 8)
        {
            throw new InvalidDataException("Fichier d'événements incomplet.");
        }

        int o = 8;
        for (int k = 0; k < 4; k++)
        {
            int n = d[4 + k];
            int size = s_gen5Sizes[k];
            if (o + n * size > d.Length)
            {
                throw new InvalidDataException("Nombre d'événements invalide.");
            }

            for (int i = 0; i < n; i++)
            {
                Events.Add(new MapEvent((MapEventKind)k, 5, i, d.AsSpan(o + i * size, size).ToArray()));
            }

            o += n * size;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(d) != o - 4)
        {
            throw new InvalidDataException("Taille d'en-tête inattendue.");
        }

        _trailer = d.AsSpan(o).ToArray();
    }

    /// <summary>Returns the event file as bytes, or the original bytes if it could not be parsed.</summary>
    public byte[] ToBytes()
    {
        if (_unparsed is not null)
        {
            return (byte[])_unparsed.Clone();
        }

        var output = new MemoryStream();
        Span<byte> word = stackalloc byte[4];
        if (Generation == 5)
        {
            int body = 4 + Events.Sum(e => e.Raw.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)body);
            output.Write(word);
            for (int k = 0; k < 4; k++)
            {
                output.WriteByte((byte)OfKind((MapEventKind)k).Count());
            }

            for (int k = 0; k < 4; k++)
            {
                foreach (MapEvent e in OfKind((MapEventKind)k))
                {
                    output.Write(e.Raw);
                }
            }
        }
        else
        {
            for (int k = 0; k < 4; k++)
            {
                var list = OfKind((MapEventKind)k).ToList();
                BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)list.Count);
                output.Write(word);
                foreach (MapEvent e in list)
                {
                    output.Write(e.Raw);
                }
            }
        }

        output.Write(_trailer);
        return output.ToArray();
    }
}
