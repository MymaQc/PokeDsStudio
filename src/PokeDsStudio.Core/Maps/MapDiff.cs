using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Maps;

/// <summary>Comparison of map events (moved positions) for the Comparison tab.</summary>
public static class MapDiff
{
    /// <summary>Compares the map events of two projects and returns an entry for each event that moved.</summary>
    public static IEnumerable<DiffEntry> Compare(RomProject original, RomProject current)
    {
        if (!MapWorld.IsSupported(current) || !MapWorld.IsSupported(original))
        {
            yield break;
        }

        Narc a = original.GetNarc(GameFile.MapEvents);
        Narc b = current.GetNarc(GameFile.MapEvents);
        MapWorld? world = null;
        Narc la = original.GetNarc(GameFile.MapLand);
        Narc lb = current.GetNarc(GameFile.MapLand);
        for (int f = 0; f < Math.Min(la.Count, lb.Count); f++)
        {
            if (la[f].AsSpan().SequenceEqual(lb[f]))
            {
                continue;
            }

            (MapTerrain? t1, MapTerrain? t2) = (MapTerrain.Parse(la[f], current.Game.Generation), MapTerrain.Parse(lb[f], current.Game.Generation));
            List<string> tiles = t1 is null || t2 is null || t1.Raw.Length != t2.Raw.Length ? []
                : Enumerable.Range(0, t1.Raw.Length).Where(i => t1.Raw[i] != t2.Raw[i])
                    .Select(i => $"Case ({i % t1.Width}, {i / t1.Width}) du bloc : {(t2.Kinds[i] == TileKind.Door ? "devient un passage" : "modifiée")}").ToList();
            yield return new DiffEntry($"Terrain n°{f}", tiles.Count > 0 ? tiles : ["Fichier modifié"]);
        }

        for (int f = 0; f < Math.Min(a.Count, b.Count); f++)
        {
            if (a[f].AsSpan().SequenceEqual(b[f]))
            {
                continue;
            }

            world ??= MapWorld.Load(current);
            var before = MapEventFile.Parse(a[f], current.Game.Generation);
            var after = MapEventFile.Parse(b[f], current.Game.Generation);
            var changes = new List<string>();
            for (int k = 0; k < 4; k++)
            {
                var kind = (MapEventKind)k;
                var bl = before.OfKind(kind).ToList();
                var al = after.OfKind(kind).ToList();
                // NPCs: paired by their number (stable); others: by rank within their section.
                List<(MapEvent X, MapEvent?)> pairs = kind == MapEventKind.Npc
                    ? bl.Select(x => (x, al.FirstOrDefault(y => y.NpcId == x.NpcId))).ToList()
                    : bl.Select((x, i) => (x, i < al.Count ? al[i] : null)).ToList();
                foreach ((MapEvent x, MapEvent? y) in pairs)
                {
                    if (y is null)
                    {
                        changes.Add($"{Label(x)} supprimé ({x.X}, {x.Y})");
                    }
                    else if (!x.Raw.AsSpan().SequenceEqual(y.Raw))
                    {
                        changes.Add(x.X != y.X || x.Y != y.Y
                            ? $"{Label(x)} : ({x.X}, {x.Y}) → ({y.X}, {y.Y})"
                            : $"{Label(x)} : données modifiées");
                    }
                }

                IEnumerable<MapEvent> added = kind == MapEventKind.Npc
                    ? al.Where(y => bl.All(x => x.NpcId != y.NpcId))
                    : al.Skip(bl.Count);
                foreach (MapEvent y in added)
                {
                    changes.Add($"{Label(y)} ajouté en ({y.X}, {y.Y})");
                }
            }

            List<string> places = world?.Headers.Where(h => h.EventFile == f).Select(h => world.LocationName(h)).Distinct().ToList() ?? [];
            string title = places.Count > 0 ? $"{string.Join(", ", places)} (événements n°{f})" : $"Événements n°{f}";
            yield return new DiffEntry(title, changes.Count > 0 ? changes : ["Fichier modifié"]);
        }
    }

    private static string Label(MapEvent e)
    {
        return e.Kind switch
        {
            MapEventKind.Npc when e.Script is >= 7000 and < 8000 => $"Poké Ball n°{e.Script - 7000} (personnage n°{e.NpcId})",
            MapEventKind.Npc => $"Personnage n°{e.NpcId}",
            MapEventKind.Sign when e.Script is >= 8000 and < 9000 => $"Objet caché n°{e.Script - 8000}",
            MapEventKind.Sign => $"Panneau n°{e.Index}",
            MapEventKind.Warp => $"Téléporteur n°{e.Index}",
            _ => $"Déclencheur n°{e.Index}",
        };
    }
}
