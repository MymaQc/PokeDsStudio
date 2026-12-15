using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

public class MapTests
{
    private static string? Rom(string name)
    {
        var dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        var path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    /// <summary>Index of the starting town's name (US versions) and minimum number of headers.</summary>
    public static TheoryData<string, int, int> Games => new()
    {
        { "diamond", 1, 500 },     // Twinleaf Town
        { "heartgold", 126, 500 }, // New Bark Town
        { "black", 4, 400 },       // Nuvema Town
        { "black2", 117, 500 },    // Aspertia City
    };

    [Theory]
    [MemberData(nameof(Games))]
    public void EventFiles_RoundTripByteForByte(string rom, int startTown, int minHeaders)
    {
        _ = startTown;
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        Assert.NotNull(world);
        Assert.True(world.Headers.Count >= minHeaders, $"{world.Headers.Count} headers");
        var narc = p.GetNarc(GameFile.MapEvents);
        int parsed = 0;
        for (int i = 0; i < narc.Count; i++)
        {
            var file = MapEventFile.Parse(narc[i], p.Game.Generation);
            Assert.Equal(narc[i], file.ToBytes());
            if (file.IsParsed)
                parsed++;
        }
        // A few empty or dummy files are tolerated.
        Assert.True(parsed >= narc.Count * 95 / 100, $"{parsed}/{narc.Count} fichiers lus");
    }

    /// <summary>The town itself (interiors have the same location name): the header placed in the world
    /// matrix.</summary>
    private static MapHeader StartTown(MapWorld world, int location) =>
        world.Headers.Where(h => h.LocationName == location)
            .First(h => world.GetMatrix(h.Matrix) is { HasHeaders: true } m && m.Headers!.Contains(h.Index));

    [Theory]
    [MemberData(nameof(Games))]
    public void StartTown_HasPlausibleEvents(string rom, int startTown, int minHeaders)
    {
        _ = minHeaders;
        if (Rom(rom) is not { } path)
            return;
        var world = MapWorld.Load(RomProject.Open(path))!;
        var header = StartTown(world, startTown);
        var events = world.GetEvents(header.EventFile)!;
        Assert.True(events.IsParsed);
        int npcs = events.OfKind(MapEventKind.Npc).Count();
        int warps = events.OfKind(MapEventKind.Warp).Count();
        Assert.InRange(npcs, 3, 40);
        Assert.InRange(warps, 2, 20);

        var layout = world.GetLayout(header)!;
        Assert.NotNull(layout);
        Assert.InRange(layout.BlocksWide * layout.BlocksHigh, 1, 6);
        // Events "on the grid" are inside the displayed area (except possibly an NPC posted in a neighbor's area).
        var outside = events.Events.Where(e => e.CanMove && !layout.Contains(e.X, e.Y)).ToList();
        Assert.True(outside.Count <= 1, string.Join(", ", outside.Select(e => $"{e.Kind} {e.Index} en ({e.X}, {e.Y})")));

        // NPCs are on walkable tiles (no obstacle under a stationary character).
        var terrain = Enumerable.Range(0, layout.BlocksWide * layout.BlocksHigh)
            .Select(i => world.GetTerrain(layout.MapAt(i % layout.BlocksWide, i / layout.BlocksWide))).ToList();
        Assert.All(terrain, t => Assert.NotNull(t));
        int onFloor = 0;
        foreach (var npc in events.OfKind(MapEventKind.Npc).Where(e => e.CanMove && layout.Contains(e.X, e.Y)))
        {
            int lx = npc.X - layout.OriginX, ly = npc.Y - layout.OriginY;
            var t = terrain[ly / 32 * layout.BlocksWide + lx / 32]!;
            if (t.KindAt(lx % 32, ly % 32) != TileKind.Obstacle)
                onFloor++;
        }
        Assert.True(onFloor >= npcs * 3 / 4, $"{onFloor}/{npcs} NPCs on a walkable tile");
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Warps_PointToExistingMaps(string rom, int startTown, int minHeaders)
    {
        _ = (startTown, minHeaders);
        if (Rom(rom) is not { } path)
            return;
        var world = MapWorld.Load(RomProject.Open(path))!;
        int total = 0, valid = 0;
        foreach (var h in world.Headers.DistinctBy(h => h.EventFile))
        {
            foreach (var w in world.GetEvents(h.EventFile)?.OfKind(MapEventKind.Warp) ?? [])
            {
                total++;
                if (world.Header(w.DestinationHeader) is { } dest
                    && world.GetEvents(dest.EventFile) is { } destEvents
                    && w.DestinationWarp < destEvents.OfKind(MapEventKind.Warp).Count())
                    valid++;
            }
        }
        Assert.True(total > 300, $"{total} warps");
        Assert.True(valid >= total * 95 / 100, $"{valid}/{total} valid warps");
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public void Terrain_HasGrassWaterAndObstacles(string rom)
    {
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        var counts = new Dictionary<TileKind, int>();
        int land = p.GetNarc(GameFile.MapLand).Count, read = 0;
        for (int i = 0; i < land; i++)
        {
            if (world.GetTerrain(i) is not { } t)
                continue;
            read++;
            foreach (var k in t.Kinds)
                counts[k] = counts.GetValueOrDefault(k) + 1;
        }
        Assert.True(read >= land * 9 / 10, $"{read}/{land} blocs lus");
        Assert.True(counts.GetValueOrDefault(TileKind.Grass) > 1000);
        Assert.True(counts.GetValueOrDefault(TileKind.Water) > 1000);
        Assert.True(counts.GetValueOrDefault(TileKind.Obstacle) > counts.GetValueOrDefault(TileKind.Grass));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void MovingAnNpc_IsSavedAndReloaded(string rom, int startTown, int minHeaders)
    {
        _ = minHeaders;
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        var header = StartTown(world, startTown);
        var events = world.GetEvents(header.EventFile)!;
        var npc = events.OfKind(MapEventKind.Npc).First(e => e.CanMove);
        var warp = events.OfKind(MapEventKind.Warp).First(e => e.CanMove);
        int nx = npc.X + 2, ny = npc.Y - 1, wx = warp.X + 1;
        var before = p.GetNarc(GameFile.MapEvents).Files.Select(f => f.ToArray()).ToList();

        npc.X = nx;
        npc.Y = ny;
        warp.X = wx;
        Assert.Equal(1, world.ModifiedCount);
        Assert.Equal(1, world.SaveEvents());
        Assert.Equal(0, world.SaveEvents());
        p.Flush();

        var reloaded = RomProject.FromRom(path, RomTestTools.Reload(p.Rom));
        var after = reloaded.GetNarc(GameFile.MapEvents).Files;
        for (int i = 0; i < before.Count; i++)
            if (i != header.EventFile)
                Assert.Equal(before[i], after[i]);
        var again = MapWorld.Load(reloaded)!.GetEvents(header.EventFile)!;
        var npc2 = again.OfKind(MapEventKind.Npc).ElementAt(npc.Index);
        var warp2 = again.OfKind(MapEventKind.Warp).ElementAt(warp.Index);
        Assert.Equal((nx, ny), (npc2.X, npc2.Y));
        Assert.Equal(wx, warp2.X);
        Assert.Equal(npc.Script, npc2.Script);
        Assert.Equal(warp.DestinationHeader, warp2.DestinationHeader);

        // The Comparison tab lists the move.
        var diff = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), reloaded);
        var maps = Assert.Single(diff, g => g.Name == "Cartes");
        var entry = Assert.Single(maps.Entries);
        Assert.Contains(entry.Changes, c => c.EndsWith($"→ ({nx}, {ny})"));
    }

    private static RomProject SaveAndReload(RomProject p, MapWorld world)
    {
        world.SaveEvents();
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void DuplicateAndDelete_AreSavedAndListed(string rom, int startTown, int minHeaders)
    {
        _ = minHeaders;
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        int file = StartTown(world, startTown).EventFile;
        var events = world.GetEvents(file)!;
        int npcs = events.OfKind(MapEventKind.Npc).Count(), signs = events.OfKind(MapEventKind.Sign).Count();
        var npc = events.OfKind(MapEventKind.Npc).First(e => e.CanMove && e.Script is < 7000);
        Assert.True(world.CanAdd(file, MapEventKind.Npc) || npcs >= world.MaxPerMap(MapEventKind.Npc));
        if (!world.CanAdd(file, MapEventKind.Npc))
            return;

        var copy = world.DuplicateEvent(file, npc, npc.X + 1, npc.Y);
        Assert.Equal(npcs, copy.Index);
        Assert.Equal(npc.Script, copy.Script);
        Assert.DoesNotContain(events.OfKind(MapEventKind.Npc), e => e != copy && e.NpcId == copy.NpcId);
        var sign = events.OfKind(MapEventKind.Sign).FirstOrDefault(e => e.Script is < 8000);
        if (sign is not null)
            world.RemoveEvent(file, sign);

        var reloaded = SaveAndReload(p, world);
        var again = MapWorld.Load(reloaded)!.GetEvents(file)!;
        Assert.Equal(npcs + 1, again.OfKind(MapEventKind.Npc).Count());
        Assert.Equal(sign is null ? signs : signs - 1, again.OfKind(MapEventKind.Sign).Count());
        var copy2 = again.OfKind(MapEventKind.Npc).Last();
        Assert.Equal((npc.X + 1, npc.Y, copy.NpcId), (copy2.X, copy2.Y, copy2.NpcId));
        Assert.Equal(again.ToBytes(), MapEventFile.Parse(again.ToBytes(), p.Game.Generation).ToBytes());

        var diff = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), reloaded);
        var entry = Assert.Single(Assert.Single(diff, g => g.Name == "Cartes").Entries);
        Assert.Contains(entry.Changes, c => c.StartsWith($"Personnage n°{copy.NpcId} ajouté"));
        if (sign is not null)
            Assert.Contains(entry.Changes, c => c.Contains("supprimé"));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void DeletingAWarp_ProtectsArrivalsAndRenumbers(string rom, int startTown, int minHeaders)
    {
        _ = (startTown, minHeaders);
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        // A warp with no arrival, followed in its file by a warp that is arrived at.
        (int File, MapEvent Free, MapEvent Next, MapEvent Incoming)? found = null;
        for (int f = 0; f < world.EventFileCount && found is null; f++)
        {
            var warps = world.GetEvents(f)?.OfKind(MapEventKind.Warp).ToList() ?? [];
            for (int i = 0; i + 1 < warps.Count && found is null; i++)
                if (world.IncomingWarps(f, i).Count == 0 && world.IncomingWarps(f, i + 1) is [var inc, ..])
                    found = (f, warps[i], warps[i + 1], inc.Warp);
        }
        Assert.NotNull(found);
        var (file, free, next, incoming) = found.Value;
        int arrival = incoming.DestinationWarp;

        // The next one has an arrival: deletion refused, nothing changes.
        Assert.Throws<InvalidOperationException>(() => world.RemoveEvent(file, next));
        Assert.Equal(arrival, incoming.DestinationWarp);

        world.RemoveEvent(file, free);
        Assert.Equal(arrival - 1, incoming.DestinationWarp);
        Assert.Equal(arrival - 1, next.Index);
        Assert.Same(next, world.GetEvents(file)!.OfKind(MapEventKind.Warp).ElementAt(incoming.DestinationWarp));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void PlacingAFieldItem_MovesItBetweenMaps(string rom, int startTown, int minHeaders)
    {
        _ = minHeaders;
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        int target = StartTown(world, startTown).EventFile;
        var items = world.FieldItemEvents();
        Assert.True(items.Count > 50, $"{items.Count} items found");
        var (from, ball) = items.First(i => i.File != target && i.Event.Kind == MapEventKind.Npc);
        if (!world.CanAdd(target, MapEventKind.Npc))
            return;
        int before = world.GetEvents(from)!.Events.Count, targetBefore = world.GetEvents(target)!.Events.Count;
        var town = world.GetEvents(target)!.OfKind(MapEventKind.Npc).First(e => e.CanMove);

        var placed = world.MoveEventToMap(from, ball, target, town.X, town.Y + 1);
        Assert.Equal((ball.Script, ball.Flag, ball.Sprite), (placed.Script, placed.Flag, placed.Sprite));
        Assert.Equal(before - 1, world.GetEvents(from)!.Events.Count);
        Assert.Equal(targetBefore + 1, world.GetEvents(target)!.Events.Count);

        var reloaded = SaveAndReload(p, world);
        var w2 = MapWorld.Load(reloaded)!;
        Assert.Equal(items.Count, w2.FieldItemEvents().Count);
        Assert.Contains(w2.FieldItemEvents(), i => i.File == target && i.Event.Script == ball.Script
                                                   && (i.Event.X, i.Event.Y) == (town.X, town.Y + 1));
        Assert.DoesNotContain(w2.FieldItemEvents(), i => i.File == from && i.Event.Script == ball.Script);
    }

    /// <summary>Warp created between two maps: cross links, active tile (Gen 4), tracking of a move, full
    /// removal.</summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void CreatePassage_LinksBothWaysAndCanBeRemoved(string rom, int startTown, int minHeaders)
    {
        _ = minHeaders;
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        var town = StartTown(world, startTown);
        var house = world.Header(world.GetEvents(town.EventFile)!.OfKind(MapEventKind.Warp).First().DestinationHeader)!;
        // Character tiles: known terrain, no warp.
        var (n1, n2) = (world.GetEvents(town.EventFile)!.OfKind(MapEventKind.Npc).First(e => e.CanMove),
            world.GetEvents(house.EventFile)!.OfKind(MapEventKind.Npc).First(e => e.CanMove));
        int x1 = n1.X, y1 = n1.Y + 1, x2 = n2.X, y2 = n2.Y;
        var (a, b) = world.CreatePassage(town, x1, y1, house, x2, y2);
        Assert.Equal((house.Index, b.Index, town.Index, a.Index), (a.DestinationHeader, a.DestinationWarp, b.DestinationHeader, b.DestinationWarp));
        Assert.True(world.IsWarpActive(town.EventFile, a));
        Assert.Throws<InvalidOperationException>(() => world.CreatePassage(town, x1, y1, house, x2, y2));
        world.SaveEvents();
        a.Y++; // moved after a first application: the old tile becomes ordinary again
        var reloaded = SaveAndReload(p, world);
        var w2 = MapWorld.Load(reloaded)!;
        var a2 = w2.GetEvents(town.EventFile)!.OfKind(MapEventKind.Warp).ElementAt(a.Index);
        Assert.Equal((x1, y1 + 1, 1, 1), (a2.X, a2.Y, a2.Width, a2.Height));
        Assert.True(w2.IsWarpActive(town.EventFile, a2));
        var diff = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), reloaded);
        var entries = Assert.Single(diff, g => g.Name == "Cartes").Entries;
        Assert.Equal(p.Game.Generation == 4 ? 4 : 2, entries.Count);
        Assert.All(entries.Where(e => e.Title.StartsWith("Terrain")), e => Assert.Contains("devient un passage", Assert.Single(e.Changes)));

        // Deleting one end deletes the other, and the ROM goes back to the original.
        world.RemoveEvent(town.EventFile, a);
        Assert.Empty(PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), SaveAndReload(p, world)));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("black2")]
    public void Limits_FollowTheLargestOriginalMap(string rom)
    {
        if (Rom(rom) is not { } path)
            return;
        var p = RomProject.Open(path);
        var world = MapWorld.Load(p)!;
        int max = world.MaxPerMap(MapEventKind.Npc);
        Assert.InRange(max, 10, 255);
        int file = Enumerable.Range(0, world.EventFileCount)
            .First(f => world.GetEvents(f)?.OfKind(MapEventKind.Npc).Count() == max);
        var npc = world.GetEvents(file)!.OfKind(MapEventKind.Npc).First();
        Assert.False(world.CanAdd(file, MapEventKind.Npc));
        Assert.Throws<InvalidOperationException>(() => world.DuplicateEvent(file, npc, 0, 0));
        // To a full map: refused, and the Poké Ball stays in place.
        var (from, ball) = world.FieldItemEvents().First(i => i.File != file && i.Event.Kind == MapEventKind.Npc);
        Assert.Throws<InvalidOperationException>(() => world.MoveEventToMap(from, ball, file, 0, 0));
        Assert.Contains(ball, world.GetEvents(from)!.Events);
        // A warp never changes map.
        var warp = world.GetEvents(from)!.OfKind(MapEventKind.Warp).FirstOrDefault();
        if (warp is not null)
            Assert.Throws<InvalidOperationException>(() => world.MoveEventToMap(from, warp, file == 0 ? 1 : 0, 0, 0));
    }

    [Fact]
    public void Diamond_TwinleafIsKnown()
    {
        if (Rom("diamond") is not { } path)
            return;
        var world = MapWorld.Load(RomProject.Open(path))!;
        var twinleaf = world.Headers.Single(h => h.InternalName == "T01");
        Assert.Equal("Twinleaf Town", world.LocationName(twinleaf));
        Assert.Equal(0, twinleaf.Matrix);
        var events = world.GetEvents(twinleaf.EventFile)!;
        Assert.Equal(8, events.OfKind(MapEventKind.Npc).Count());
        Assert.Equal(4, events.OfKind(MapEventKind.Warp).Count());
        Assert.Equal(2, events.OfKind(MapEventKind.Trigger).Count());
        // The first warp leads to the player's house (T01R0101).
        var house = world.Header(events.OfKind(MapEventKind.Warp).First().DestinationHeader)!;
        Assert.Equal("T01R0101", house.InternalName);
        // Route 201 has tall grass.
        var route = world.Headers.Single(h => h.InternalName == "R201");
        var layout = world.GetLayout(route)!;
        Assert.Contains(Enumerable.Range(0, layout.BlocksWide).Select(x => world.GetTerrain(layout.MapAt(x, 0))),
            t => t!.Kinds.Contains(TileKind.Grass));
    }
}
