using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Maps;

/// <summary>Area displayed for a map: rectangle of 32×32-tile blocks taken from its matrix.</summary>
public sealed class MapLayout
{
    /// <summary>Size in tiles of a matrix block side, 32.</summary>
    public const int BlockSize = 32;

    /// <summary>Matrix the layout is taken from.</summary>
    public required MapMatrix Matrix { get; init; }

    /// <summary>Index of the matrix in the matrix archive.</summary>
    public int MatrixIndex { get; init; }

    /// <summary>First displayed block (coordinates in the matrix).</summary>
    public int BlockX { get; init; }

    /// <summary>Row of the first block of the area in the matrix.</summary>
    public int BlockY { get; init; }

    /// <summary>Width of the area in blocks.</summary>
    public int BlocksWide { get; init; }

    /// <summary>Height of the area in blocks.</summary>
    public int BlocksHigh { get; init; }

    /// <summary>Blocks that belong to the map (the other blocks of the rectangle are neighbors).</summary>
    public required bool[] Own { get; init; }

    /// <summary>Width of the area in tiles.</summary>
    public int TilesWide
    {
        get
        {
            return BlocksWide * BlockSize;
        }
    }

    /// <summary>Height of the area in tiles.</summary>
    public int TilesHigh
    {
        get
        {
            return BlocksHigh * BlockSize;
        }
    }

    /// <summary>Origin of the area in event coordinates (tiles from the matrix origin).</summary>
    public int OriginX
    {
        get
        {
            return BlockX * BlockSize;
        }
    }

    /// <summary>Y coordinate in tiles of the top edge of the area, in matrix coordinates.</summary>
    public int OriginY
    {
        get
        {
            return BlockY * BlockSize;
        }
    }

    /// <summary>Returns the terrain block number at a position of the area, in blocks, or -1 if empty.</summary>
    public int MapAt(int bx, int by)
    {
        return Matrix.MapAt(BlockX + bx, BlockY + by);
    }

    /// <summary>True if the block at a position of the area belongs to the map itself.</summary>
    public bool IsOwn(int bx, int by)
    {
        return Own[by * BlocksWide + bx];
    }

    /// <summary>True if the tile position, in matrix coordinates, is inside the area.</summary>
    public bool Contains(int x, int y)
    {
        return x >= OriginX && y >= OriginY && x < OriginX + TilesWide && y < OriginY + TilesHigh;
    }
}

/// <summary>
/// Access to the maps of a ROM: headers, location names, matrices, terrain and events (cached).
/// Events are editable (and so are the tiles of created passages, see MapWorld.Passages.cs); <see cref="SaveEvents"/>
/// rewrites the changed files into the archive. </summary>
public sealed partial class MapWorld
{
    /// <summary>Maximum size (in blocks) of the area displayed for a map.</summary>
    private const int MaxBlocks = 12;

    private readonly RomProject _project;
    private readonly Dictionary<int, MapMatrix?> _matrices = [];
    private readonly Dictionary<int, MapTerrain?> _terrain = [];
    private readonly Dictionary<int, (MapEventFile File, byte[] Original)> _events = [];

    /// <summary>Map headers of the ROM.</summary>
    public IReadOnlyList<MapHeader> Headers { get; }

    /// <summary>Location names of the ROM.</summary>
    public IReadOnlyList<string> LocationNames { get; }

    /// <summary>Game generation of the ROM, 4 or 5.</summary>
    public int Generation
    {
        get
        {
            return _project.Game.Generation;
        }
    }

    /// <summary>Number of map event files.</summary>
    public int EventFileCount { get; }

    /// <summary>Number of map matrices.</summary>
    public int MatrixCount { get; }

    private MapWorld(RomProject project)
    {
        _project = project;
        Headers = MapHeaders.Load(project);
        LocationNames = EncounterLocations.LoadLocationNames(project);
        EventFileCount = project.GetNarc(GameFile.MapEvents).Count;
        MatrixCount = project.GetNarc(GameFile.MapMatrices).Count;
    }

    /// <summary>Returns true if the ROM has map events, matrices and terrain.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Has(GameFile.MapEvents) && p.Has(GameFile.MapMatrices) && p.Has(GameFile.MapLand);
    }

    /// <summary>Maps of the ROM, or null if the game is not supported.</summary>
    public static MapWorld? Load(RomProject p)
    {
        if (!IsSupported(p))
        {
            return null;
        }

        var world = new MapWorld(p);
        return world.Headers.Count == 0 ? null : world;
    }

    /// <summary>Returns the location name of a map header, or a placeholder if it is missing.</summary>
    public string LocationName(MapHeader h)
    {
        return h.LocationName >= 0 && h.LocationName < LocationNames.Count && LocationNames[h.LocationName].Trim() is { Length: > 0 } n
            ? n : $"Lieu n°{h.LocationName}";
    }

    /// <summary>Returns the header at an index, or null if out of range.</summary>
    public MapHeader? Header(int index)
    {
        return index >= 0 && index < Headers.Count ? Headers[index] : null;
    }

    /// <summary>Returns the matrix at an index, cached, or null if out of range or unreadable.</summary>
    public MapMatrix? GetMatrix(int index)
    {
        if (_matrices.TryGetValue(index, out MapMatrix? m))
        {
            return m;
        }

        Narc narc = _project.GetNarc(GameFile.MapMatrices);
        try
        {
            m = index >= 0 && index < narc.Count ? MapMatrix.Parse(narc[index], Generation) : null;
        }
        catch (InvalidDataException)
        {
            m = null;
        }

        _matrices[index] = m;
        return m;
    }

    /// <summary>Returns the terrain of a land file, cached, or null if out of range or unreadable.</summary>
    public MapTerrain? GetTerrain(int landFile)
    {
        if (_terrain.TryGetValue(landFile, out MapTerrain? t))
        {
            return t;
        }

        Narc narc = _project.GetNarc(GameFile.MapLand);
        t = landFile >= 0 && landFile < narc.Count ? MapTerrain.Parse(narc[landFile], Generation) : null;
        _terrain[landFile] = t;
        return t;
    }

    /// <summary>Events of a file (same instance on every call, so that modifications are shared).</summary>
    public MapEventFile? GetEvents(int file)
    {
        if (_events.TryGetValue(file, out (MapEventFile File, byte[] Original) e))
        {
            return e.File;
        }

        Narc narc = _project.GetNarc(GameFile.MapEvents);
        if (file < 0 || file >= narc.Count)
        {
            return null;
        }

        byte[] data = narc[file];
        var parsed = MapEventFile.Parse(data, Generation);
        _events[file] = (parsed, data.ToArray());
        return parsed;
    }

    /// <summary>True if the event file differs from the original bytes.</summary>
    public bool IsModified(int file)
    {
        return _events.TryGetValue(file, out (MapEventFile File, byte[] Original) e) && !e.File.ToBytes().AsSpan().SequenceEqual(e.Original);
    }

    /// <summary>Number of event files that were modified.</summary>
    public int ModifiedCount
    {
        get
        {
            return _events.Keys.Count(IsModified);
        }
    }

    /// <summary>Rewrites the modified event files into the archive; returns their number.</summary>
    public int SaveEvents()
    {
        Narc narc = _project.GetNarc(GameFile.MapEvents);
        int changed = 0;
        foreach ((int file, (MapEventFile? events, byte[]? original)) in _events.ToList())
        {
            byte[] data = events.ToBytes();
            if (data.AsSpan().SequenceEqual(original))
            {
                continue;
            }

            narc[file] = data;
            _events[file] = (events, data);
            changed++;
        }

        if (changed > 0)
        {
            _project.MarkDirty(GameFile.MapEvents);
        }

        SavePanels();
        return changed;
    }

    // ------------------------------------------------------------------ Add, delete, move

    private int[]? _maxPerMap;

    /// <summary>
    /// Largest number of events of this type in a map of the original game: this limit is never exceeded
    /// (the game reserves a fixed slot per map for its characters, signposts…).
    /// </summary>
    public int MaxPerMap(MapEventKind kind)
    {
        if (_maxPerMap is null)
        {
            int[] max = new int[4];
            Narc narc = _project.GetNarc(GameFile.MapEvents);
            for (int f = 0; f < narc.Count; f++)
            {
                // Original files (before modification): kept copy, or the archive if the file was not opened.
                var file = MapEventFile.Parse(_events.TryGetValue(f, out (MapEventFile File, byte[] Original) e) ? e.Original : narc[f], Generation);
                for (int k = 0; k < 4; k++)
                {
                    max[k] = Math.Max(max[k], file.OfKind((MapEventKind)k).Count());
                }
            }

            _maxPerMap = max;
        }

        return _maxPerMap[(int)kind];
    }

    /// <summary>Can another event of this type still be added to this file?</summary>
    public bool CanAdd(int file, MapEventKind kind)
    {
        return GetEvents(file) is { IsParsed: true } ev && ev.OfKind(kind).Count() < Math.Min(MaxPerMap(kind), ev.FormatLimit);
    }

    /// <summary>Map headers that use this event file.</summary>
    private HashSet<int> HeadersUsing(int file)
    {
        return Headers.Where(h => h.EventFile == file).Select(h => h.Index).ToHashSet();
    }

    /// <summary>Warps (of all maps) whose arrival is warp <paramref name="warpIndex"/> of this file.</summary>
    public List<(int File, MapEvent Warp)> IncomingWarps(int file, int warpIndex)
    {
        HashSet<int> headers = HeadersUsing(file);
        var list = new List<(int, MapEvent)>();
        for (int f = 0; f < EventFileCount; f++)
        {
            if (GetEvents(f) is { } ev)
            {
                foreach (MapEvent w in ev.OfKind(MapEventKind.Warp))
                {
                    if (headers.Contains(w.DestinationHeader) && w.DestinationWarp == warpIndex)
                    {
                        list.Add((f, w));
                    }
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Deletes an event. A warp that other warps arrive at cannot be deleted
    /// (they would lead nowhere); arrivals at the following warps are renumbered.
    /// </summary>
    public void RemoveEvent(int file, MapEvent e)
    {
        MapEventFile ev = GetEvents(file) ?? throw new ArgumentOutOfRangeException(nameof(file));
        if (!ev.Events.Contains(e))
        {
            throw new ArgumentException("Événement absent de ce fichier.", nameof(e));
        }

        if (e.Kind == MapEventKind.Warp)
        {
            var incoming = IncomingWarps(file, e.Index).Where(x => !ReferenceEquals(x.Warp, e)).ToList();
            // Two-way passage whose other end has no other use: both go together.
            if (incoming is [var (otherFile, other2)] && IsPassagePair(file, e, otherFile, other2))
            {
                (other2.DestinationHeader, other2.DestinationWarp) = (Headers.First(h => h.EventFile == otherFile).Index, other2.Index);
                RemoveEvent(file, e);
                RemoveEvent(otherFile, other2);
                return;
            }

            if (incoming.Count > 0)
            {
                throw new InvalidOperationException(
                    $"{incoming.Count} téléporteur(s) arrivent sur celui-ci (ex. fichier d'événements n°{incoming[0].File}) : " +
                    "changez d'abord leur arrivée, sinon le jeu se bloquerait en les empruntant.");
            }

            HashSet<int> headers = HeadersUsing(file);
            for (int f = 0; f < EventFileCount; f++)
            {
                if (GetEvents(f) is { } other)
                {
                    foreach (MapEvent w in other.OfKind(MapEventKind.Warp))
                    {
                        if (headers.Contains(w.DestinationHeader) && w.DestinationWarp > e.Index)
                        {
                            w.DestinationWarp--;
                        }
                    }
                }
            }

            RemovePanel(e);
        }

        ev.Remove(e);
    }

    /// <summary>Copy of an event placed at (x, y) in the same map (new NPC number).</summary>
    public MapEvent DuplicateEvent(int file, MapEvent e, int x, int y)
    {
        MapEventFile ev = GetEvents(file) ?? throw new ArgumentOutOfRangeException(nameof(file));
        if (!CanAdd(file, e.Kind))
        {
            throw new InvalidOperationException($"Pas plus de {MaxPerMap(e.Kind)} événements de ce type par carte (limite du jeu d'origine).");
        }

        MapEvent copy = e.Clone();
        Place(ev, copy, x, y);
        return copy;
    }

    /// <summary>
    /// Moves an event (Poké Ball, hidden item, character…) to another map: it keeps its script and its
    /// flag (an item can only be picked up once), takes a free NPC number and the height of the destination map.
    /// </summary>
    public MapEvent MoveEventToMap(int fromFile, MapEvent e, int toFile, int x, int y)
    {
        if (e.Kind == MapEventKind.Warp)
        {
            throw new InvalidOperationException("Un téléporteur ne peut pas changer de carte (d'autres téléporteurs y arrivent).");
        }

        MapEventFile source = GetEvents(fromFile) ?? throw new ArgumentOutOfRangeException(nameof(fromFile));
        MapEventFile target = GetEvents(toFile) ?? throw new ArgumentOutOfRangeException(nameof(toFile));
        if (!source.Events.Contains(e))
        {
            throw new ArgumentException("Événement absent du fichier d'origine.", nameof(e));
        }

        if (fromFile == toFile)
        {
            e.X = x;
            e.Y = y;
            return e;
        }

        if (!CanAdd(toFile, e.Kind))
        {
            throw new InvalidOperationException($"Pas plus de {MaxPerMap(e.Kind)} événements de ce type par carte (limite du jeu d'origine).");
        }

        MapEvent moved = e.Clone();
        // Height: that of the nearest event of the same type in the destination map.
        MapEvent? near = target.OfKind(e.Kind).Where(o => o.CanMove)
            .OrderBy(o => Math.Abs(o.X - x) + Math.Abs(o.Y - y)).FirstOrDefault();
        if (near is not null)
        {
            moved.CopyHeightFrom(near);
        }

        source.Remove(e);
        Place(target, moved, x, y);
        return moved;
    }

    private static void Place(MapEventFile ev, MapEvent e, int x, int y)
    {
        if (e.Kind == MapEventKind.Npc)
        {
            e.NpcId = ev.OfKind(MapEventKind.Npc).Select(n => n.NpcId).DefaultIfEmpty(-1).Max() + 1;
        }

        if (e.CanMove)
        {
            e.X = x;
            e.Y = y;
        }

        ev.Add(e);
    }

    /// <summary>Pickable items of all maps: Poké Balls (script 7000+n) and hidden items (8000+n).</summary>
    public List<(int File, MapEvent Event)> FieldItemEvents()
    {
        var list = new List<(int, MapEvent)>();
        for (int f = 0; f < EventFileCount; f++)
        {
            if (GetEvents(f) is { IsParsed: true } ev)
            {
                foreach (MapEvent e in ev.Events)
                {
                    if (e.Kind == MapEventKind.Npc && e.Script is >= 7000 and < 8000
                        || e.Kind == MapEventKind.Sign && e.Script is >= 8000 and < 9000)
                    {
                        list.Add((f, e));
                    }
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Area to display for a map: the blocks of its matrix that are assigned to it (large matrices
    /// with headers) or the whole matrix; failing that, the blocks that contain its events.
    /// </summary>
    public MapLayout? GetLayout(MapHeader h)
    {
        MapMatrix? m = GetMatrix(h.Matrix);
        if (m is null || m.Width == 0 || m.Height == 0)
        {
            return null;
        }

        var blocks = new List<(int X, int Y)>();
        for (int y = 0; y < m.Height; y++)
        {
            for (int x = 0; x < m.Width; x++)
            {
                if (m.MapAt(x, y) >= 0 && (!m.HasHeaders || m.HeaderAt(x, y) == h.Index))
                {
                    blocks.Add((x, y));
                }
            }
        }

        if (blocks.Count == 0 && GetEvents(h.EventFile) is { } ev)
        {
            foreach (MapEvent e in ev.Events.Where(e => e.CanMove))
            {
                (int, int) b = (e.X / MapLayout.BlockSize, e.Y / MapLayout.BlockSize);
                if (b.Item1 < m.Width && b.Item2 < m.Height && !blocks.Contains(b))
                {
                    blocks.Add(b);
                }
            }
        }

        if (blocks.Count == 0)
        {
            for (int y = 0; y < Math.Min(m.Height, MaxBlocks); y++)
            {
                for (int x = 0; x < Math.Min(m.Width, MaxBlocks); x++)
                {
                    if (m.MapAt(x, y) >= 0)
                    {
                        blocks.Add((x, y));
                    }
                }
            }
        }

        if (blocks.Count == 0)
        {
            return null;
        }

        int x0 = blocks.Min(b => b.X);
        int y0 = blocks.Min(b => b.Y);
        int x1 = Math.Min(blocks.Max(b => b.X), x0 + MaxBlocks - 1);
        int y1 = Math.Min(blocks.Max(b => b.Y), y0 + MaxBlocks - 1);
        int w = x1 - x0 + 1;
        int hgt = y1 - y0 + 1;
        bool[] own = new bool[w * hgt];
        foreach ((int bx, int by) in blocks)
        {
            if (bx <= x1 && by <= y1)
            {
                own[(by - y0) * w + bx - x0] = true;
            }
        }

        return new MapLayout
        {
            Matrix = m,
            MatrixIndex = h.Matrix,
            BlockX = x0,
            BlockY = y0,
            BlocksWide = w,
            BlocksHigh = hgt,
            Own = own,
        };
    }
}
