using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Maps;

/// <summary>
/// Creation of passages: two warps linked to each other, placed on any walkable tile.
/// <list type="bullet">
/// <item>Gen 4: the game only uses a warp if the tile is a door, stairs, etc. The tile therefore gets the
/// "warp panel" behavior (0x67) used by the original games.</item>
/// <item>Gen 5: the direction and the transition are in the warp (direction 0 = any, transition 6 = panel);
/// the terrain does not change.</item>
/// </list>
/// The tiles follow the warp if it is moved afterwards, and return to their original state if it is deleted.
/// </summary>
public sealed partial class MapWorld
{
    private const int WarpPanel = 0x67;

    /// <summary>Warps whose tile must become a panel (Gen 4).</summary>
    private readonly HashSet<MapEvent> _panels = [];
    private readonly Dictionary<MapEvent, int> _panelFiles = [];

    /// <summary>Warps created as a pair since the editor was opened.</summary>
    private readonly HashSet<MapEvent> _created = [];

    /// <summary>Terrains touched by a panel, as they were before the editor was opened.</summary>
    private readonly Dictionary<int, byte[]> _landOriginals = [];

    /// <summary>
    /// Creates a two-way passage between (x1, y1) of map <paramref name="from"/> and (x2, y2) of map
    /// <paramref name="to"/>; returns the two warps.
    /// </summary>
    public (MapEvent From, MapEvent To) CreatePassage(MapHeader from, int x1, int y1, MapHeader to, int x2, int y2)
    {
        foreach ((MapHeader h, int x, int y) in new[] { (from, x1, y1), (to, x2, y2) })
        {
            if (GetEvents(h.EventFile) is not { IsParsed: true } ev)
            {
                throw new InvalidOperationException($"{LocationName(h)} : événements illisibles.");
            }

            if (ev.OfKind(MapEventKind.Warp).Any(w => w.CanMove && w.X == x && w.Y == y))
            {
                throw new InvalidOperationException($"{LocationName(h)} : il y a déjà un téléporteur en ({x}, {y}).");
            }

            if (Generation == 4 && LandTile(h, x, y) is null)
            {
                throw new InvalidOperationException($"{LocationName(h)} : la case ({x}, {y}) n'a pas de terrain.");
            }
        }

        int extra = from.EventFile == to.EventFile ? 1 : 0;
        foreach (MapHeader h in new[] { from, to })
        {
            if (GetEvents(h.EventFile)!.OfKind(MapEventKind.Warp).Count() + extra >= MaxPerMap(MapEventKind.Warp))
            {
                throw new InvalidOperationException(
                    $"{LocationName(h)} : pas plus de {MaxPerMap(MapEventKind.Warp)} téléporteurs par carte (limite du jeu d'origine).");
            }
        }

        MapEvent a = AddWarp(from.EventFile, x1, y1);
        MapEvent b = AddWarp(to.EventFile, x2, y2);
        (a.DestinationHeader, a.DestinationWarp) = (to.Index, b.Index);
        (b.DestinationHeader, b.DestinationWarp) = (from.Index, a.Index);
        _created.UnionWith([a, b]);
        return (a, b);
    }

    private MapEvent AddWarp(int file, int x, int y)
    {
        MapEventFile ev = GetEvents(file)!;
        byte[] raw = new byte[MapEventFile.EntrySize(Generation, MapEventKind.Warp)];
        if (Generation == 5)
        {
            // Direction 0 (any), transition 6 (panel); height of the nearest warp; 1×1 tile.
            raw[5] = 6;
            MapEvent? near = ev.OfKind(MapEventKind.Warp).Where(w => w.CanMove).OrderBy(w => Math.Abs(w.X - x) + Math.Abs(w.Y - y)).FirstOrDefault();
            near?.Raw.AsSpan(10, 2).CopyTo(raw.AsSpan(10));
            foreach (int o in new[] { 8, 12 })
            {
                raw[o] = 8;
            }

            raw[14] = raw[16] = 1;
            raw[18] = near?.Raw[18] ?? 0;
            raw[19] = near?.Raw[19] ?? 0;
        }

        var warp = new MapEvent(MapEventKind.Warp, Generation, 0, raw) { X = x, Y = y };
        ev.Add(warp);
        if (Generation == 4)
        {
            SetPanel(file, warp);
        }

        return warp;
    }

    /// <summary>Two warps created together, linked to each other, with no other arrival on the second.</summary>
    private bool IsPassagePair(int file, MapEvent a, int otherFile, MapEvent b)
    {
        return _created.Contains(a) && _created.Contains(b)
            && IncomingWarps(otherFile, b.Index) is [var (_, back)] && ReferenceEquals(back, a) && a.DestinationWarp == b.Index && file >= 0;
    }

    /// <summary>
    /// Gen 4: true if walking onto this warp's tile triggers it (door, stairs, panel…). Otherwise, it only serves
    /// as an arrival point. Gen 5: always true (the direction is in the warp).
    /// </summary>
    public bool IsWarpActive(int file, MapEvent warp)
    {
        if (Generation == 5 || _panels.Contains(warp))
        {
            return true;
        }

        return Tile(file, warp) is not { } t || GetTerrain(t.Land) is not { } terrain
            || terrain.KindAt(t.X, t.Y) == TileKind.Door;
    }

    /// <summary>Gen 4: the warp's tile becomes a warp panel (it follows the warp if moved).</summary>
    public void SetPanel(int file, MapEvent warp)
    {
        if (Generation != 4 || warp.Kind != MapEventKind.Warp)
        {
            return;
        }

        _panels.Add(warp);
        _panelFiles[warp] = file;
    }

    private void RemovePanel(MapEvent warp)
    {
        _panels.Remove(warp);
        _panelFiles.Remove(warp);
    }

    private (int Land, int X, int Y)? Tile(int file, MapEvent e)
    {
        return Headers.Where(h => h.EventFile == file).Select(h => LandTile(h, e.X, e.Y)).FirstOrDefault(t => t is not null);
    }

    private (int Land, int X, int Y)? LandTile(MapHeader h, int x, int y)
    {
        if (x < 0 || y < 0 || GetMatrix(h.Matrix) is not { } m || x / MapLayout.BlockSize >= m.Width || y / MapLayout.BlockSize >= m.Height)
        {
            return null;
        }

        int land = m.MapAt(x / MapLayout.BlockSize, y / MapLayout.BlockSize);
        return land >= 0 && GetTerrain(land) is not null ? (land, x % MapLayout.BlockSize, y % MapLayout.BlockSize) : null;
    }

    /// <summary>Writes the panels into the terrains (starting again from their original state, to erase the old
    /// positions).</summary>
    private int SavePanels()
    {
        if (_panels.Count == 0 && _landOriginals.Count == 0)
        {
            return 0;
        }

        Narc narc = _project.GetNarc(GameFile.MapLand);
        ILookup<int, (int Land, int X, int Y)> wanted = _panels.Select(w => Tile(_panelFiles[w], w)).OfType<(int Land, int X, int Y)>().ToLookup(t => t.Land);
        int changed = 0;
        foreach (int land in wanted.Select(g => g.Key).Union(_landOriginals.Keys).ToList())
        {
            if (!_landOriginals.TryGetValue(land, out byte[]? original))
            {
                _landOriginals[land] = original = narc[land].ToArray();
            }

            byte[] data = original.ToArray();
            foreach ((int _, int x, int y) in wanted[land])
            {
                MapTerrain.SetBehavior(data, x, y, WarpPanel);
            }

            if (data.AsSpan().SequenceEqual(narc[land]))
            {
                continue;
            }

            narc[land] = data;
            _terrain.Remove(land);
            changed++;
        }

        if (changed > 0)
        {
            _project.MarkDirty(GameFile.MapLand);
        }

        return changed;
    }
}
