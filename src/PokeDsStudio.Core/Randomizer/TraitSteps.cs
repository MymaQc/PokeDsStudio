using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Base stats: shuffle of the 6 stats or random redistribution with a constant total.</summary>
internal sealed class BaseStatsStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Statistiques de base";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.BaseStats != BaseStatsMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        (List<int> order, Dictionary<int, int> parent) = ctx.EvolutionOrder();
        // To follow evolutions, the "shape" chosen for the pre-evolution is remembered:
        // permutation (shuffle) or proportions (redistribution), reapplied to the evolution's total.
        var permutations = new Dictionary<int, int[]>();
        var proportions = new Dictionary<int, double[]>();

        foreach (int species in order)
        {
            PokemonPersonal p = ctx.Personal[species];
            int[] original = p.BaseStats.Select(b => (int)b).ToArray();
            int total = original.Sum();
            bool shouldInherit = ctx.Settings.ShouldBaseStatsFollowEvolutions && parent.ContainsKey(species);
            int root = shouldInherit ? parent[species] : species;

            int[] result;
            if (ctx.Settings.BaseStats == BaseStatsMode.Shuffle)
            {
                int[] perm = shouldInherit && permutations.TryGetValue(root, out int[]? inherited)
                    ? inherited
                    : Enumerable.Range(0, 6).OrderBy(_ => ctx.Rng.Next()).ToArray();
                permutations[species] = perm;
                result = perm.Select(i => original[i]).ToArray();
            }
            else
            {
                double[] weights = shouldInherit && proportions.TryGetValue(root, out double[]? w)
                    ? w
                    : Enumerable.Range(0, 6).Select(_ => 0.5 + ctx.Rng.NextDouble()).ToArray();
                proportions[species] = weights;
                result = Redistribute(total, weights, species == 292 /* Shedinja: 1 HP*/);
            }

            for (int i = 0; i < 6; i++)
            {
                p.BaseStats[i] = (byte)result[i];
            }

            ctx.IsPersonalModified = true;
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {string.Join('/', original)} → {string.Join('/', result)} (total {result.Sum()})");
        }
    }

    /// <summary>Distributes <paramref name="total"/> according to weights, with bounds 10..255 (HP ≥ 20).</summary>
    internal static int[] Redistribute(int total, double[] weights, bool keepHpOne)
    {
        int[] result = new int[6];
        int startStat = 0;
        if (keepHpOne)
        {
            result[0] = 1;
            total -= 1;
            startStat = 1;
        }

        double sum = weights.Skip(startStat).Sum();
        for (int i = startStat; i < 6; i++)
        {
            result[i] = (int)Math.Round(total * weights[i] / sum);
        }

        for (int i = startStat; i < 6; i++)
        {
            result[i] = Math.Clamp(result[i], i == 0 ? 20 : 10, 255);
        }

        // Fine adjustment to land exactly on the total (within the bounds).
        int diff = total - result.Skip(startStat).Sum();
        for (int guard = 0; diff != 0 && guard < 10_000; guard++)
        {
            int i = startStat + guard % (6 - startStat);
            int min = i == 0 ? 20 : 10;
            if (diff > 0 && result[i] < 255)
            {
                result[i]++;
                diff--;
            }
            else if (diff < 0 && result[i] > min)
            {
                result[i]--;
                diff++;
            }
        }

        return result;
    }
}

/// <summary>Random types, optionally kept along evolution families.</summary>
internal sealed class TypesStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Types";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.Types != TypesMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        (List<int> order, Dictionary<int, int> parent) = ctx.EvolutionOrder();
        IReadOnlyList<int> types = ctx.ValidTypes;
        foreach (int species in order)
        {
            PokemonPersonal p = ctx.Personal[species];
            string before = Describe(ctx, p);
            if (ctx.Settings.ShouldTypesFollowEvolutions && parent.TryGetValue(species, out int pre))
            {
                PokemonPersonal from = ctx.Personal[pre];
                p.Type1 = from.Type1;
                p.Type2 = from.Type2;
                // An evolution of a single-type Pokémon sometimes gains a second type (like Charizard).
                if (p.Type1 == p.Type2 && ctx.Chance(35))
                {
                    p.Type2 = (byte)ctx.Pick(types.Where(t => t != p.Type1).ToList());
                }
            }
            else
            {
                p.Type1 = (byte)ctx.Pick(types);
                p.Type2 = ctx.Chance(ctx.Settings.DualTypePercent)
                    ? (byte)ctx.Pick(types.Where(t => t != p.Type1).ToList())
                    : p.Type1;
            }

            ctx.IsPersonalModified = true;
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {before} → {Describe(ctx, p)}");
        }
    }

    private static string Describe(RandomizerContext ctx, PokemonPersonal p)
    {
        return p.Type1 == p.Type2 ? ctx.TypeName(p.Type1) : $"{ctx.TypeName(p.Type1)}/{ctx.TypeName(p.Type2)}";
    }
}

/// <summary>Random Abilities, with configurable bans.</summary>
internal sealed class AbilitiesStep : IRandomizerStep
{
    // Same IDs in Gen 4 and 5.
    internal const int WonderGuard = 25;
    internal static readonly int[] s_trapping = [23, 42, 71];            // Shadow Tag, Magnet Pull, Arena Trap
    internal static readonly int[] s_negative = [54, 112, 129];          // Truant, Slow Start, Defeatist (Gen 5)
    internal static readonly int[] s_unusable = [121, 149, 161];         // Multitype, Illusion, Zen Mode (tied to a species)

    public string Name
    {
        get
        {
            return "Talents";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.Abilities != AbilitiesMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        int count = ctx.Project.AbilityNames.Count;
        var pool = Enumerable.Range(1, count - 1)
            .Where(a => !s_unusable.Contains(a))
            .Where(a => !ctx.Settings.ShouldBanWonderGuard || a != WonderGuard)
            .Where(a => !ctx.Settings.ShouldBanTrappingAbilities || !s_trapping.Contains(a))
            .Where(a => !ctx.Settings.ShouldBanNegativeAbilities || !s_negative.Contains(a))
            .Where(a => !string.IsNullOrWhiteSpace(ctx.Project.AbilityNames[a]) && ctx.Project.AbilityNames[a] != "-")
            .ToList();

        (List<int> order, Dictionary<int, int> parent) = ctx.EvolutionOrder();
        int slots = ctx.Game.Generation == 5 ? 3 : 2;
        foreach (int species in order)
        {
            PokemonPersonal p = ctx.Personal[species];
            if (ctx.Settings.ShouldAbilitiesFollowEvolutions && parent.TryGetValue(species, out int pre))
            {
                for (int i = 0; i < slots; i++)
                {
                    p.Abilities[i] = ctx.Personal[pre].Abilities[i];
                }
            }
            else
            {
                int[] chosen = pool.OrderBy(_ => ctx.Rng.Next()).Take(slots).ToArray();
                for (int i = 0; i < slots; i++)
                {
                    p.Abilities[i] = (byte)chosen[i];
                }
                // About 1 Pokémon in 5 has only one Ability (both slots identical).
                if (ctx.Rng.Next(100) < 20)
                {
                    p.Abilities[1] = p.Abilities[0];
                }
            }

            ctx.IsPersonalModified = true;
            IEnumerable<string> names = p.Abilities.Take(slots).Where(a => a != 0).Distinct().Select(a => ctx.Project.AbilityNames[a]);
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {string.Join(", ", names)}");
        }
    }
}

/// <summary>TM/HM compatibility: random, type preference (requires the TM list) or total.</summary>
internal sealed class TmCompatibilityStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Compatibilité CT/CS";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.TmCompatibility != TmCompatibilityMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        // Gen 4: TM01-92 then HM01-08 (100 bits); Gen 5: TM01-92, HM01-06, TM93-95 (101 bits).
        int machines = MachineTable.CountFor(ctx.Game.Generation);
        IReadOnlyList<int>? moveTypes = null;
        if (ctx.Settings.TmCompatibility == TmCompatibilityMode.PreferSameType && ctx.MachineMoves is { } mm && ctx.MoveTypes is { } mt)
        {
            moveTypes = mm.Select(m => m < mt.Count ? mt[m] : -1).ToList();
        }

        if (ctx.Settings.TmCompatibility == TmCompatibilityMode.PreferSameType && moveTypes is null)
        {
            ctx.Log.Warn("Types des CT inconnus : compatibilité aléatoire simple utilisée.");
        }

        foreach (int species in ctx.AllSpecies)
        {
            PokemonPersonal p = ctx.Personal[species];
            int compatible = 0;
            for (int m = 0; m < machines; m++)
            {
                bool isHm = MachineTable.IsHmIndex(ctx.Game.Generation, m);
                bool value = ctx.Settings.TmCompatibility switch
                {
                    TmCompatibilityMode.Full => true,
                    // HMs keep their original compatibility so as never to block progression.
                    _ when isHm => p.TmCompatibility[m],
                    TmCompatibilityMode.PreferSameType when moveTypes is not null && m < moveTypes.Count =>
                        moveTypes[m] == p.Type1 || moveTypes[m] == p.Type2
                            ? ctx.Chance(90)
                            : moveTypes[m] == 0 ? ctx.Chance(50) : ctx.Chance(Math.Max(5, ctx.Settings.TmCompatibilityPercent / 2)),
                    _ => ctx.Chance(ctx.Settings.TmCompatibilityPercent),
                };
                p.TmCompatibility[m] = value;
                if (value)
                {
                    compatible++;
                }
            }

            ctx.IsPersonalModified = true;
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {compatible} CT/CS compatibles");
        }
    }
}

internal sealed class CatchRateStep : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Taux de capture minimum";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return s.MinimumCatchRate > 0;
    }

    public void Apply(RandomizerContext ctx)
    {
        int changed = 0;
        foreach (int species in ctx.AllSpecies)
        {
            PokemonPersonal p = ctx.Personal[species];
            if (p.CatchRate < ctx.Settings.MinimumCatchRate)
            {
                p.CatchRate = (byte)Math.Min(255, ctx.Settings.MinimumCatchRate);
                changed++;
            }
        }

        ctx.IsPersonalModified = true;
        ctx.Log.Line($"{changed} espèces relevées à un taux de capture de {ctx.Settings.MinimumCatchRate}.");
    }
}
