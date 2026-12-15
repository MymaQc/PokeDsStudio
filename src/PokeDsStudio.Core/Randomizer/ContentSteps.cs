using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Evolutions: each evolution keeps its method (level, stone, trade…) but targets another species.
/// No loops (a species cannot evolve into one of its ancestors), no legendaries.
/// Runs first: the "follow evolutions" options then use the new families.
/// </summary>
internal sealed class EvolutionsStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Évolutions";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.Evolutions != EvolutionsMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Evolutions))
        {
            ctx.Log.Warn("Fichier des évolutions introuvable : étape ignorée.");
            return;
        }

        List<EvolutionSet> sets = ctx.Project.LoadEvolutions();
        var pool = ctx.AllSpecies.Where(s => !RandomizerContext.IsLegendary(s)).ToList();
        var parent = new Dictionary<int, int>();
        var changed = new List<EvolutionSet>();

        bool IsAncestor(int candidate, int species)
        {
            for (int s = species, guard = 0; guard < 20; guard++)
            {
                if (s == candidate)
                {
                    return true;
                }

                if (!parent.TryGetValue(s, out s))
                {
                    return false;
                }
            }

            return true;
        }

        // "Same type" and "at most 3 stages" options (RandomizerSettings.EvoMoves.cs): without them, the
        // flow (and therefore every random draw) is exactly the original one.
        bool shouldKeepType = ctx.Settings.ShouldKeepEvolutionType;
        bool hasStageLimit = ctx.Settings.ShouldLimitEvolutionsToThreeStages;
        var children = new Dictionary<int, List<int>>();
        var processed = new HashSet<int>();
        var evolvesInData = sets.Where(e => e.Index >= 1 && e.Index <= ctx.SpeciesCount
                && e.Evolutions.Any(v => v.Target >= 1 && v.Target <= ctx.SpeciesCount))
            .Select(e => e.Index).ToHashSet();

        int Depth(int s)
        {
            int d = 0;
            while (parent.TryGetValue(s, out s) && d < 20)
            {
                d++;
            }

            return d;
        }
        // Stages remaining below a species: actual ones if it has already been processed, otherwise 1 if it will evolve
        // (its evolution will be chosen later among the species that do not evolve, if needed).
        int Height(int s, int guard = 0)
        {
            if (guard > 10)
            {
                return 9;
            }

            if (!processed.Contains(s))
            {
                return evolvesInData.Contains(s) ? 1 : 0;
            }

            return children.TryGetValue(s, out List<int>? c) && c.Count > 0 ? 1 + c.Max(x => Height(x, guard + 1)) : 0;
        }

        bool SharesType(int a, int b)
        {
            return ctx.Personal[a].Type1 == ctx.Personal[b].Type1 || ctx.Personal[a].Type1 == ctx.Personal[b].Type2
                || ctx.Personal[a].Type2 == ctx.Personal[b].Type1 || ctx.Personal[a].Type2 == ctx.Personal[b].Type2;
        }

        foreach (EvolutionSet set in sets.Where(e => e.Index >= 1 && e.Index <= ctx.SpeciesCount && e.Evolutions.Count > 0))
        {
            var used = new HashSet<int>();
            var parts = new List<string>();
            var removed = new List<Evolution>();
            var heldItem = new List<(int Item, int Original, int Target)>();
            foreach (Evolution evo in set.Evolutions.Where(v => v.Target >= 1 && v.Target <= ctx.SpeciesCount))
            {
                int source = set.Index;
                int original = evo.Target;
                // "No time of day": the day/night held-item pairs (added by the impossible
                // evolutions) keep the same evolution, otherwise the item would lead to two species depending on the
                // time.
                if (ctx.Settings.ShouldRemoveTimeBasedEvolutions
                    && set.MethodOf(evo) is EvolutionMethod.HeldItemDay or EvolutionMethod.HeldItemNight)
                {
                    (int Item, int Original, int Target) twin = heldItem.FirstOrDefault(h => h.Item == evo.Parameter && h.Original == original);
                    if (twin.Target > 0)
                    {
                        evo.Target = twin.Target;
                        parts.Add($"{ctx.SpeciesName(twin.Target)} ({set.MethodOf(evo).Label()})");
                        continue;
                    }
                }

                bool isSimilar = ctx.Settings.Evolutions == EvolutionsMode.RandomSimilarStrength;
                // Structure: no loop, a single pre-evolution per species, at most 3 stages.
                bool Structural(int t)
                {
                    return t != source && !used.Contains(t) && !parent.ContainsKey(t) && !IsAncestor(t, source)
                        && (!hasStageLimit || Depth(source) + Height(t) <= 1);
                }

                bool Allowed(int t)
                {
                    return t != source && !used.Contains(t) && !parent.ContainsKey(t) && !IsAncestor(t, source)
                        && (!ctx.Settings.ShouldAvoidWeakerEvolutions || ctx.Bst(t) >= ctx.Bst(source) * 0.9)
                        && (!hasStageLimit || Depth(source) + Height(t) <= 1)
                        && (!shouldKeepType || SharesType(t, source));
                }

                int target = ctx.PickSimilar(original, pool, isSimilar, Allowed);
                if (!Allowed(target))
                {
                    if (!shouldKeepType && !hasStageLimit)
                    {
                        target = original; // no valid candidate: keep the original evolution
                    }
                    else
                    {
                        target = Fallback();
                    }
                }

                if (target < 0)
                {
                    // No room left for a 3rd stage: the species no longer evolves (avoids a 4-stage line).
                    removed.Add(evo);
                    ctx.Log.Warn($"{ctx.SpeciesName(source)} : évolution ({set.MethodOf(evo).Label()}) retirée, la lignée dépasserait 3 stades.");
                    continue;
                }

                used.Add(target);
                parent[target] = source;
                if (!children.TryGetValue(source, out List<int>? list))
                {
                    children[source] = list = [];
                }

                list.Add(target);
                evo.Target = target;
                parts.Add($"{ctx.SpeciesName(target)} ({set.MethodOf(evo).Label()})");
                if (set.MethodOf(evo) is EvolutionMethod.HeldItemDay or EvolutionMethod.HeldItemNight)
                {
                    heldItem.Add((evo.Parameter, original, target));
                }

                // Fallback when the new constraints leave no candidate: relax the type first,
                // then the power; -1 if even the structure (3 stages) is impossible.
                int Fallback()
                {
                    bool NoType(int t)
                    {
                        return Structural(t) && (!ctx.Settings.ShouldAvoidWeakerEvolutions || ctx.Bst(t) >= ctx.Bst(source) * 0.9);
                    }

                    if (shouldKeepType)
                    {
                        int t = ctx.PickSimilar(original, pool, isSimilar, NoType);
                        if (NoType(t))
                        {
                            return t;
                        }
                    }

                    if (Structural(original))
                    {
                        return original;
                    }

                    int any = ctx.PickSimilar(original, pool, isSimilar, Structural);
                    return Structural(any) ? any : hasStageLimit ? -1 : original;
                }
            }

            foreach (Evolution r in removed)
            {
                set.Evolutions.Remove(r);
            }

            processed.Add(set.Index);
            changed.Add(set);
            ctx.Log.Line($"{ctx.SpeciesName(set.Index),-12} → {string.Join(", ", parts)}");
        }

        ctx.Project.SaveEvolutions(changed);
        ctx.EvolutionLinks = parent.Select(kv => (kv.Value, kv.Key)).ToList();
    }
}

/// <summary>Level-up moves: levels are kept, the moves change.</summary>
internal sealed class MovesetsStep : IRandomizerStep
{
    /// <summary>Struggle (165) and Chatter (448, exclusive to Chatot) are never handed out.</summary>
    private static readonly HashSet<int> s_banned = [0, 165, 448];

    public string Name
    {
        get
        {
            return "Attaques apprises par niveau";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.Movesets != MovesetsMode.Unchanged || s.ShouldReorderDamagingMoves;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Learnsets))
        {
            ctx.Log.Warn("Fichier des attaques apprises introuvable : étape ignorée.");
            return;
        }
        // Modes added (EvolutionMoveSteps.cs): Metronome only, or reordering of the original lists.
        if (ctx.Settings.Movesets == MovesetsMode.MetronomeOnly)
        {
            MovesetOptions.ApplyMetronomeOnly(ctx);
            return;
        }

        if (ctx.Settings.Movesets == MovesetsMode.Unchanged)
        {
            MovesetOptions.ReorderOriginal(ctx);
            return;
        }

        var moves = Enumerable.Range(1, ctx.MoveCount)
            .Where(m => !s_banned.Contains(m) && !(ctx.Settings.ShouldBanBrokenMoves && MovesetOptions.BrokenMoves.Contains(m))).ToList();
        IReadOnlyList<int>? types = ctx.MoveTypes;
        IReadOnlyList<int>? powers = ctx.MovePowers;
        if (ctx.Settings.Movesets == MovesetsMode.PreferSameType && types is null)
        {
            ctx.Log.Warn("Types des capacités indisponibles : attaques tirées sans préférence de type.");
        }

        List<int> damaging = powers is null ? [33] : moves.Where(m => m < powers.Count && powers[m] > 0).ToList();
        int goodPercent = Math.Clamp(ctx.Settings.MovesetsGoodDamagingPercent, 0, 100);
        List<int> good = goodPercent > 0 ? MovesetOptions.GoodDamagingMoves(ctx, moves) : [];
        if (goodPercent > 0 && good.Count == 0)
        {
            ctx.Log.Warn("Puissance des capacités indisponible : « bonnes attaques offensives » ignoré.");
        }

        List<Learnset> learnsets = ctx.Project.LoadLearnsets();
        foreach (Learnset ls in learnsets.Where(l => l.Index >= 1 && l.Index < ctx.Personal.Count && l.Entries.Count > 0))
        {
            PokemonPersonal p = ctx.Personal[ls.Index];
            List<int> sameType = types is null
                ? []
                : moves.Where(m => m < types.Count && (types[m] == p.Type1 || types[m] == p.Type2)).ToList();
            List<int> sameTypeGood = good.Count > 0 ? good.Where(sameType.Contains).ToList() : [];
            var used = new HashSet<int>();

            int PickMove(IReadOnlyList<int> from)
            {
                for (int tries = 0; tries < 50; tries++)
                {
                    int m = ctx.Pick(from);
                    if (used.Add(m))
                    {
                        return m;
                    }
                }

                return ctx.Pick(from);
            }

            for (int i = 0; i < ls.Entries.Count; i++)
            {
                bool shouldPreferType = ctx.Settings.Movesets == MovesetsMode.PreferSameType && sameType.Count > 0 && ctx.Chance(50);
                // Extra draw only if the "good damaging moves" option is enabled.
                if (good.Count > 0 && ctx.Chance(goodPercent))
                {
                    ls.Entries[i] = ls.Entries[i] with { Move = PickMove(shouldPreferType && sameTypeGood.Count > 0 ? sameTypeGood : good) };
                }
                else
                {
                    ls.Entries[i] = ls.Entries[i] with { Move = PickMove(shouldPreferType ? sameType : moves) };
                }
            }

            // At least one damaging move among those known at the start.
            if (ctx.Settings.ShouldGuaranteeDamagingStart)
            {
                int firstLevel = ls.Entries.Min(e => e.Level);
                var start = Enumerable.Range(0, ls.Entries.Count).Where(i => ls.Entries[i].Level <= Math.Max(1, firstLevel)).ToList();
                bool hasDamaging = powers is null
                    ? start.Any(i => ls.Entries[i].Move == 33)
                    : start.Any(i => ls.Entries[i].Move < powers.Count && powers[ls.Entries[i].Move] > 0);
                if (!hasDamaging && start.Count > 0)
                {
                    List<int> choices = sameType.Count > 0 && powers is not null
                        ? sameType.Where(m => m < powers.Count && powers[m] is > 0 and <= 60).ToList()
                        : [];
                    if (choices.Count == 0)
                    {
                        choices = powers is null ? damaging : damaging.Where(m => powers[m] <= 50).ToList();
                    }

                    ls.Entries[start[0]] = ls.Entries[start[0]] with { Move = PickMove(choices) };
                }
            }

            if (ctx.Settings.ShouldReorderDamagingMoves && powers is not null)
            {
                MovesetOptions.ReorderDamaging(ls.Entries, powers);
            }

            if (ls.Index <= ctx.SpeciesCount)
            {
                ctx.Log.Line($"{ctx.SpeciesName(ls.Index),-12} {string.Join(", ", ls.Entries.Select(e => $"{e.Level}:{ctx.Project.MoveNames.ElementAtOrDefault(e.Move)}"))}");
            }
        }

        ctx.Project.SaveLearnsets(learnsets);
    }
}

/// <summary>Wild Pokémon: grass, water, fishing, caves, swarms… with seasons in Gen 5.</summary>
internal sealed class WildPokemonStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Pokémon sauvages";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.WildPokemon != WildPokemonMode.Unchanged || s.WildLevelPercent != 100;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.WildEncounters))
        {
            ctx.Log.Warn("Fichier des rencontres introuvable : étape ignorée.");
            return;
        }

        RandomizerSettings s = ctx.Settings;
        List<EncounterZone> zones = ctx.Project.LoadEncounters();
        List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => !s.ShouldExcludeWildLegendaries || !RandomizerContext.IsLegendary(x)).ToList(),
            "Pokémon sauvages");

        // Global 1-to-1 mode: each original species has a unique replacement (as long as any remain).
        var global = new Dictionary<int, int>();
        var globalUnused = new List<int>(pool);

        // "Catch 'em all": draws from a shared reserve that is only refilled once empty,
        // so every species appears at least once before another one repeats.
        bool shouldCatchAll = s.ShouldMakeAllSpeciesCatchable && s.WildPokemon != WildPokemonMode.GlobalOneToOne;
        var reserve = new List<int>();

        // Themed areas ("Random" and "1-to-1 per area" modes): types with enough species to allow variety.
        bool isThemed = s.HasWildTypeThemedAreas && s.WildPokemon is WildPokemonMode.Random or WildPokemonMode.AreaOneToOne;
        List<int> themeTypes = isThemed
            ? ctx.ValidTypes.Where(t => pool.Count(x => HasType(x, t)) >= 4).ToList()
            : [];
        if (isThemed && ctx.Monotype >= 0)
        {
            themeTypes = [ctx.Monotype];
        }

        if (s.HasWildTypeThemedAreas && !isThemed)
        {
            ctx.Log.Warn("Zones à thème : sans effet en mode « 1 pour 1 global » (une espèce a le même remplaçant partout).");
        }

        bool HasType(int species, int type)
        {
            return species < ctx.Personal.Count && (ctx.Personal[species].Type1 == type || ctx.Personal[species].Type2 == type);
        }

        IReadOnlyList<int> zonePool = pool;

        int Replace(int original, Dictionary<int, int>? map, List<int>? unused)
        {
            if (map is not null && map.TryGetValue(original, out int known))
            {
                return known;
            }

            int chosen;
            if (shouldCatchAll && isThemed)
            {
                // Shared reserve, limited to the area's type (refilled when that type runs out in it).
                var candidates = reserve.Where(zonePool.Contains).ToList();
                if (candidates.Count == 0)
                {
                    reserve.AddRange(pool.Except(reserve));
                    candidates = reserve.Where(zonePool.Contains).ToList();
                }

                chosen = ctx.PickSimilar(original, candidates.Count > 0 ? candidates : zonePool, s.ShouldWildPokemonKeepSimilarStrength);
                reserve.Remove(chosen);
            }
            else if (shouldCatchAll)
            {
                if (reserve.Count == 0)
                {
                    reserve.AddRange(pool);
                }

                chosen = ctx.PickSimilar(original, reserve, s.ShouldWildPokemonKeepSimilarStrength);
                reserve.Remove(chosen);
            }
            else if (unused is { Count: > 0 })
            {
                chosen = ctx.PickSimilar(original, unused, s.ShouldWildPokemonKeepSimilarStrength);
                unused.Remove(chosen);
            }
            else
            {
                chosen = ctx.PickSimilar(original, zonePool, s.ShouldWildPokemonKeepSimilarStrength);
            }

            if (map is not null)
            {
                map[original] = chosen;
            }

            return chosen;
        }

        foreach (EncounterZone zone in zones.Where(z => z.HasEncounters))
        {
            string theme = "";
            if (isThemed && themeTypes.Count > 0)
            {
                int type = ctx.Pick(themeTypes);
                zonePool = pool.Where(x => HasType(x, type)).ToList();
                theme = $" [{ctx.TypeName(type)}]";
            }

            var area = new Dictionary<int, int>();
            var areaUnused = new List<int>(zonePool);
            var summary = new SortedSet<string>();
            foreach (EncounterSlot slot in zone.AllSlots.Where(x => x.Species >= 1 && x.Species <= ctx.SpeciesCount))
            {
                if (s.WildPokemon != WildPokemonMode.Unchanged)
                {
                    slot.Species = s.WildPokemon switch
                    {
                        WildPokemonMode.AreaOneToOne => Replace(slot.Species, area, areaUnused),
                        WildPokemonMode.GlobalOneToOne => Replace(slot.Species, global, globalUnused),
                        _ => Replace(slot.Species, null, null),
                    };
                    slot.Form = 0;
                }

                if (s.WildLevelPercent != 100 && slot.HasLevels)
                {
                    slot.MinLevel = Math.Clamp((int)Math.Round(slot.MinLevel * s.WildLevelPercent / 100.0), 1, 100);
                    slot.MaxLevel = Math.Clamp((int)Math.Round(slot.MaxLevel * s.WildLevelPercent / 100.0), 1, 100);
                }

                summary.Add(ctx.SpeciesName(slot.Species));
            }

            ctx.Log.Line($"{zone.DisplayName}{theme} : {string.Join(", ", summary)}");
        }

        int files = ctx.Project.SaveEncounters(zones);
        ctx.Log.Line();
        int present = zones.SelectMany(z => z.AllSlots).Select(x => x.Species)
            .Where(x => x >= 1 && x <= ctx.SpeciesCount).Distinct().Count();
        ctx.Log.Line($"{present} espèce(s) différente(s) dans les hautes herbes, grottes, eaux… (sur {pool.Count} possibles).");
        ctx.Log.Line($"{files} fichier(s) de rencontres réécrit(s).");
    }
}

/// <summary>TMs: taught moves drawn at random (damaging first). HMs are left untouched.</summary>
internal sealed class TmMovesStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Capacités des CT";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.TmMoves != TmMovesMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        MachineTable? table = ctx.Project.LoadMachines();
        if (table is null)
        {
            ctx.Log.Warn("Table des CT/CS introuvable : étape ignorée.");
            return;
        }

        int gen = ctx.Game.Generation;
        var hmMoves = Enumerable.Range(0, table.Count).Where(table.IsHm).Select(i => (int)table.Moves[i]).ToHashSet();
        var candidates = Enumerable.Range(1, ctx.MoveCount)
            .Where(m => m is not (165 or 448) && !hmMoves.Contains(m)).ToList();
        IReadOnlyList<int>? powers = ctx.MovePowers;
        var used = new HashSet<int>();
        for (int i = 0; i < table.Count; i++)
        {
            if (table.IsHm(i))
            {
                continue;
            }
            // 70% damaging moves, as in the original games.
            List<int> from = powers is not null && ctx.Chance(70)
                ? candidates.Where(m => m < powers.Count && powers[m] > 1).ToList()
                : candidates;
            int move;
            int guard = 0;
            do
            {
                move = ctx.Pick(from);
            } while (!used.Add(move) && ++guard < 100);
            table.Moves[i] = (ushort)move;
            ctx.Log.Line($"{MachineTable.LabelFor(gen, i)} : {ctx.Project.MoveNames.ElementAtOrDefault(move)}");
        }

        ctx.Project.SaveMachines(table);
        ctx.MachineMoves = table.Moves.Select(m => (int)m).ToList();
    }
}

/// <summary>
/// Trainer teams. Custom moves are replaced by the last 4 moves
/// the new species knows at that level (otherwise the Pokémon would have impossible moves).
/// </summary>
internal sealed class TrainersStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Dresseurs";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.TrainerPokemon != TrainerPokemonMode.Unchanged || s.TrainerLevelPercent != 100;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.TrainerData) || !ctx.Project.Has(GameFile.TrainerPokemon))
        {
            ctx.Log.Warn("Fichiers des dresseurs introuvables : étape ignorée.");
            return;
        }

        RandomizerSettings s = ctx.Settings;
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        List<string> names = ctx.Project.TrainerNames().Lines;
        IReadOnlyList<string> classes = ctx.Project.TrainerClassNames();
        Dictionary<int, Learnset> learnsets = ctx.Project.Has(GameFile.Learnsets)
            ? ctx.Project.LoadLearnsets().ToDictionary(l => l.Index)
            : [];
        List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => !s.ShouldExcludeTrainerLegendaries || !RandomizerContext.IsLegendary(x)).ToList(),
            "Pokémon des dresseurs");
        var byType = ctx.ValidTypes.ToDictionary(t => t,
            t => pool.Where(x => ctx.Personal[x].Type1 == t || ctx.Personal[x].Type2 == t).ToList());

        foreach (Trainer trainer in trainers.Where(t => t.Team.Count > 0))
        {
            // Theme: type shared by the whole original team (Gym Leaders, Elite Four…).
            int? theme = null;
            if (s.TrainerPokemon == TrainerPokemonMode.KeepTypeTheme)
            {
                var common = trainer.Team.Where(p => p.Species >= 1 && p.Species <= ctx.SpeciesCount)
                    .Select(p => new[] { ctx.OriginalTypes[p.Species].Type1, ctx.OriginalTypes[p.Species].Type2 }.Distinct())
                    .Aggregate((IEnumerable<int>?)null, (acc, types) => acc is null ? types : acc.Intersect(types))
                    ?.ToList();
                if (trainer.Team.Count >= 2 && common is { Count: > 0 })
                {
                    theme = ctx.Pick(ctx.ValidTypes.Where(t => byType[t].Count >= 5).ToList());
                }
            }

            var used = new HashSet<int>();
            foreach (TrainerPokemon mon in trainer.Team)
            {
                if (s.TrainerLevelPercent != 100)
                {
                    mon.Level = Math.Clamp((int)Math.Round(mon.Level * s.TrainerLevelPercent / 100.0), 1, 100);
                }

                if (s.TrainerPokemon == TrainerPokemonMode.Unchanged || mon.Species < 1 || mon.Species > ctx.SpeciesCount)
                {
                    continue;
                }

                List<int> from = theme is { } t && byType[t].Count > 0 ? byType[t] : pool;
                mon.Species = ctx.PickSimilar(mon.Species, from, s.ShouldTrainersKeepSimilarStrength, x => !used.Contains(x));
                used.Add(mon.Species);
                mon.Form = 0;
                if (trainer.HasMoves)
                {
                    List<int> known = learnsets.TryGetValue(mon.Species, out Learnset? ls)
                        ? ls.Entries.Where(e => e.Level <= mon.Level).Select(e => e.Move).Distinct().TakeLast(4).ToList()
                        : [];
                    for (int i = 0; i < 4; i++)
                    {
                        mon.Moves[i] = (ushort)(i < known.Count ? known[i] : 0);
                    }

                    if (known.Count == 0)
                    {
                        mon.Moves[0] = 33; // Tackle
                    }
                }
            }

            string cls = classes.ElementAtOrDefault(trainer.Class) ?? "";
            string label = $"{cls} {names.ElementAtOrDefault(trainer.Index)}".Trim();
            ctx.Log.Line($"#{trainer.Index,-4} {label}{(theme is { } th ? $" [{ctx.TypeName(th)}]" : "")} : "
                + string.Join(", ", trainer.Team.Select(p => $"{ctx.SpeciesName(p.Species)} N{p.Level}")));
        }

        ctx.Project.SaveTrainers(trainers);
    }
}

/// <summary>Makes trade evolutions (and location-based ones absent from HGSS) playable in single player.</summary>
internal sealed class ImpossibleEvolutionsStep : IRandomizerStep
{
    private const int TradeLevel = 37;
    private const int LeafStone = 85;
    private const int DawnStone = 109;

    public string Name
    {
        get
        {
            return "Évolutions impossibles rendues possibles";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldFixImpossibleEvolutions;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Evolutions))
        {
            ctx.Log.Warn("Fichier des évolutions introuvable : étape ignorée.");
            return;
        }

        int gen = ctx.Game.Generation;
        bool isHgss = ctx.Game.Family == GameFamily.HeartGoldSoulSilver;
        List<EvolutionSet> sets = ctx.Project.LoadEvolutions();
        var changed = new List<EvolutionSet>();
        foreach (EvolutionSet set in sets.Where(e => e.Index >= 1 && e.Index <= ctx.SpeciesCount))
        {
            bool isModified = false;
            foreach (Evolution evo in set.Evolutions.ToList())
            {
                EvolutionMethod method = set.MethodOf(evo);
                string before = method.Label();
                (EvolutionMethod Method, int Param)? fix = method switch
                {
                    EvolutionMethod.Trade => (EvolutionMethod.Level, TradeLevel),
                    EvolutionMethod.TradeItem => (EvolutionMethod.HeldItemDay, evo.Parameter),
                    // Karrablast (588) ↔ Shelmet (616): level up with the other species in the party.
                    EvolutionMethod.TradeSpecies => (EvolutionMethod.PartySpecies, set.Index == 588 ? 616 : 588),
                    EvolutionMethod.LevelMagneticField when isHgss => (EvolutionMethod.Level, 40),
                    EvolutionMethod.LevelMossRock when isHgss => (EvolutionMethod.UseItem, LeafStone),
                    EvolutionMethod.LevelIceRock when isHgss => (EvolutionMethod.UseItem, DawnStone),
                    _ => null,
                };
                if (fix is not { } f)
                {
                    continue;
                }

                evo.MethodCode = EvolutionMethods.ToCode(gen, f.Method);
                evo.Parameter = f.Param;
                isModified = true;
                string param = f.Method.ParameterKind() switch
                {
                    EvolutionParameterKind.Level => $" {f.Param}",
                    EvolutionParameterKind.Item => $" ({ctx.Project.ItemNames.ElementAtOrDefault(f.Param)})",
                    EvolutionParameterKind.Species => $" ({ctx.SpeciesName(f.Param)})",
                    _ => "",
                };
                ctx.Log.Line($"{ctx.SpeciesName(set.Index),-12} → {ctx.SpeciesName(evo.Target)} : {before} ⇒ {f.Method.Label()}{param}");

                // Held item: day AND night, if a slot is free.
                if (f.Method == EvolutionMethod.HeldItemDay && set.Evolutions.Count < EvolutionSet.SlotCount)
                {
                    set.Evolutions.Add(new Evolution(EvolutionMethods.ToCode(gen, EvolutionMethod.HeldItemNight), f.Param, evo.Target));
                }
            }

            if (isModified)
            {
                changed.Add(set);
            }
        }

        ctx.Project.SaveEvolutions(changed);
    }
}

/// <summary>Starters (Gen 4 and 5): random, random "3-stage", or chosen.</summary>
internal sealed class StartersStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Starters";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.Starters != StartersMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!Starters.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Emplacement des starters introuvable : inchangés.");
            return;
        }

        RandomizerSettings s = ctx.Settings;
        int[] chosen;
        if (s.Starters == StartersMode.Custom)
        {
            if (s.CustomStarters.Length != 3 || s.CustomStarters.Any(x => x < 1 || x > ctx.SpeciesCount))
            {
                ctx.Log.Warn("Starters personnalisés invalides (3 numéros entre 1 et le dernier Pokémon) : inchangés.");
                return;
            }

            chosen = s.CustomStarters;
        }
        else
        {
            (List<int> _, Dictionary<int, int> parent) = ctx.EvolutionOrder();
            var children = ctx.EvolutionLinks.GroupBy(l => l.From).ToDictionary(g => g.Key, g => g.Select(l => l.To).ToList());
            List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => !RandomizerContext.IsLegendary(x)).ToList(), "starters");
            if (s.Starters == StartersMode.RandomThreeStage)
            {
                // With a species restriction, the whole line must be allowed (otherwise the rival, who follows
                // the starter's line, would use an evolution from another generation or of another type).
                bool Ok(int x)
                {
                    return !ctx.HasSpeciesRestriction || ctx.IsAllowed(x);
                }

                var threeStage = pool.Where(x => !parent.ContainsKey(x)
                    && children.TryGetValue(x, out List<int>? c)
                    && c.Where(Ok).Any(m => children.TryGetValue(m, out List<int>? g) && g.Any(Ok))).ToList();
                if (threeStage.Count >= 3)
                {
                    pool = threeStage;
                }
                else
                {
                    ctx.Log.Warn("Pas assez de Pokémon à 3 stades : starters tirés parmi tous les Pokémon.");
                }
            }

            chosen = pool.OrderBy(_ => ctx.Rng.Next()).Take(3).ToArray();
        }

        int[] previous = Starters.Load(ctx.Project)!;
        Starters.Save(ctx.Project, chosen);
        int lines = Starters.UpdateTexts(ctx.Project, previous, chosen, ctx.Personal);
        ctx.Log.Line(string.Join(", ", chosen.Select(ctx.SpeciesName)));
        ctx.Log.Line($"{lines} ligne(s) de texte mise(s) à jour (présentation des starters).");
    }
}

/// <summary>Shiny rate (game code tweak; does not consume random numbers).</summary>
public sealed class ShinyRateStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Pokémon chromatiques";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShinyOdds > 0;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        int odds = ctx.Settings.ShinyOdds;
        if (!ShinyRate.SupportedOdds.Contains(odds))
        {
            ctx.Log.Warn($"Taux de chromatiques non pris en charge (1 sur {odds}) : inchangé.");
            return;
        }

        if (!ShinyRate.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Test des Pokémon chromatiques introuvable dans cette ROM : taux inchangé.");
            return;
        }

        ShinyRate.SetOdds(ctx.Project, odds);
        ctx.Log.Line($"Taux de Pokémon chromatiques : {ShinyRate.Describe(odds)}.");
    }
}

/// <summary>Growth speed (experience curves recomputed).</summary>
public sealed class ExperienceRateStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Vitesse d'expérience";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ExperiencePercent > 0;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        int percent = ctx.Settings.ExperiencePercent;
        if (!Tweaks.ExperienceRate.SupportedPercents.Contains(percent))
        {
            ctx.Log.Warn($"Multiplicateur d'expérience non pris en charge ({percent} %) : inchangé.");
            return;
        }

        if (!Tweaks.ExperienceRate.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Courbes d'expérience introuvables dans cette ROM : inchangées.");
            return;
        }

        Tweaks.ExperienceRate.SetPercent(ctx.Project, percent);
        ctx.Log.Line($"Expérience : {Tweaks.ExperienceRate.Describe(percent)}.");
    }
}

/// <summary>Code tweaks: instant text and National Pokédex from the start (Gen 4 and 5), reusable TMs (Gen
/// 4).</summary>
public sealed class CodeTweaksStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Retouches du jeu";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.HasInstantText || s.HasReusableTms || s.HasNationalDexAtStart || s.HasFrequentPokerus
            || s.DifficultyMode != Tweaks.DifficultySetting.Original;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        RandomizerSettings s = ctx.Settings;
        void Tweak(bool isWanted, string label, Func<RomProject, bool> supported, Action<RomProject, bool> set)
        {
            if (!isWanted)
            {
                return;
            }

            if (!supported(ctx.Project))
            {
                ctx.Log.Warn($"{label} : non disponible pour ce jeu.");
                return;
            }

            set(ctx.Project, true);
            ctx.Log.Line($"{label} : activé.");
        }

        Tweak(s.HasInstantText, "Texte instantané", Tweaks.InstantText.IsSupported, Tweaks.InstantText.SetEnabled);
        Tweak(s.HasReusableTms, "CT réutilisables", Tweaks.ReusableTms.IsSupported, Tweaks.ReusableTms.SetEnabled);
        Tweak(s.HasNationalDexAtStart, "Pokédex National dès le départ", Tweaks.NationalDexAtStart.IsSupported, Tweaks.NationalDexAtStart.SetEnabled);
        Tweak(s.HasFrequentPokerus, "Pokérus dès le premier combat", Tweaks.FrequentPokerus.IsSupported, Tweaks.FrequentPokerus.SetEnabled);
        if (s.DifficultyMode == Tweaks.DifficultySetting.Original)
        {
            return;
        }

        if (!Tweaks.DifficultyMode.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Mode de difficulté : non disponible pour ce jeu (Noir 2 et Blanc 2 uniquement).");
            return;
        }

        Tweaks.DifficultyMode.Set(ctx.Project, s.DifficultyMode);
        ctx.Log.Line($"Mode de difficulté : {Tweaks.DifficultyMode.Labels[(int)s.DifficultyMode]}.");
    }
}
