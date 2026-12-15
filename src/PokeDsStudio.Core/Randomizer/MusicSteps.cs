using PokeDsStudio.Core.Sound;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Area music. The unit swapped is the set of tracks of an area (day/night in Gen 4,
/// four seasons in Gen 5): a theme and its variants stay together. Only tracks already
/// used by areas are drawn (no fanfare or battle music on a map); silent
/// areas or areas without music (SEQ_DUMMY, SEQ_SILENCE_*) do not change, so as not to disturb any script.
/// Own generator, derived from the seed: placed last, the step modifies no other draw.
/// </summary>
public sealed class MapMusicStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Musique des zones";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.MapMusic != MusicMode.Unchanged;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        var table = MapMusicTable.Load(ctx.Project);
        if (table is null)
        {
            ctx.Log.Warn("En-têtes de cartes introuvables : musique inchangée.");
            return;
        }

        var sdat = SdatInfo.Load(ctx.Project);
        string Track(int id)
        {
            return sdat?.Name(id) ?? $"Séquence {id}";
        }

        string Label(Unit u)
        {
            return string.Join(" / ", u.Music.Distinct().Select(Track));
        }

        bool IsFixed(int id)
        {
            return id < SdatInfo.FirstBgm + 3 // SEQ_DUMMY, SEQ_SILENCE_FIELD, SEQ_SILENCE_DUNGEON (Gen 4 and 5)
                || sdat is not null && (sdat.IsFanfare(id)
                    || sdat.Name(id) is var n && (n.Contains("DUMMY", StringComparison.Ordinal) || n.Contains("SILENCE", StringComparison.Ordinal)));
        }

        // Distinct sets of tracks (in area order: deterministic).
        var units = new List<Unit>();
        var byKey = new Dictionary<string, Unit>();
        foreach (MapMusicEntry e in table.Entries)
        {
            if (e.Music.Any(IsFixed))
            {
                continue;
            }

            string key = Unit.KeyOf(e.Music);
            if (!byKey.TryGetValue(key, out Unit? u))
            {
                u = new Unit([.. e.Music]);
                byKey[key] = u;
                units.Add(u);
            }

            u.Zones++;
        }

        if (units.Count < 2)
        {
            ctx.Log.Warn("Pas assez de musiques de zone différentes : musique inchangée.");
            return;
        }

        var rng = new Random(unchecked((int)(ctx.Settings.Seed ^ (ctx.Settings.Seed >> 32))) ^ 0x6D7573);

        if (ctx.Settings.MapMusic == MusicMode.ShuffleMapMusic)
        {
            var targets = units.ToList();
            for (int i = targets.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (targets[i], targets[j]) = (targets[j], targets[i]);
            }

            var map = new Dictionary<string, Unit>();
            for (int i = 0; i < units.Count; i++)
            {
                map[units[i].Key] = targets[i];
                ctx.Log.Line($"{Label(units[i])} → {Label(targets[i])} ({units[i].Zones} zone(s))");
            }

            foreach (MapMusicEntry e in table.Entries)
            {
                if (!map.TryGetValue(Unit.KeyOf(e.Music), out Unit? target))
                {
                    continue;
                }

                Assign(e, target.Music);
            }
        }
        else
        {
            foreach (MapMusicEntry e in table.Entries)
            {
                if (e.Music.Any(IsFixed))
                {
                    continue;
                }

                Unit target = units[rng.Next(units.Count)];
                if (Assign(e, target.Music))
                {
                    ctx.Log.Line($"{MapMusicTable.ZoneTitle(e)} : {string.Join(" / ", e.Original.Distinct().Select(Track))} → {Label(target)}");
                }
            }
        }

        int changed = table.Entries.Count(e => e.IsModified);
        table.Save(ctx.Project);
        ctx.Log.Line($"{changed} zone(s) sur {table.Entries.Count} changent de musique ({units.Count} musiques de zone).");
    }

    /// <summary>Replaces the music of an area (both sets have the same size). True if something changes.</summary>
    private static bool Assign(MapMusicEntry e, int[] music)
    {
        bool isDifferent = !e.Music.AsSpan().SequenceEqual(music);
        music.CopyTo(e.Music, 0);
        return isDifferent;
    }

    private sealed class Unit(int[] music)
    {
        public int[] Music { get; } = music;
        public string Key { get; } = KeyOf(music);
        public int Zones { get; set; }

        public static string KeyOf(IEnumerable<int> music)
        {
            return string.Join(',', music);
        }
    }
}

/// <summary>
/// Battle music: each theme (Gym, rival, legendary…) is replaced everywhere by one and the same other battle theme.
/// Own generator, derived from the seed.
/// </summary>
public sealed class BattleMusicStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Musique de combat";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldRandomizeBattleMusic;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (BattleMusicTable.Load(ctx.Project) is not { } table)
        {
            ctx.Log.Warn("Musiques de combat non prises en charge pour ce jeu : inchangées.");
            return;
        }

        var sdat = SdatInfo.Load(ctx.Project);
        string Track(int id)
        {
            return sdat?.Name(id) ?? $"Séquence {id}";
        }

        var themes = table.Entries.Select(e => e.Music).Distinct().ToList();
        int[] targets = themes.ToArray();
        new Random(unchecked((int)(ctx.Settings.Seed ^ (ctx.Settings.Seed >> 32))) ^ 0x626174).Shuffle(targets);
        var map = themes.Zip(targets).ToDictionary(x => x.First, x => x.Second);
        foreach (BattleMusicEntry e in table.Entries)
        {
            e.Music = map[e.Music];
        }

        foreach ((int from, int to) in map)
        {
            ctx.Log.Line($"{Track(from)} → {Track(to)} ({table.Entries.Count(e => e.Original == from)} type(s) de combat)");
        }

        table.Save(ctx.Project);
    }
}
