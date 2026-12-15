using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Options for level-up moves used by <see cref="MovesetsStep"/>: Metronome only,
/// damaging moves by increasing power, unbalanced moves banned, "good" moves.
/// None of these functions draws a random number (except through the lists they provide).
/// </summary>
internal static class MovesetOptions
{
    public const int Metronome = 118;

    /// <summary>
    /// "Unbalanced" moves (list from Universal Pokemon Randomizer): fixed damage that is formidable early in
    /// the game (Sonic Boom 49, Dragon Rage 82) and one-hit KOs (Guillotine 12, Horn Drill 32, Fissure 90, Sheer Cold
    /// 329). Spore and Dark Void stay allowed: very strong, but not "broken" to the same degree.
    /// </summary>
    public static readonly HashSet<int> BrokenMoves = [12, 32, 49, 82, 90, 329];

    /// <summary>
    /// Damaging moves that do not count as "good": they faint the user, miss outside
    /// specific conditions, or require a turn without being hit (Selfdestruct, Explosion, Dream Eater, Focus Punch,
    /// Snore, Last Resort, Synchronoise).
    /// </summary>
    private static readonly HashSet<int> s_notGoodDamaging = [120, 153, 138, 264, 173, 387, 485];

    /// <summary>
    /// "Good" damaging moves (UPR rule): power ≥ 100, or ≥ 50 with accuracy ≥ 90%
    /// (0 = never misses). Powers and accuracies are read from the ROM.
    /// </summary>
    public static List<int> GoodDamagingMoves(RandomizerContext ctx, IReadOnlyList<int> candidates)
    {
        IReadOnlyList<int>? powers = ctx.MovePowers;
        if (powers is null || !ctx.Project.Has(GameFile.Moves))
        {
            return [];
        }

        var accuracy = ctx.Project.LoadMoves().Select(m => (int)m.Accuracy).ToList();
        return candidates.Where(m => m < powers.Count && m < accuracy.Count && !s_notGoodDamaging.Contains(m)
                && (powers[m] >= 100 || (powers[m] >= 50 && (accuracy[m] >= 90 || accuracy[m] == 0))))
            .ToList();
    }

    /// <summary>
    /// Damaging moves (power &gt; 1; fixed-damage moves have a power of 1) are distributed by
    /// increasing power across the slots they occupied; status moves do not move.
    /// Returns true if the list changed.
    /// </summary>
    public static bool ReorderDamaging(List<LearnsetEntry> entries, IReadOnlyList<int> powers)
    {
        int Power(int move)
        {
            return move >= 0 && move < powers.Count ? powers[move] : 0;
        }

        var slots = Enumerable.Range(0, entries.Count).Where(i => Power(entries[i].Move) > 1).ToList();
        var sorted = slots.Select(i => entries[i].Move).OrderBy(Power).ToList(); // stable sort
        bool hasChanged = false;
        for (int k = 0; k < slots.Count; k++)
        {
            if (entries[slots[k]].Move == sorted[k])
            {
                continue;
            }

            entries[slots[k]] = entries[slots[k]] with { Move = sorted[k] };
            hasChanged = true;
        }

        return hasChanged;
    }

    /// <summary>Original moves kept, damaging ones reordered by increasing power.</summary>
    public static void ReorderOriginal(RandomizerContext ctx)
    {
        if (ctx.MovePowers is not { } powers)
        {
            ctx.Log.Warn("Puissance des capacités indisponible : attaques laissées dans leur ordre d'origine.");
            return;
        }

        List<Learnset> learnsets = ctx.Project.LoadLearnsets();
        var changed = new List<Learnset>();
        foreach (Learnset ls in learnsets.Where(l => l.Index >= 1 && l.Index < ctx.Personal.Count && l.Entries.Count > 0))
        {
            if (!ReorderDamaging(ls.Entries, powers))
            {
                continue;
            }

            changed.Add(ls);
            if (ls.Index <= ctx.SpeciesCount)
            {
                ctx.Log.Line($"{ctx.SpeciesName(ls.Index),-12} {string.Join(", ", ls.Entries.Select(e => $"{e.Level}:{ctx.Project.MoveNames.ElementAtOrDefault(e.Move)}"))}");
            }
        }

        ctx.Project.SaveLearnsets(changed);
        ctx.Log.Line();
        ctx.Log.Line($"{changed.Count} liste(s) réordonnée(s) : attaques offensives par puissance croissante.");
    }

    /// <summary>
    /// "Metronome only" mode (as in UPR): each list becomes "Metronome at level 1". Trainers' custom
    /// moves follow in <see cref="MetronomeTrainersStep"/>. TMs, move tutors
    /// and Egg moves are not modified.
    /// </summary>
    public static void ApplyMetronomeOnly(RandomizerContext ctx)
    {
        List<Learnset> learnsets = ctx.Project.LoadLearnsets();
        int count = 0;
        foreach (Learnset ls in learnsets.Where(l => l.Index >= 1 && l.Index < ctx.Personal.Count && l.Entries.Count > 0))
        {
            ls.Entries.Clear();
            ls.Entries.Add(new LearnsetEntry(1, Metronome));
            count++;
        }

        ctx.Project.SaveLearnsets(learnsets);
        ctx.Log.Line($"{count} liste(s) remplacée(s) par {ctx.Project.MoveNames.ElementAtOrDefault(Metronome)} au niveau 1.");
    }
}

/// <summary>
/// Evolutions without time of day (no random draw; after all existing steps):
/// <list type="bullet">
/// <item>friendship (day) / friendship (night) → friendship, at any time;</item>
/// <item>if a species has both (Eevee → Espeon / Umbreon), they would remain mixed up: the "day" evolution
/// switches to the Sun Stone, the "night" evolution to the Moon Stone (as in UPR), or to another stone if
/// the species already uses that one;</item>
/// <item>level up while holding an item (day) or (night) → the other time is added (same item, same evolution),
/// because the game has no "held item" method without a time of day. Coordinated with
/// <see cref="ImpossibleEvolutionsStep"/>, which already adds the "night" version of trade evolutions with an
/// item.</item> </list>
/// </summary>
internal sealed class TimeBasedEvolutionsStep : IRandomizerStep
{
    /// <summary>Stones (same item numbers in Gen 4 and 5): Sun, Moon, then Shiny, Dusk, Dawn, Fire, Thunder, Water,
    /// Leaf.</summary>
    internal const int SunStone = 80;
    internal const int MoonStone = 81;
    private static readonly int[] s_otherStones = [107, 108, 109, 82, 83, 84, 85];

    public string Name
    {
        get
        {
            return "Évolutions sans moment de la journée";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldRemoveTimeBasedEvolutions;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Evolutions))
        {
            ctx.Log.Warn("Fichier des évolutions introuvable : étape ignorée.");
            return;
        }

        int gen = ctx.Game.Generation;
        List<EvolutionSet> sets = ctx.Project.LoadEvolutions();
        var changed = new List<EvolutionSet>();
        foreach (EvolutionSet set in sets.Where(e => e.Index >= 1 && e.Evolutions.Count > 0))
        {
            bool isModified = false;
            void Log(Evolution evo, string before, string after)
            {
                isModified = true;
                ctx.Log.Line($"{ctx.SpeciesName(set.Index),-12} → {ctx.SpeciesName(evo.Target)} : {before} ⇒ {after}");
            }

            string ItemName(int item)
            {
                return ctx.Project.ItemNames.ElementAtOrDefault(item) ?? $"objet {item}";
            }

            // 1) Friendship day / night.
            var day = set.Evolutions.Where(e => set.MethodOf(e) == EvolutionMethod.FriendshipDay).ToList();
            var night = set.Evolutions.Where(e => set.MethodOf(e) == EvolutionMethod.FriendshipNight).ToList();
            bool isSplit = day.Count > 0 && night.Count > 0 && day.Concat(night).Select(e => e.Target).Distinct().Count() > 1;
            foreach (Evolution evo in day.Concat(night))
            {
                string before = set.MethodOf(evo).Label();
                bool hasConflict = isSplit || set.Evolutions.Any(e => e != evo && e.Target != evo.Target
                    && set.MethodOf(e) == EvolutionMethod.Friendship);
                if (!hasConflict)
                {
                    evo.MethodCode = EvolutionMethods.ToCode(gen, EvolutionMethod.Friendship);
                    evo.Parameter = 0;
                    Log(evo, before, EvolutionMethod.Friendship.Label());
                    continue;
                }
                // Two friendship evolutions would be mixed up: each switches to a free stone.
                var usedItems = set.Evolutions.Where(e => e != evo && set.MethodOf(e).ParameterKind() == EvolutionParameterKind.Item)
                    .Select(e => e.Parameter).ToHashSet();
                int preferred = set.MethodOf(evo) == EvolutionMethod.FriendshipDay ? SunStone : MoonStone;
                int stone = new[] { preferred, preferred == SunStone ? MoonStone : SunStone }.Concat(s_otherStones)
                    .First(s => !usedItems.Contains(s));
                evo.MethodCode = EvolutionMethods.ToCode(gen, EvolutionMethod.UseItem);
                evo.Parameter = stone;
                Log(evo, before, $"{EvolutionMethod.UseItem.Label()} ({ItemName(stone)})");
            }

            // 2) Held item day / night: the other time is added.
            foreach (Evolution evo in set.Evolutions.ToList())
            {
                EvolutionMethod method = set.MethodOf(evo);
                if (method is not (EvolutionMethod.HeldItemDay or EvolutionMethod.HeldItemNight))
                {
                    continue;
                }

                EvolutionMethod other = method == EvolutionMethod.HeldItemDay ? EvolutionMethod.HeldItemNight : EvolutionMethod.HeldItemDay;
                Evolution? existing = set.Evolutions.FirstOrDefault(e => set.MethodOf(e) == other && e.Parameter == evo.Parameter);
                if (existing is not null)
                {
                    if (existing.Target != evo.Target)
                    {
                        ctx.Log.Warn($"{ctx.SpeciesName(set.Index)} : {ItemName(evo.Parameter)} mène à deux évolutions selon le moment de la journée — laissé tel quel.");
                    }

                    continue; // already possible at any time
                }

                if (set.Evolutions.Count >= EvolutionSet.SlotCount)
                {
                    ctx.Log.Warn($"{ctx.SpeciesName(set.Index)} → {ctx.SpeciesName(evo.Target)} : plus d'emplacement libre, reste « {method.Label()} ».");
                    continue;
                }

                set.Evolutions.Add(new Evolution(EvolutionMethods.ToCode(gen, other), evo.Parameter, evo.Target));
                Log(evo, $"{method.Label()} ({ItemName(evo.Parameter)})", "jour et nuit");
            }

            if (isModified)
            {
                changed.Add(set);
            }
        }

        ctx.Project.SaveEvolutions(changed);
        if (changed.Count == 0)
        {
            ctx.Log.Line("Aucune évolution liée au moment de la journée.");
        }
    }
}

/// <summary>
/// Easier evolutions (no random draw; after all existing steps), UPR rule
/// ("condense evolution levels"): an evolution by level beyond level N is brought down to N;
/// if the resulting species still evolves (intermediate stage), the cap is ⌈3N/4⌉ (30 for N = 40), which
/// keeps a gap between the stages of a 3-stage line (Dragonair 30 → Dragonite 40 instead of 30 → 55).
/// The friendship threshold (220) is hard-coded in the game program, not in the data: it is not modified.
/// </summary>
internal sealed class EasierEvolutionsStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Évolutions plus faciles";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.EvolutionsMaxLevel > 0;
    }

    public static int IntermediateCap(int maxLevel)
    {
        return (int)Math.Ceiling(maxLevel * 0.75);
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Evolutions))
        {
            ctx.Log.Warn("Fichier des évolutions introuvable : étape ignorée.");
            return;
        }

        int max = Math.Clamp(ctx.Settings.EvolutionsMaxLevel, 2, 100);
        int intermediate = IntermediateCap(max);
        ctx.Log.Line($"Niveau maximum : {max} ({intermediate} pour un stade intermédiaire).");
        List<EvolutionSet> sets = ctx.Project.LoadEvolutions();
        bool Evolves(int species)
        {
            return species >= 1 && species < sets.Count && sets[species].Evolutions.Any(e => e.Target > 0);
        }

        var changed = new List<EvolutionSet>();
        foreach (EvolutionSet set in sets.Where(e => e.Index >= 1))
        {
            bool isModified = false;
            foreach (Evolution evo in set.Evolutions)
            {
                EvolutionMethod method = set.MethodOf(evo);
                if (method.ParameterKind() != EvolutionParameterKind.Level)
                {
                    continue;
                }

                int cap = Evolves(evo.Target) && evo.Target != set.Index ? intermediate : max;
                if (evo.Parameter <= cap)
                {
                    continue;
                }

                ctx.Log.Line($"{ctx.SpeciesName(set.Index),-12} → {ctx.SpeciesName(evo.Target)} : {method.Label()} {evo.Parameter} ⇒ {cap}");
                evo.Parameter = cap;
                isModified = true;
            }

            if (isModified)
            {
                changed.Add(set);
            }
        }

        ctx.Project.SaveEvolutions(changed);
        if (changed.Count == 0)
        {
            ctx.Log.Line("Aucune évolution au-delà de ce niveau.");
        }
    }
}

/// <summary>
/// "Metronome only" mode: Pokémon of trainers with custom moves only know
/// Metronome (the others take their moves from the level-up lists, already reduced to Metronome).
/// </summary>
internal sealed class MetronomeTrainersStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Dresseurs : Métronome seul";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.Movesets == MovesetsMode.MetronomeOnly;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.TrainerData) || !ctx.Project.Has(GameFile.TrainerPokemon))
        {
            ctx.Log.Warn("Fichiers des dresseurs introuvables : attaques des dresseurs inchangées.");
            return;
        }

        var trainers = ctx.Project.LoadTrainers().Where(t => t.HasMoves && t.Team.Count > 0).ToList();
        foreach (TrainerPokemon mon in trainers.SelectMany(t => t.Team))
        {
            mon.Moves[0] = MovesetOptions.Metronome;
            for (int i = 1; i < 4; i++)
            {
                mon.Moves[i] = 0;
            }
        }

        ctx.Project.SaveTrainers(trainers);
        ctx.Log.Line($"{trainers.Count} dresseur(s) à attaques personnalisées : uniquement {ctx.Project.MoveNames.ElementAtOrDefault(MovesetOptions.Metronome)}.");
    }
}
