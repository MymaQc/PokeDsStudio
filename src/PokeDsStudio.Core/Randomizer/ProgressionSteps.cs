using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// "Everyone evolves": each species that does not evolve (except legendaries) receives a level-based evolution into
/// a stronger species (higher base stat total, at most +25% if possible), never a loop.
/// Several species can lead to the same one (the games keep Eggs in a separate table), but the least
/// used targets go first. Level: 10 more than the previous evolution, or based on power for a species without a
/// pre-evolution (30 for 300, 50 for 500), between 20 and 80. Respects "at most 3 stages".
/// Placed right after "Evolutions": the options that follow families see the new evolutions.
/// Only draws randomly if the option is checked.
/// </summary>
internal sealed class EveryoneEvolvesStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Tout le monde évolue";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldEveryoneEvolve;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Evolutions))
        {
            ctx.Log.Warn("Fichier des évolutions introuvable : étape ignorée.");
            return;
        }

        List<EvolutionSet> sets = ctx.Project.LoadEvolutions();
        var byIndex = sets.Where(e => e.Index >= 1 && e.Index <= ctx.SpeciesCount).ToDictionary(e => e.Index);
        var parents = new Dictionary<int, List<int>>();
        var children = new Dictionary<int, List<int>>();
        void Link(int from, int to)
        {
            (parents.TryGetValue(to, out List<int>? up) ? up : parents[to] = []).Add(from);
            (children.TryGetValue(from, out List<int>? down) ? down : children[from] = []).Add(to);
        }

        foreach (EvolutionSet set in byIndex.Values)
        {
            foreach (Evolution v in set.Evolutions.Where(v => v.Target >= 1 && v.Target <= ctx.SpeciesCount && v.Target != set.Index))
            {
                Link(set.Index, v.Target);
            }
        }

        // Stages above (pre-evolutions) and below (evolutions), the longest path.
        int Depth(int s, int guard = 0)
        {
            return guard > 10 ? 9 : parents.TryGetValue(s, out List<int>? up) && up.Count > 0 ? 1 + up.Max(x => Depth(x, guard + 1)) : 0;
        }

        int Height(int s, int guard = 0)
        {
            return guard > 10 ? 9 : children.TryGetValue(s, out List<int>? down) && down.Count > 0 ? 1 + down.Max(x => Height(x, guard + 1)) : 0;
        }

        bool Reaches(int from, int to)
        {
            var seen = new HashSet<int>();
            var stack = new Stack<int>([from]);
            while (stack.TryPop(out int s))
            {
                if (s == to)
                {
                    return true;
                }

                if (seen.Add(s) && children.TryGetValue(s, out List<int>? down))
                {
                    foreach (int d in down)
                    {
                        stack.Push(d);
                    }
                }
            }

            return false;
        }

        int levelCode = EvolutionMethods.ToCode(ctx.Game.Generation, EvolutionMethod.Level);
        bool hasStageLimit = ctx.Settings.ShouldLimitEvolutionsToThreeStages;
        var pool = ctx.AllSpecies.Where(s => !RandomizerContext.IsLegendary(s)).ToList();
        // Weakest first: they have the most candidates, the strongest take what is left.
        var finals = pool.Where(s => byIndex.ContainsKey(s) && !children.ContainsKey(s) && byIndex[s].Evolutions.Count < EvolutionSet.SlotCount)
            .OrderBy(ctx.Bst).ThenBy(s => s).ToList();
        var used = new Dictionary<int, int>();
        var changed = new List<EvolutionSet>();
        int none = 0;
        foreach (int source in finals)
        {
            int bst = ctx.Bst(source);
            bool Allowed(int t)
            {
                return t != source && ctx.Bst(t) > bst && !Reaches(t, source) && (!hasStageLimit || Depth(source) + 1 + Height(t) <= 2);
            }

            var candidates = pool.Where(Allowed).ToList();
            if (candidates.Count == 0)
            {
                none++;
                continue;
            }

            var close = candidates.Where(t => ctx.Bst(t) <= bst * 1.25).ToList();
            if (close.Count == 0)
            {
                close = candidates;
            }

            int least = close.Min(t => used.GetValueOrDefault(t));
            int target = ctx.Pick(close.Where(t => used.GetValueOrDefault(t) == least).ToList());
            used[target] = used.GetValueOrDefault(target) + 1;

            // Level: 10 more than the evolution that led to the species, otherwise based on power.
            int level = Math.Clamp(bst / 10, 20, 80);
            if (parents.TryGetValue(source, out List<int>? pres) && byIndex.TryGetValue(pres[0], out EvolutionSet? preSet))
            {
                Evolution? into = preSet.Evolutions.FirstOrDefault(v => v.Target == source && preSet.MethodOf(v) is EvolutionMethod.Level
                    or EvolutionMethod.LevelMale or EvolutionMethod.LevelFemale or EvolutionMethod.LevelAttackHigher
                    or EvolutionMethod.LevelDefenseHigher or EvolutionMethod.LevelAttackDefenseEqual);
                if (into is not null)
                {
                    level = Math.Clamp(into.Parameter + 10, 20, 80);
                }
            }

            EvolutionSet set = byIndex[source];
            set.Evolutions.Add(new Evolution(levelCode, level, target));
            Link(source, target);
            changed.Add(set);
            ctx.Log.Line($"{ctx.SpeciesName(source),-12} → {ctx.SpeciesName(target)} (niveau {level})");
        }

        if (none > 0)
        {
            ctx.Log.Line($"{none} espèce(s) sans évolution possible (aucune espèce plus forte disponible).");
        }

        ctx.Log.Line($"{changed.Count} évolution(s) ajoutée(s).");
        ctx.Project.SaveEvolutions(changed);
        ctx.EvolutionLinks = [.. ctx.EvolutionLinks, .. changed.Select(s => (s.Index, s.Evolutions[^1].Target))];
    }
}

/// <summary>
/// Held items added to wild Pokémon that have none: <see cref="RandomizerSettings.WildHeldItemsAddPercent"/>
/// % of the species (alternate forms excluded) receive an item in the common slot (50% of the Pokémon
/// encountered carry it). Added at the end of the list: existing seeds give the same result.
/// </summary>
internal sealed class WildHeldItemsAddStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Objets tenus ajoutés (Pokémon sauvages)";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.WildHeldItemsAddPercent > 0;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.PokemonPersonal))
        {
            ctx.Log.Warn("Données de base des Pokémon introuvables : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        List<int> pool = cat.HeldPool();
        int percent = Math.Clamp(ctx.Settings.WildHeldItemsAddPercent, 0, 100);
        int added = 0;
        foreach (int species in ctx.AllSpecies)
        {
            if (species >= ctx.Personal.Count)
            {
                break;
            }

            ushort[] held = ctx.Personal[species].HeldItems;
            if (held.Any(h => h != 0) || ctx.Rng.Next(100) >= percent)
            {
                continue;
            }

            held[0] = (ushort)ctx.Pick(pool);
            added++;
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} : {cat.Name(held[0])}");
        }

        ctx.Log.Line($"{added} espèce(s) reçoivent un objet.");
        if (added > 0)
        {
            ctx.IsPersonalModified = true;
        }
    }
}

/// <summary>
/// Progressive difficulty curve (see <see cref="DifficultyCurve"/>): no random draw; after the
/// trainers, before the options that depend on levels (fully evolved Pokémon, level caps).
/// </summary>
internal sealed class DifficultyCurveStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Courbe de difficulté";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.DifficultyStartPercent != 100 || s.DifficultyEndPercent != 100;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.TrainerData) || !ctx.Project.Has(GameFile.TrainerPokemon))
        {
            ctx.Log.Warn("Fichiers des dresseurs introuvables : étape ignorée.");
            return;
        }

        int start = Math.Clamp(ctx.Settings.DifficultyStartPercent, 50, 300);
        int end = Math.Clamp(ctx.Settings.DifficultyEndPercent, 50, 300);
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        IReadOnlyList<CurveSegment> before = DifficultyCurve.Compute(ctx.Project, trainers);
        int changed = DifficultyCurve.Apply(ctx.Project, trainers, start, end);
        ctx.Project.SaveTrainers(trainers);
        IReadOnlyList<CurveSegment> after = DifficultyCurve.Compute(ctx.Project, trainers);
        ctx.Log.Line($"Niveaux × {start} % (0 badge) → {end} % (Ligue) ; {changed} dresseur(s) modifié(s).");
        for (int i = 0; i < before.Count; i++)
        {
            ctx.Log.Line($"{before[i].Label(before.Count),-10} : moyenne {before[i].AverageLevel:0.#} → {after[i].AverageLevel:0.#}, champion {before[i].BossLevel} → {after[i].BossLevel}");
        }
    }
}

/// <summary>Starting items (see <see cref="StartingItems"/>): no random draw.</summary>
internal sealed class StartingItemsStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Objets de départ";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.StartingItems.Length >= 2;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!StartingItems.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Script du début de la partie introuvable : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        var items = ctx.Settings.StartingItems.Chunk(2).Where(c => c.Length == 2 && cat.IsValid(c[0]) && c[1] > 0)
            .Select(c => new StartingItem(c[0], Math.Min(c[1], StartingItems.MaxQuantity))).Take(StartingItems.MaxEntries).ToList();
        StartingItems.Set(ctx.Project, items);
        ctx.Log.Line($"Dans le sac {StartingItems.WhenText} : {string.Join(", ", items.Select(i => $"{cat.Name(i.Item)} × {i.Quantity}"))}.");
    }
}
