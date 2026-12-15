using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Core.Pokemon;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Base stats set to the values of a more recent generation. Placed first (before stat randomization);
/// no random draw, so the other steps give the same result for a given seed.
/// </summary>
public sealed class ModernBaseStatsStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Stats de base mises à jour";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.UpdateBaseStatsGeneration > 0;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        int target = ctx.Settings.UpdateBaseStatsGeneration;
        int changed = 0;
        foreach ((int species, (int Stat, int Value)[] stats) in ModernData.BaseStatsFor(target, ctx.Game.Generation))
        {
            if (species >= ctx.Personal.Count || species > ctx.SpeciesCount)
            {
                continue;
            }

            PokemonPersonal p = ctx.Personal[species];
            string before = string.Join('/', p.BaseStats);
            foreach ((int stat, int value) in stats)
            {
                p.BaseStats[stat] = (byte)value;
            }

            string after = string.Join('/', p.BaseStats);
            if (before == after)
            {
                continue;
            }

            ctx.IsPersonalModified = true;
            changed++;
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {before} → {after}");
        }

        ctx.Log.Line($"{changed} Pokémon mis aux stats de la {target}e génération.");
    }
}

/// <summary>
/// Moves: update to a recent generation, then random power, accuracy, PP, type and category.
/// Placed first so that the following steps ("same type" level-up moves, TMs…) see the new values.
/// Uses its own generator (derived from the seed): the other steps draw exactly the same numbers.
/// </summary>
public sealed class MoveDataStep : IRandomizerStep
{
    /// <summary>Move number of Struggle, which is never modified.</summary>
    public const int Struggle = 165;

    /// <summary>One-hit KO moves (Guillotine, Horn Drill, Fissure, Sheer Cold): accuracy untouched.</summary>
    private static readonly HashSet<int> s_oneHitKo = [12, 32, 90, 329];

    /// <summary>
    /// Moves whose stored power means nothing (fixed or computed damage: Seismic Toss, Return,
    /// Low Kick, Hidden Power, Gyro Ball…): power unchanged.
    /// </summary>
    private static readonly HashSet<int> s_specialPower =
    [
        12, 32, 49, 67, 68, 69, 82, 90, 101, 117, 149, 162, 165, 167, 175, 179, 216, 217, 218, 222, 237, 243,
        251, 255, 283, 329, 360, 363, 368, 374, 376, 378, 386, 447, 462, 484, 486, 500, 515, 535,
    ];

    /// <summary>Multi-hit moves → average number of hits (the drawn power is divided by that amount).</summary>
    private static readonly Dictionary<int, int> s_multiHit = new()
    {
        [3] = 3,
        [4] = 3,
        [24] = 2,
        [31] = 3,
        [41] = 2,
        [42] = 3,
        [131] = 3,
        [140] = 3,
        [154] = 3,
        [155] = 2,
        [198] = 3,
        [292] = 3,
        [331] = 3,
        [333] = 3,
        [350] = 3,
        [458] = 2,
        [530] = 2,
        [541] = 3,
        [544] = 2,
    };

    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Données des capacités";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.UpdateMovesGeneration > 0 || s.ShouldRandomizeMovePower || s.ShouldRandomizeMoveAccuracy || s.ShouldRandomizeMovePP
            || s.ShouldRandomizeMoveTypes || s.ShouldRandomizeMoveCategories;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Moves))
        {
            ctx.Log.Warn("Fichier des capacités introuvable : étape ignorée.");
            return;
        }

        RandomizerSettings s = ctx.Settings;
        List<MoveData> moves = ctx.Project.LoadMoves();
        var before = moves.Select(m => m.Write()).ToList();
        int count = Math.Min(ctx.MoveCount, moves.Count - 1);
        bool isGen4 = ctx.Game.Generation == 4;

        if (s.UpdateMovesGeneration > 0)
        {
            int updated = ModernData.ApplyMoveUpdates(moves, s.UpdateMovesGeneration, ctx.Game.Generation);
            ctx.Log.Line($"{updated} capacités mises aux valeurs de la {s.UpdateMovesGeneration}e génération.");
        }

        var rng = new Random(unchecked((int)(s.Seed ^ (s.Seed >> 32))) ^ 0x3A7C15);
        for (int i = 1; i <= count; i++)
        {
            MoveData m = moves[i];
            if (!m.IsValid || i == Struggle)
            {
                continue;
            }

            bool isDamaging = m.Category != MoveCategory.Status;

            if (s.ShouldRandomizeMovePower && isDamaging && !s_specialPower.Contains(i) && m.Power > 1)
            {
                // Sum of two draws: average values are more frequent than extremes (mean 85).
                int power = 20 + 5 * (rng.Next(14) + rng.Next(14));
                if (s_multiHit.TryGetValue(i, out int hits))
                {
                    power = Math.Max(10, (int)Math.Round(power / (double)hits / 5) * 5);
                }

                m.Power = (byte)power;
            }

            bool isSureHit = isGen4 ? m.Accuracy == 0 : m.Accuracy > 100;
            if (s.ShouldRandomizeMoveAccuracy && !isSureHit && !s_oneHitKo.Contains(i))
            {
                m.Accuracy = (byte)(rng.Next(100) < 40 ? 100 : 50 + 5 * rng.Next(10));
            }

            if (s.ShouldRandomizeMovePP)
            {
                m.PP = (byte)(5 * (1 + rng.Next(8)));
            }

            if (s.ShouldRandomizeMoveTypes)
            {
                m.Type = (byte)ctx.ValidTypes[rng.Next(ctx.ValidTypes.Count)];
            }

            if (s.ShouldRandomizeMoveCategories && isDamaging)
            {
                m.Category = rng.Next(2) == 0 ? MoveCategory.Physical : MoveCategory.Special;
            }
        }

        var changed = moves.Where((m, i) => !m.Write().AsSpan().SequenceEqual(before[i])).ToList();
        ctx.Project.SaveMoves(changed);
        ctx.MoveTypes = moves.Select(m => (int)m.Type).ToList();
        ctx.MovePowers = moves.Select(m => m.Category == MoveCategory.Status ? 0 : (int)m.Power).ToList();

        foreach (MoveData m in changed)
        {
            var old = MoveData.Read(ctx.Game.Generation, m.Index, before[m.Index]);
            var parts = new List<string>();
            if (old.Power != m.Power)
            {
                parts.Add($"puissance {old.Power} → {m.Power}");
            }

            if (old.Accuracy != m.Accuracy)
            {
                parts.Add($"précision {old.Accuracy} → {m.Accuracy}");
            }

            if (old.PP != m.PP)
            {
                parts.Add($"PP {old.PP} → {m.PP}");
            }

            if (old.Type != m.Type)
            {
                parts.Add($"type {ctx.TypeName(old.Type)} → {ctx.TypeName(m.Type)}");
            }

            if (old.Category != m.Category)
            {
                parts.Add($"{CategoryName(old.Category)} → {CategoryName(m.Category)}");
            }

            if (parts.Count == 0)
            {
                parts.Add("autres données");
            }

            ctx.Log.Line($"{ctx.Project.MoveNames.ElementAtOrDefault(m.Index),-16} {string.Join(", ", parts)}");
        }

        ctx.Log.Line($"{changed.Count} capacités modifiées.");
    }

    private static string CategoryName(MoveCategory c)
    {
        return c switch
        {
            MoveCategory.Physical => "physique",
            MoveCategory.Special => "spéciale",
            _ => "statut",
        };
    }
}
